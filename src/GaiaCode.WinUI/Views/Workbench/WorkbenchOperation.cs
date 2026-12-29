namespace GaiaCode.Views;

/// <summary>
/// One UI operation, such as paging or saving drafts. Only its caller owns the
/// request and token. The window may cancel it or invalidate a stale result.
/// All state changes run on the window dispatcher.
/// </summary>
internal sealed class WorkbenchOperation
{
    private CancellationTokenSource? current;

    public bool IsPending => current != null;

    public Request Start(TimeSpan? timeout = null) => new(this, timeout);

    public Request Replace(out Task cancellation)
    {
        // Publish the replacement before cancellation callbacks can run.
        var previous = current;
        var request = Start();
        cancellation = previous?.CancelAsync() ?? Task.CompletedTask;
        return request;
    }

    public void Cancel() => current?.Cancel();

    public Task CancelAsync() => current?.CancelAsync() ?? Task.CompletedTask;

    public void Reset()
    {
        var previous = current;
        current = null;
        previous?.Cancel();
    }

    internal sealed class Request : IDisposable
    {
        private readonly WorkbenchOperation owner;
        private readonly CancellationTokenSource source;

        internal Request(WorkbenchOperation owner, TimeSpan? timeout)
        {
            this.owner = owner;
            source = new(timeout ?? Timeout.InfiniteTimeSpan);
            owner.current = source;
        }

        public CancellationToken Token => source.Token;
        public bool IsCurrent => owner.current == source;

        public bool Finish()
        {
            if (!IsCurrent) return false;
            owner.current = null;
            return true;
        }

        public void Dispose()
        {
            Finish();
            source.Dispose();
        }
    }
}
