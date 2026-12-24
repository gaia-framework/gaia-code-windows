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
            if (Environment.GetEnvironmentVariable("GAIA_SMOKE_WINUI") == "1")
            {
                var window = new WindowsDebugger();
                try
                {
                    await window.VerifyNativeDebugAsync().WaitAsync(TimeSpan.FromSeconds(95));
                    File.WriteAllText(path, "PASS WinUI native launch, attach, approvals, breakpoint, locals, step and detach");
                }
                finally
                {
                    window.Close();
                }
            }
            else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_CHECKS") == "1")
            {
                var status = new Workbench();
                try
                {
                    await status.VerifyCheckStatesAsync();
                    File.WriteAllText(path, "PASS offline WinUI passed, failed, incomplete, no results, output navigation and Run checks");
                }
                finally { status.Close(); }
            }
            else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_WORKSPACE") == "1")
            {
                var workspace = new Workbench();
                try
                {
                    if (Environment.GetEnvironmentVariable("GAIA_SMOKE_PAIR") is { Length: > 0 } pair)
                    {
                        await workspace.VerifyManagedReadAsync(pair).WaitAsync(TimeSpan.FromSeconds(28));
                        File.WriteAllText(path, "PASS WinUI managed read-only pairing, matching revision range, merge conflict and extension catalog");
                    }
                    else
                    {
                        await workspace.VerifyToolsAsync().WaitAsync(TimeSpan.FromSeconds(28));
                        File.WriteAllText(path, "PASS WinUI isolated HTTP fixture, range, merge, extension evidence, cumulative rebase choices, explicit apply, per-turn consent, DAP steps, conditional breakpoints, watches, thread, frame, restart and shell close");
                    }
                }
                finally { workspace.Close(); }
            }
            else if (Environment.GetEnvironmentVariable("GAIA_SMOKE_LINKED") == "1")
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
