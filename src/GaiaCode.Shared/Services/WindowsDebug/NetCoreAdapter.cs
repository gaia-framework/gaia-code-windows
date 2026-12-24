using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace GaiaCode.Services.WindowsDebug;

/// <summary>Pin the complete adapter distribution. No PATH lookup, auto-installation or project-provided plugins.</summary>
public static class NetCoreAdapter
{
    public const string Version = "3.2.0-1092";
    public const string Digest = "3C410A45FA502415203A94FCB88654AF65BF8E3DAC158A5527A722E7A6B9274A";

    public static string Verify(string path)
    {
        string full = WinUiBuild.LocalPath(path);
        using var file = File.OpenRead(full);
        Verify(file);
        return full;
    }

    private static void Verify(Stream file)
    {
        if (file.Length > 64 * 1024 * 1024 || Convert.ToHexString(SHA256.HashData(file)) != Digest)
            throw new InvalidDataException($"Choose Samsung NetCoreDbg {Version} for Windows x64. The archive did not match.");
    }

    internal static DirectoryInfo Extract(string path)
    {
        using var file = File.OpenRead(WinUiBuild.LocalPath(path));
        Verify(file);
        file.Position = 0;
        var root = Directory.CreateTempSubdirectory("GaiaCode-Adapter-");
        try
        {
            ZipFile.ExtractToDirectory(file, root.FullName);
            return root;
        }
        catch
        {
            Clean(root);
            throw;
        }
    }

    internal static bool Clean(DirectoryInfo directory)
    {
        try
        {
            directory.Delete(recursive: true);
            return true;
        }
        catch (DirectoryNotFoundException) { return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static async Task CleanAfterExitAsync(DirectoryInfo directory)
    {
        // Windows can retain an image mapping for a short time after reporting process exit.
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (Clean(directory))
                return;

            await Task.Delay(150).ConfigureAwait(false);
        }

        if (!Clean(directory))
            Trace.TraceWarning("Windows could not remove the temporary GAIA Code debugger.");
    }

    internal static ProcessStartInfo StartInfo(DirectoryInfo root)
    {
        var directory = Path.Combine(root.FullName, "netcoredbg");
        var start = new ProcessStartInfo(Path.Combine(directory, "netcoredbg.exe"))
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        start.ArgumentList.Add("--interpreter=vscode");
        Sanitize(start);
        return start;
    }

    internal static void Sanitize(ProcessStartInfo start)
    {
        start.Environment.Clear();
        foreach (var key in new[]
        {
            "SystemRoot", "SystemDrive", "windir", "TEMP", "TMP", "LOCALAPPDATA", "APPDATA", "USERPROFILE",
            "ProgramFiles", "ProgramFiles(x86)", "ProgramData", "USERNAME", "USERDOMAIN", "COMSPEC"
        })
        {
            if (Environment.GetEnvironmentVariable(key) is { } value)
                start.Environment[key] = value;
        }

        var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        start.Environment["PATH"] = Environment.SystemDirectory + ";" + dotnet;
    }
}
