namespace GaiaCode.Services;

/// <summary>Observes work started by a synchronous UI notification on the caller's context.</summary>
public static class UiOperation
{
    public static async Task ObserveAsync(Task operation, Action reportFailure)
    {
        try
        {
            await operation;
        }
        catch (OperationCanceledException) when (operation.IsCanceled)
        {
            // Navigation or disposal can cancel a pending UI update.
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The owner checks whether this result is still relevant and supplies a safe message.
            reportFailure();
        }
    }
}
