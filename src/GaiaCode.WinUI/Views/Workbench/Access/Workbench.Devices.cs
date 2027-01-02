using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private DeviceRegistration? registration = null;
#if GAIA_TRUSTED_DEVICES
    private readonly DeviceStore devices = new(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "GAIA Code", "Device"), new UserProtection());
    private CodeConnection? pendingPair;
    private bool primaryWindow;
    private int policyRevision;
    private Uri? policyEndpoint;
    private DateTimeOffset nextProof;
    private int retryDelay;
    private int restoreGeneration;
    private bool delivering;

    private static WindowsDeviceKey Key(DeviceRegistration device) => new(device.Handle, device.Hardware);
    private static bool AccessFailure(Exception e) => StorageFailure(e) || e is
        OperationCanceledException or HttpRequestException or GaiaApiException;
    private readonly string pcName = Environment.MachineName[..Math.Min(Environment.MachineName.Length, 60)];

    internal void PrepareDeviceRestore()
    {
        primaryWindow = true;
        Entry.Visibility = Visibility.Collapsed;
        Closed += (_, _) =>
        {
            restoreGeneration++;
            pendingPair?.Dispose();
        };
    }

    internal Task StartDeviceRestoreAsync() => GuardedAsync(async () =>
    {
        try
        {
            registration = await devices.LoadAsync();
            if (registration != null) await RestoreRegistrationAsync();
            _ = DeliverRemovalsAsync();
        }
        catch (Exception error) when (StorageFailure(error))
        {
            Warn("Unlock Windows and reopen GAIA Code to restore your device. Temporary access is still available.");
            primaryWindow = false;
        }
        finally
        {
            if (connection == null) Entry.Visibility = Visibility.Visible;
        }
    });

    private void EndpointChanged(object sender, TextChangedEventArgs args)
    {
        policyRevision++;
        policyEndpoint = null;
        if (TrustChoice == null) return;
        TrustChoice.Visibility = Visibility.Collapsed;
        StaySignedIn.IsChecked = false;
    }

    private async void ReadDevicePolicy(object sender, RoutedEventArgs args)
    {
        if (!primaryWindow || closed || registration != null || busy ||
            !Uri.TryCreate(Endpoint.Text.Trim(), UriKind.Absolute, out var endpoint) || policyEndpoint == endpoint) return;
        int revision = ++policyRevision;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var policy = await CodeConnection.DevicePolicyAsync(endpoint, timeout.Token);
            if (!policy.Enabled || revision != policyRevision || closed || busy || registration != null) return;
            policyEndpoint = endpoint;
            TrustDetails.Text = $"{pcName} · {endpoint.Authority}\nOnly use this on a PC you trust. " +
                $"Access expires after {policy.IdleDays} inactive days." +
                (policy.AllowUntilRemoved ? " Assistant can also approve access until removed." : "") +
                " Remove this PC in Assistant → Code → Paired devices.";
            TrustChoice.Visibility = Visibility.Visible;
        }
        catch (Exception error) when (AccessFailure(error))
        {
            // Older or unavailable servers still support one-time pairing.
        }
    }

    private async Task<bool> EnrollAsync(Uri endpoint, CodeConnection candidate)
    {
        if (policyEndpoint != endpoint || registration != null || !primaryWindow)
        {
            await RevokeAsync(candidate);
            Warn("Check the server address and request a new code.");
            return true;
        }

        WindowsDeviceKey? deviceKey = null;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var capabilities = await candidate.Sessions.RefreshCapabilitiesAsync(timeout.Token);
            if (capabilities?.CanReview != true || EditorScope.Create(endpoint.AbsoluteUri, capabilities.DraftScope) == null)
                throw new InvalidDataException();
            deviceKey = await Task.Run(WindowsDeviceKey.Create);
            var enrollment = await candidate.EnrollDeviceAsync(deviceKey.PublicPoint(), pcName, timeout.Token);
            var removal = CodeConnection.PrepareRemoval(enrollment.Id, deviceKey.Sign);
            var pending = new DeviceRegistration(endpoint, deviceKey.Handle, deviceKey.Hardware, enrollment.Id,
                capabilities.DraftScope!, removal.Signature, enrollment.VerificationCode, enrollment.ExpiresAt);
            await devices.SaveAsync(pending);
            registration = pending;
            pendingPair = candidate;
            ShowRegistration();
            return true;
        }
        catch (Exception error) when (AccessFailure(error))
        {
            if (deviceKey != null) DeleteKey(deviceKey);
            StaySignedIn.IsChecked = false;
            if (await ConfirmAsync("Couldn’t remember this PC",
                "Secure storage or enrollment is unavailable. Continue with temporary access for this window?", "Continue temporarily"))
                return false;

            await RevokeAsync(candidate);
            return true;
        }
    }

    private void SetDisconnectLabel()
    {
        string label = registration == null ? "Disconnect" : "Sign out and forget this device";
        AutomationProperties.SetName(Disconnect, label);
        ToolTipService.SetToolTip(Disconnect, label);
        StaySignedIn.IsChecked = false;
    }

    private void ShowRegistration()
    {
        if (registration is not { } device) return;
        Entry.Visibility = ReturnDevice.Visibility = Visibility.Visible;
        PairForm.Visibility = Visibility.Collapsed;
        bool pending = device.VerificationCode != null && device.PendingUntil > DateTimeOffset.UtcNow;
        ReturnHeading.Text = pending ? "Confirm this PC" : "Reconnect to GAIA";
        ReturnMessage.Text = $"{pcName} · {device.Endpoint.AbsoluteUri.TrimEnd('/')}\n" +
            (pending ? $"In Assistant → Code → Paired devices, approve the matching code before {device.PendingUntil.LocalDateTime:t}." :
            "Use the saved Windows key to reconnect to this account.");
        MatchingCode.Visibility = Show(pending);
        MatchingCode.Text = pending ? device.VerificationCode : "";
        ReturnButton.Content = pending ? "I’ve approved this PC" : "Reconnect";
        TemporaryButton.Visibility = Show(pendingPair != null);
        ForgetDevice.Content = pending ? "Cancel request and forget this PC" : "Sign out and forget this device";
    }

    private async void ResumeDevice(object sender, RoutedEventArgs args)
        => await GuardedAsync(RestoreRegistrationAsync);

    private async void UseTemporary(object sender, RoutedEventArgs args)
        => await GuardedAsync(async () =>
        {
            if (registration?.VerificationCode == null) return;
            await ForgetRegistrationAsync();
            Warn("The approval request was cancelled. Use a fresh one-time code for temporary access.");
            Ticket.Focus(FocusState.Programmatic);
        });

    private async Task MatchRegistrationAsync(Uri endpoint, string? draftScope)
    {
        if (registration is not { } device) return;
        if (device.Endpoint != endpoint || EditorScope.Create(endpoint.AbsoluteUri, draftScope) == null)
            throw new InvalidDataException();
        if (device.VerificationCode == null && device.Matches(endpoint, draftScope)) return;

        // A change of available repositories can change the server's draft scope.
        // Only restore state that was saved for the exact approved scope.
        var next = device with { Scope = draftScope!, VerificationCode = null, Bookmark = null };
        if (!await devices.UpdateAsync(next)) throw new InvalidDataException();
        registration = next;
    }

    private async Task RestoreRegistrationAsync()
    {
        if (registration is not { } device || connection != null || closed) return;
        int generation = ++restoreGeneration;
        bool proved = false;
        retryDelay = Math.Min(60, retryDelay == 0 ? 3 : retryDelay * 2);
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var candidate = await CodeConnection.ResumeAsync(device.Endpoint, device.Id, Key(device).Sign, limit.Token);
            if (generation != restoreGeneration || closed || registration != device)
            {
                candidate.Dispose();
                return;
            }

            proved = true;
            try
            {
                await EnterWorkspaceAsync(device.Endpoint, candidate);
            }
            finally
            {
                if (connection == candidate)
                {
                    restoreGeneration++;
                    pendingPair?.Dispose();
                    pendingPair = null;
                    retryDelay = 0;
                    nextProof = default;
                }
            }
        }
        catch (Exception error) when (AccessFailure(error))
        {
            if (closed) return;
            if (connection != null)
            {
                Warn("Connected. Refresh the workspace to check the latest task state.");
                return;
            }
            if (generation != restoreGeneration) return;
            ShowRegistration();
            if (error is HttpRequestException { StatusCode: HttpStatusCode.Conflict })
                Warn("Approval is still pending. Check the matching code in Assistant.");
            else if (!proved && error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
            {
                await ForgetRegistrationAsync(false);
                Warn("This device is no longer approved. Pair again to reconnect.");
            }
            else if (error is HttpRequestException { StatusCode: HttpStatusCode.Forbidden } or
                GaiaApiException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.NotFound })
                Warn("Device access is unavailable. Check the account and server policy in Assistant.");
            else
            {
                Warn(StorageFailure(error) ? "Unlock Windows to reconnect. The saved key and drafts are unchanged."
                    : "Offline. GAIA Code will retry when this window is active.");
                _ = RetryRestoreAsync(generation);
            }
        }
    }

    private async Task RetryRestoreAsync(int generation)
    {
        await Task.Delay(TimeSpan.FromSeconds(retryDelay + Random.Shared.NextDouble()));
        if (generation == restoreGeneration && registration != null && foreground && !closed && !busy && Visible)
            await GuardedAsync(RestoreRegistrationAsync);
    }

    private void RetryOnActivation()
    {
        if (!primaryWindow || closed || busy) return;
        _ = DeliverRemovalsAsync();
        if (registration is { VerificationCode: null }) _ = GuardedAsync(RestoreRegistrationAsync);
    }

    private async Task EnsureTrustedAccessAsync(CodeConnection peer, bool active)
    {
        var now = DateTimeOffset.UtcNow;
        if (!active || !pairing.RecentInput(now) || now < nextProof || peer.DeviceRefreshAt > now) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await peer.RefreshDeviceAsync(cancellationToken: timeout.Token);
            nextProof = default;
        }
        catch (Exception error) when (AccessFailure(error))
        {
            if (closed || connection != peer) return;
            nextProof = now.AddSeconds(20);
            if (error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                throw;
            Warn(StorageFailure(error) ? "Unlock Windows to reconnect." : Offline);
        }
    }

    private bool ExplainVerification(Exception error)
    {
        if (error is not GaiaApiException { StatusCode: HttpStatusCode.Forbidden,
            Reason: "recent_login" or "stronger_authentication" or "phishing_resistant" }) return false;
        Warn(registration != null
            ? "In Assistant → Code → Paired devices, choose Verify again for this PC. Then refresh and review the action before retrying."
            : "Sign in again in Assistant and pair using a fresh code.");
        return true;
    }

    private async Task<bool> RememberWorkspaceAsync(bool exiting = true)
    {
        if (registration is not { } device || connection == null || resume != null ||
            !device.Matches(device.Endpoint, access?.DraftScope)) return true;
        try
        {
            var bookmark = new DeviceBookmark(detail?.Id, detail?.TargetId ?? (Target.SelectedItem as CodeTarget)?.Id,
                Prompt.Text, opened?.Path);
            if (bookmark == device.Bookmark) return true;
            var next = device with { Bookmark = bookmark };
            if (!await devices.UpdateAsync(next)) return false;
            if (registration?.Id == device.Id && registration.Scope == next.Scope) registration = next;
            return true;
        }
        catch (Exception error) when (StorageFailure(error))
        {
            if (!exiting) return false;
            return await ConfirmAsync("Quit without saving this message?", "Windows could not protect the current message draft.", "Quit");
        }
    }

    private async Task<bool> RestoreBookmarkAsync()
    {
        if (registration?.Bookmark is not { } saved || !registration.Matches(registration.Endpoint, access?.DraftScope)) return false;
        if (saved.TaskId != null)
        {
            if (!sessions.Any(s => s.Id == saved.TaskId && s.TargetId == saved.Target)) return false;
            await OpenAsync(saved.TaskId);
            if (detail?.Id != saved.TaskId || detail.TargetId != saved.Target) return false;
        }
        else
        {
            if (access?.CanCreate != true) return false;
            if (saved.Target != null)
            {
                var target = access.Targets?.FirstOrDefault(t => t.Id == saved.Target);
                if (target == null) return false;
                Target.SelectedItem = target;
            }
        }
        Prompt.Text = saved.Prompt;
        if (saved.TaskId != null && saved.File != null && Interactive)
        {
            View.SelectedItem = FilesTab;
            DisplayPanel();
            await LoadFilesAsync();
            await RestoreFileAsync(saved.File);
        }
        return true;
    }

    private async Task ForgetRegistrationAsync(bool notifyServer = true)
    {
        if (registration is not { } device) return;
        restoreGeneration++;
        registration = null;
        pendingPair?.Dispose();
        pendingPair = null;
        try
        {
            await devices.RemoveAsync(device, notifyServer);
        }
        catch (Exception error) when (StorageFailure(error))
        {
            Warn("Windows could not clear device storage. Remove this PC in Assistant → Code → Paired devices.");
        }
        finally
        {
            DeleteKey(Key(device));
        }
        if (notifyServer && device.VerificationCode == null && EditorScope.Create(device.Endpoint.AbsoluteUri, device.Scope) is { } scope)
        {
            try { await drafts.ForgetAsync(scope); }
            catch (Exception error) when (StorageFailure(error)) { Warn("Windows could not remove all encrypted drafts."); }
        }
        resume = null;
        PairForm.Visibility = Entry.Visibility = Visibility.Visible;
        ReturnDevice.Visibility = Visibility.Collapsed;
        MatchingCode.Text = "";
        Endpoint.Text = device.Endpoint.AbsoluteUri.TrimEnd('/');
        StaySignedIn.IsChecked = false;
        if (notifyServer) await DeliverRemovalsAsync();
    }

    private void DeleteKey(WindowsDeviceKey key)
    {
        try { key.Delete(); }
        catch (Exception error) when (StorageFailure(error))
        {
            Warn("Windows could not delete the key. Confirm removal in Assistant → Code → Paired devices.");
        }
    }

    private async Task DeliverRemovalsAsync()
    {
        if (delivering) return;
        delivering = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await devices.DeliverAsync(request => CodeConnection.ForgetDeviceAsync(request.Endpoint,
                new CodeForgetReceipt(request.Id, request.Signature), timeout.Token));
        }
        catch (Exception error) when (AccessFailure(error))
        {
            if (!closed) Warn("Remote removal is pending. Reopen this app online or remove the PC in Assistant → Code → Paired devices.");
        }
        finally
        {
            delivering = false;
        }
    }
#else
    internal void PrepareDeviceRestore() { }
    internal Task StartDeviceRestoreAsync() => Task.CompletedTask;
    private void EndpointChanged(object sender, TextChangedEventArgs args) { }
    private void ReadDevicePolicy(object sender, RoutedEventArgs args) { }
    private void ResumeDevice(object sender, RoutedEventArgs args) { }
    private void UseTemporary(object sender, RoutedEventArgs args) { }
    private static Task<bool> EnrollAsync(Uri endpoint, CodeConnection candidate) => Task.FromResult(false);
    private static Task MatchRegistrationAsync(Uri endpoint, string? scope) => Task.CompletedTask;
    private static void SetDisconnectLabel() { }
    private static void ShowRegistration() { }
    private static Task RestoreRegistrationAsync() => Task.CompletedTask;
    private static Task ForgetRegistrationAsync() => Task.CompletedTask;
    private static Task<bool> RememberWorkspaceAsync(bool exiting = true) => Task.FromResult(true);
    private static Task<bool> RestoreBookmarkAsync() => Task.FromResult(false);
    private static bool ExplainVerification(Exception error) => false;
    private static void RetryOnActivation() { }
    private static Task EnsureTrustedAccessAsync(CodeConnection peer, bool active) => Task.CompletedTask;
#endif
}
