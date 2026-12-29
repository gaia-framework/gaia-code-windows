using GaiaCode.Views;
using Microsoft.UI.Xaml;

namespace GaiaCode;

public partial class App : Application
{
    private Window? window;

    public App() => InitializeComponent();

    internal static void ApplyWindowBrand(Window window)
    {
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Gaia.ico");
        if (File.Exists(icon))
            window.AppWindow.SetIcon(icon);

        if (Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
            window.AppWindow.TitleBar.PreferredTheme = Microsoft.UI.Windowing.TitleBarTheme.UseDefaultAppMode;
    }

    private void TrackWindow(Window main)
    {
        window = main;
        main.Closed += (sender, _) =>
        {
            if (ReferenceEquals(window, sender)) window = null;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
#if GAIA_SMOKE
        var review = new ReviewWindow();
        TrackWindow(review);
        _ = VerifyAsync(review);
#else
        var workbench = new Workbench();
        TrackWindow(workbench);
        if (Environment.GetCommandLineArgs() is [_, "--package-test", var version])
        {
            // Exercise the XAML trees without UI activation, stored data or network access.
            if (typeof(App).Assembly.GetName().Version?.ToString(3) != version)
                Environment.ExitCode = 41;
            var review = new ReviewWindow();
            review.Close();
            var debugger = new WindowsDebugger();
            debugger.Close();
            workbench.Close();
            Exit();
            return;
        }
        workbench.Activate();
        workbench.StartTray();
#endif
    }
}
