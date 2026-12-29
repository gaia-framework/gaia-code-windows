using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gaia.Sdk.Code;
using GaiaCode.Models;
using GaiaCode.Services;
using Microsoft.UI.Xaml;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;

namespace GaiaCode.Controls;

public sealed partial class DebuggerView
{
    private static string SetupDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GAIA Code", "Launch");

    private static string SetupFile(string key)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(SetupDirectory, id + ".bin");
    }

    private static bool SetupUnavailable(Exception error) => error is JsonException or IOException or
        ArgumentException or UnauthorizedAccessException or CryptographicException or
        System.Runtime.InteropServices.COMException or InvalidOperationException;

    private void RestoreSetup(CodeShell shell)
    {
        if (setupKey is not { } key)
            return;

        bool Current() => leaseId == shell.Id && setupKey == key;

        async Task LoadSetupAsync()
        {
            string file = SetupFile(key);
            if (!File.Exists(file) || new FileInfo(file).Length > 16384)
                return;

            var bytes = await File.ReadAllBytesAsync(file);
            var data = await new DataProtectionProvider().UnprotectAsync(CryptographicBuffer.CreateFromByteArray(bytes));
            CryptographicBuffer.CopyToByteArray(data, out var plain);
            var launch = JsonSerializer.Deserialize<DebugLaunch>(plain);
            if (!Current() || Model.Snapshot != null || Model.Script != "" || Model.Lines != "" ||
                launch is not { Lines: not null })
                return;

            Model.Bind(shell, launch);
            Refresh();
            if (Model.Script == launch.Path)
                SaveStatus.Text = "Saved setup restored. Review before starting.";
        }

        _ = UiOperation.ObserveAsync(LoadSetupAsync(), () =>
        {
            if (Current())
                SaveStatus.Text = "Could not restore the saved setup.";
        });
    }

    private async void SaveSetup(object sender, RoutedEventArgs args)
    {
        if (setupKey == null || Model.Request("start") == null)
            return;

        var lease = leaseId;
        string file = SetupFile(setupKey);
        var temp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            var launch = new DebugLaunch(Model.Runtime, Model.Script, Model.Mode, Model.Lines, Model.InitialFile);
            var plain = CryptographicBuffer.CreateFromByteArray(JsonSerializer.SerializeToUtf8Bytes(launch));
            var data = await new DataProtectionProvider("LOCAL=user").ProtectAsync(plain);
            CryptographicBuffer.CopyToByteArray(data, out var bytes);
            Directory.CreateDirectory(SetupDirectory);
            await File.WriteAllBytesAsync(temp, bytes);
            File.Move(temp, file, true);
            if (lease == leaseId)
                SaveStatus.Text = "Saved for this task on this PC.";
        }
        catch (Exception error) when (SetupUnavailable(error))
        {
            if (lease == leaseId)
                SaveStatus.Text = "Could not save the setup on this PC.";
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception error) when (SetupUnavailable(error))
            {
                if (lease == leaseId)
                    SaveStatus.Text += " Windows could not remove the temporary setup file.";
            }
        }
    }
}
