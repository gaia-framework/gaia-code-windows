using Gaia.Sdk.Core;
using System.Net;

namespace GaiaCode.Services;

/// <summary>Read-only recovery. Nobody queues or retries mutations in the background.</summary>
public sealed class ReadRetry
{
    private int failures;
    private long deadline;
    public bool Pending => failures != 0;
    public bool Due(long now) => Pending && now >= deadline;

    public static bool TemporaryFailure(Exception error)
    {
        static bool Temporary(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout or
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

        return error switch
        {
            GaiaApiException apiError => apiError.Retryable is not false && apiError.Uncertain is not true &&
                Temporary(apiError.StatusCode),
            HttpIOException io => io.HttpRequestError is HttpRequestError.ResponseEnded or HttpRequestError.ConnectionError,
            HttpRequestException transport => transport.StatusCode == null || Temporary(transport.StatusCode.Value),
            OperationCanceledException => true,
            _ => false
        };
    }

    public void Fail(long now)
    {
        failures = Math.Min(failures + 1, 5);
        deadline = now + Math.Min(30_000, 3_000 << (failures - 1));
    }

    public void Reset() => failures = 0;
}
