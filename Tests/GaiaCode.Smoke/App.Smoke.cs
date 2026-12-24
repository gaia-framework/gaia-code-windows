using GaiaCode.Views;

namespace GaiaCode;

public partial class App
{
    private async Task VerifyAsync(ReviewWindow target)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "smoke.txt");
        try
        {
            await target.VerifyReviewAsync();
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LINKED") == "1")
            {
                var linked = new Workbench();
                try
                {
                    await linked.VerifyLinkedAsync();
                    File.WriteAllText(path, "PASS WinUI Linked tasks with isolated reviews, project filter, editable summary, model selection, both checks, single retry, reopen, resume unchanged only and forget pair");
                }
                finally { linked.Close(); }
            }
            else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PAIR") != null)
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
}
