namespace GaiaCode.ViewModels;

/// <summary>Read-only recovery. Nobody queues or retries mutations in the background.</summary>
public sealed class ReadRetry
{
    private int failures;
    private long deadline;
    public bool Pending => failures != 0;
    public bool Due(long now) => Pending && now >= deadline;

    public void Fail(long now)
    {
        failures = Math.Min(failures + 1, 5);
        deadline = now + Math.Min(30_000, 3_000 << (failures - 1));
    }

    public void Reset() => failures = 0;
}
