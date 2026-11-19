using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal static class AtlasReadRetry
{
    internal static readonly TimeSpan TurnBudget = TimeSpan.FromMinutes(5);
    private static bool Retryable(Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is AtlasQuestionValidationException or AtlasConfigurationException or AtlasReconnectRequiredException or
                AtlasAnswerPreparationException or UnauthorizedAccessException) return false;
            if (cause is OperationCanceledException cancelled && cancelled.CancellationToken.IsCancellationRequested) return false;
            if (cause is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest }) return false;
        }
        if (error is HttpRequestException http)
            return http.StatusCode is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or
                HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
        // This boundary runs only after question/access validation. Tool argument errors
        // are handled inside tools; an escaping ArgumentException is an internal SDK attempt.
        if (error is ArgumentException or SocketException or TimeoutException or TaskCanceledException) return true;
        if (error is IOException and not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException)) return true;
        return error.InnerException is not null && Retryable(error.InnerException);
    }

    internal static async Task<string> RunAsync(Func<int, TimeSpan, Task<string>> read,
        Action<Exception>? retrying = null, Func<bool>? canRestart = null)
    {
        var clock = Stopwatch.StartNew();
        var budget = TurnBudget;
        for (var attempt = 0; ; attempt++)
        {
            try { return await read(attempt, budget - clock.Elapsed); }
            catch (Exception error) when (attempt == 0 && budget - clock.Elapsed > TimeSpan.FromSeconds(30) &&
                (canRestart?.Invoke() ?? true) && Retryable(error))
            {
                retrying?.Invoke(error);
                await Task.Delay(250);
            }
        }
    }
}
