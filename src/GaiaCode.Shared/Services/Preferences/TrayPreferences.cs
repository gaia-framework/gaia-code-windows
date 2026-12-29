namespace GaiaCode.Services;

public enum TrayBehavior
{
    IconOnly,
    Minimize,
    Close,
    MinimizeAndClose,
    Disabled
}

/// <summary>Device preference only. No pairing or session data belongs in this file.</summary>
public sealed class TrayPreferences(string path)
{
    public TrayBehavior Load()
    {
        try
        {
            return Enum.TryParse<TrayBehavior>(File.ReadAllText(path), out var value) && Enum.IsDefined(value)
                ? value : TrayBehavior.IconOnly;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return TrayBehavior.IconOnly;
        }
    }

    public bool Save(TrayBehavior value)
    {
        if (!Enum.IsDefined(value))
            return false;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, value.ToString());
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool ShouldHide(TrayBehavior value, bool minimizing, bool iconReady, bool exiting)
    {
        if (!iconReady || exiting)
            return false;

        return value == TrayBehavior.MinimizeAndClose ||
            value == (minimizing ? TrayBehavior.Minimize : TrayBehavior.Close);
    }
}
