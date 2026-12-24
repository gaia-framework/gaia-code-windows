using Microsoft.UI.Xaml;

namespace GaiaCode;

public partial class App : Application
{
    private Window? window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
#if GAIA_SMOKE
        var review = new ReviewWindow();
        window = review;
        _ = VerifyAsync(review);
#else
        window = new Workbench();
        if (Environment.GetCommandLineArgs() is [_, "--package-test", var version])
        {
            // Exercise both XAML trees without UI activation, stored data or network access.
            if (typeof(App).Assembly.GetName().Version?.ToString(3) != version)
                Environment.ExitCode = 41;
            var review = new ReviewWindow();
            review.Close();
            window.Close();
            Exit();
            return;
        }
        window.Activate();
#endif
    }

#if GAIA_SMOKE
    private async Task VerifyAsync(ReviewWindow target)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "smoke.txt");
        try
        {
            await target.VerifyReviewAsync();
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PAIR") != null)
            {
                var client = new Workbench();
                try
                {
                    var proof = await client.VerifyLiveAsync();
                    File.WriteAllText(path, "PASS offline and live WinUI " + proof);
                }
                finally
                {
                    client.Close();
                }
            }
            else
                File.WriteAllText(path, "PASS offline WinUI changes, summary, test evidence and close");
        }
        catch (Exception error)
        {
            File.WriteAllText(path, "FAIL " + error.GetType().Name + " " + error.StackTrace);
        }
        finally
        {
            target.Close();
            Exit();
        }
    }
#endif
}
