using GaiaCode.Services;
using Xunit;

namespace GaiaCode.Tests.Workspace;

public sealed class UiOperationTests
{
    [Fact]
    public async Task ReportsDelayedFailureOnce()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reports = 0;
        var observed = UiOperation.ObserveAsync(pending.Task, () => reports++);
        Assert.False(observed.IsCompleted);
        pending.SetException(new InvalidDataException());
        await observed;
        Assert.Equal(1, reports);
    }

    [Fact]
    public async Task SuccessAndCancellationLeaveTheCurrentStatusAlone()
    {
        int reports = 0;
        await UiOperation.ObserveAsync(Task.CompletedTask, () => reports++);
        await UiOperation.ObserveAsync(Task.FromCanceled(new CancellationToken(true)), () => reports++);
        Assert.Equal(0, reports);
    }

    [Fact]
    public async Task FaultedTaskIsReportedEvenIfItsExceptionLooksLikeCancellation()
    {
        bool reported = false;
        await UiOperation.ObserveAsync(Task.FromException(new OperationCanceledException()), () => reported = true);
        Assert.True(reported);
    }
}
