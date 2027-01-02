using Gaia.Sdk.Code;
using GaiaCode.Views;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace GaiaCode;

public partial class App
{
    private static string? RequestedSession => Environment.GetCommandLineArgs() is [_, "--open-session", var uri]
        ? CodeSessionLinks.ParseNative(uri) : null;

    private async Task LaunchWorkspaceAsync(Workbench workbench)
    {
        var requested = RequestedSession;
        bool ownerReady = false;
        try
        {
            if (await RedirectSessionAsync(workbench, "Gaia.Code.SessionLinks", requested))
            {
                workbench.Close();
                Exit();
                return;
            }
            ownerReady = true;
        }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or
            InvalidOperationException or UnauthorizedAccessException or ArgumentException or System.IO.IOException)
        {
            // An instance can exit during redirection. Fall back to a separate, unpaired window.
        }

        if (ownerReady) workbench.PrepareDeviceRestore();
        workbench.Activate();
        workbench.StartTray();
        if (requested != null) await workbench.ReceiveSessionAsync(requested);
        if (ownerReady) await workbench.StartDeviceRestoreAsync();
    }

    private static async Task<bool> RedirectSessionAsync(Workbench workbench, string key, string? requested)
    {
        var owner = AppInstance.FindOrRegisterForKey(key);
        if (!owner.IsCurrent)
        {
#if !GAIA_TRUSTED_DEVICES
            if (requested == null) return false;
#endif
            await owner.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            return true;
        }

        var dispatcher = workbench.DispatcherQueue;
        owner.Activated += ForwardSession;
        workbench.Closed += (_, _) => owner.Activated -= ForwardSession;
        return false;

        void ForwardSession(object? sender, AppActivationArguments activation)
        {
            if (activation.Data is ILaunchActivatedEventArgs launch &&
                ParseSessionActivation(launch.Arguments) is { } id)
                dispatcher.TryEnqueue(async () => await workbench.ReceiveSessionAsync(id));
            else dispatcher.TryEnqueue(workbench.RevealWorkspace);
        }
    }

    internal static string? ParseSessionActivation(string arguments)
    {
        // Unpackaged Windows App SDK versions can include the executable in Launch.Arguments.
        const string marker = "--open-session ";
        var start = arguments.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) return null;
        if (start != 0 && !string.Equals(arguments[..start].Trim().Trim('"'), Environment.ProcessPath,
            StringComparison.OrdinalIgnoreCase)) return null;

        var uri = arguments[(start + marker.Length)..];
        if (uri is ['"', .., '"']) uri = uri[1..^1];
        return CodeSessionLinks.ParseNative(uri);
    }
}
