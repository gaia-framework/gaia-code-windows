using Gaia.Sdk.Code;
using GaiaCode.Services;
using Microsoft.UI.Xaml;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GaiaCode.Views;

public sealed partial class Workbench
{
    private sealed partial class ToolsFixture
    {
        public bool DeviceMode { get; init; }
        public bool Approved { get; set; }
        public bool Offline { get; set; }
        public int Proofs { get; private set; }
        public int Removals { get; private set; }
        public int Logouts { get; private set; }
        public int Challenges { get; private set; }
        public bool WrongPurpose { get; set; }
        private string? challenge;
        private byte[]? publicPoint;

        private static byte[] DecodePoint(string value)
        {
            var padded = value.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(padded.PadRight((padded.Length + 3) / 4 * 4, '='));
        }

        private (object Body, string Status) DeviceResponse(string route, bool authorized, JsonElement body)
        {
            var id = new string('b', 64);
            if (route == "policy" && !authorized)
                return (new { enabled = true, idleDays = 90, allowUntilRemoved = true }, Success);
            if (route == "enroll" && authorized && body.GetProperty("platform").GetString() == "windows")
            {
                publicPoint = DecodePoint(body.GetProperty("publicKey").GetString() ?? throw new InvalidDataException());
                return (new { id, verificationCode = "012345", expiresAt = DateTimeOffset.UtcNow.AddMinutes(5) }, Success);
            }
            if (authorized || body.GetProperty("id").GetString() != id || publicPoint is not { Length: 65 } || publicPoint[0] != 4)
                return (new { }, "401 Unauthorized");
            if (route == "challenge")
            {
                Challenges++;
                if (!Approved) return (new { }, "409 Conflict");
                challenge = WrongPurpose ? $"GAIA-Code-forget-v1.{id}.offline" : $"GAIA-Code-v1.{id}.{Guid.NewGuid():N}";
                return (new { challenge }, Success);
            }

            return VerifyProof(route, id, publicPoint, body);
        }

        private (object Body, string Status) VerifyProof(string route, string id, byte[] point, JsonElement body)
        {
            var expected = route == "forget" ? $"GAIA-Code-forget-v1.{id}.offline" : challenge;
            using var verify = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = point[1..33], Y = point[33..] }
            });
            if (expected == null || body.GetProperty("challenge").GetString() != expected ||
                !verify.VerifyData(Encoding.UTF8.GetBytes(expected), DecodePoint(body.GetProperty("signature").GetString() ?? throw new InvalidDataException()),
                    HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return (new { }, "401 Unauthorized");

            if (route == "forget")
            {
                if (Offline) return (new { }, ServiceUnavailable);
                Removals++;
                return (new { }, Success);
            }
            challenge = null;
            Proofs++;
            return (new { token = FixtureToken, expiresAt = DateTimeOffset.UtcNow.AddMinutes(1), renewable = false }, Success);
        }
    }

    private static async Task VerifyChallengePurposeAsync(ToolsFixture fixture, Uri endpoint,
        DeviceRegistration entry, WindowsDeviceKey key)
    {
        fixture.WrongPurpose = true;
        int signatures = 0;
        try
        {
            using var invalid = await CodeConnection.ResumeAsync(endpoint, entry.Id, data =>
            {
                signatures++;
                return key.Sign(data);
            });
            throw new InvalidDataException("Wrong purpose accepted.");
        }
        catch (JsonException) { Ensure(signatures == 0); }
        fixture.WrongPurpose = false;
    }

    private static async Task VerifyRestoredDeviceAsync(Workbench second, ToolsFixture fixture, WindowsDeviceKey key)
    {
        var peer = second.connection ?? throw new InvalidDataException("Missing restored session");
        Ensure(second.detail?.Id == "demo" && second.Prompt.Text == "Synthetic unsent message" && fixture.Proofs == 2);
        // Even the minimum one-minute lease must survive repeated active polls without another signature.
        second.pairing.RecordInput(DateTimeOffset.UtcNow);
        Ensure(peer.DeviceRefreshAt > DateTimeOffset.UtcNow && peer.DeviceRefreshAt < peer.ExpiresAt);
        for (int poll = 0; poll < 8; poll++)
        {
            await second.EnsureTrustedAccessAsync(peer, active: true);
            await peer.RefreshDeviceAsync();
        }
        Ensure(fixture.Proofs == 2);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => peer.RefreshDeviceAsync(force: true)));
        await peer.RefreshDeviceAsync();
        Ensure(fixture.Proofs == 3 && fixture.Saves == 0);
        var verification = new Gaia.Sdk.Core.GaiaApiException("verify", System.Net.HttpStatusCode.Forbidden)
        {
            Reason = "recent_login"
        };
        await second.HandleOperationFailureAsync(verification, true);
        Ensure(second.connection == peer && second.registration != null);
        await second.HandleOperationFailureAsync(new Gaia.Sdk.Core.GaiaApiException("denied",
            System.Net.HttpStatusCode.Forbidden), false);
        Ensure(second.connection == null && second.registration != null && fixture.Removals == 0);
        await second.RestoreRegistrationAsync();
        Ensure(second.connection != null && second.Prompt.Text == "Synthetic unsent message" && fixture.Proofs == 4);
        fixture.Offline = true;
        await second.DisconnectAsync(preserveDrafts: false, signOut: true);
        Ensure(second.registration == null && await second.devices.LoadAsync() == null && fixture.Removals == 0);
        try
        {
            key.PublicPoint();
            throw new InvalidDataException("Signing key survived removal.");
        }
        catch (CryptographicException)
        {
            // A removed key can no longer export its public point.
        }
        fixture.Offline = false;
        await second.DeliverRemovalsAsync();
        Ensure(fixture.Removals == 1 && fixture.Logouts == 0);
    }

    internal static async Task VerifyTrustedDeviceAsync()
    {
        using var fixture = new ToolsFixture { DeviceMode = true, WithEffort = true };
        var endpoint = fixture.Start();
        var name = "trusted-" + Guid.NewGuid().ToString("N");
        var first = new Workbench(name);
        var second = new Workbench(name);
        WindowsDeviceKey? key = null;
        try
        {
            first.PrepareDeviceRestore();
            first.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 460, 690));
            first.AppWindow.Show(false);
            await first.StartDeviceRestoreAsync();
            first.Endpoint.Text = endpoint.AbsoluteUri;
            first.ReadDevicePolicy(first, new RoutedEventArgs());
            for (int count = 0; count < 50 && first.TrustChoice.Visibility != Visibility.Visible; count++) await Task.Delay(50);
            Ensure(first.TrustChoice.Visibility == Visibility.Visible && first.StaySignedIn.IsChecked is { } value && !value);
            first.StaySignedIn.IsChecked = true;
            await first.ConnectAsync(endpoint, FixtureToken);
            Ensure(first.connection == null && first.MatchingCode.Text == "012345");
            var entry = first.registration ?? throw new InvalidDataException("Expected enrollment");
            key = Key(entry);
            await first.RestoreRegistrationAsync();
            Ensure(first.connection == null && fixture.Proofs == 0);
            fixture.Approved = true;
            await VerifyChallengePurposeAsync(fixture, endpoint, entry, key);
            await first.RestoreRegistrationAsync();
            Ensure(first.connection is { IsTrusted: true } && first.detail?.Id == "demo" && fixture.Proofs == 1);
            first.Prompt.Text = "Synthetic unsent message";
            Ensure(await first.RememberWorkspaceAsync());
            first.closing = true;
            await first.DisconnectAsync(preserveDrafts: true);
            Ensure(fixture.Logouts == 0);
            first.Close();

            second.PrepareDeviceRestore();
            second.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(-28000, -28000, 1280, 820));
            second.AppWindow.Show(false);
            await second.StartDeviceRestoreAsync();
            await VerifyRestoredDeviceAsync(second, fixture, key);
        }
        finally
        {
            key?.Delete();
            first.closing = second.closing = true;
            if (!first.closed) first.Close();
            if (!second.closed) second.Close();
        }
    }
}
