using System.Data.Common;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ProjectLens.Services;

// User messages never include provider text, queries, paths, credentials or stack traces.
// Full exceptions belong in server logs at the operation boundary.
public static class UiFailure
{
    private static IEnumerable<Exception> Causes(Exception error)
    {
        for (var depth = 0; error is not null && depth < 12; depth++, error = error.InnerException!) yield return error;
    }
    private static bool Timeout(Exception error) => Causes(error).Any(e => e is TimeoutException or SqlException { Number: -2 });
    private static bool Data(Exception error) => Causes(error).Any(e => e is DbException or DbUpdateException);
    public static string Read(Exception error, string subject)
    {
        if (Causes(error).Any(e => e is UnauthorizedAccessException)) return "Your access has changed. Sign in again or ask your administrator to check your permissions.";
        if (error is KeyNotFoundException) return $"The requested {subject} is no longer available. Refresh to load the latest data.";
        if (Timeout(error)) return $"Loading {subject} took too long. Try again shortly.";
        if (Data(error)) return $"{subject} could not be loaded because the data service is unavailable. Try again shortly.";
        if (Causes(error).Any(e => e is HttpRequestException or SocketException)) return "The connection could not be completed. Check your connection and try again.";
        if (Causes(error).Any(e => e is OperationCanceledException)) return "The request was interrupted. Try loading again.";
        return $"{subject} could not be loaded. Please try again.";
    }
    public static string Save(Exception error, string subject)
    {
        if (Causes(error).Any(e => e is UnauthorizedAccessException)) return "Your access has changed. Check your permissions before saving again.";
        if (Causes(error).Any(e => e is DbUpdateConcurrencyException)) return $"The saved {subject} changed while you were editing. Check the latest saved values before trying again.";
        // A connection/timeout can occur after commit; never invite an automatic write retry.
        return $"The save could not be confirmed. Check the latest saved {subject} before trying again.";
    }
    public static string Atlas(Exception error)
    {
        if (Causes(error).Any(e => e is ProjectLens.Infrastructure.Services.Copilot.AtlasConfigurationException)) return "Atlas is unavailable. Ask an administrator to check its connection settings.";
        if (Causes(error).Any(e => e is ProjectLens.Infrastructure.Services.Copilot.AtlasReconnectRequiredException)) return "Reconnect your GitHub account in Atlas, then try again.";
        if (Causes(error).Any(e => e is ProjectLens.Infrastructure.Services.Copilot.AtlasAnswerPreparationException)) return "Atlas could not finish checking the answer. Please try again.";
        if (Causes(error).Any(e => e is UnauthorizedAccessException)) return "This information is not available within your current access.";
        if (Timeout(error) || Causes(error).Any(e => e is TaskCanceledException)) return "Atlas took too long to respond. Please try again shortly.";
        if (Data(error)) return "Atlas could not read project data right now. Please try again shortly.";
        if (Causes(error).Any(e => e is HttpRequestException or SocketException or IOException)) return "Atlas could not complete its connection. Check your connection and try again.";
        if (Causes(error).Any(e => e is OperationCanceledException)) return "The Atlas request was interrupted. Choose Try again to continue.";
        var questionError = Causes(error).OfType<ProjectLens.Infrastructure.Services.Copilot.AtlasQuestionValidationException>().FirstOrDefault();
        if (questionError is not null) return questionError.TooLong ? "Your question is longer than 8,000 characters. Shorten the question and try again." : "Please enter a question.";
        if (error is ArgumentException) return "Atlas could not process this attempt. Please try again.";
        return "Atlas could not complete this request. Please try again. If it continues, check your Copilot connection.";
    }
    public static int HttpStatus(Exception error) => Causes(error).Any(e => e is UnauthorizedAccessException) ? 403 : Timeout(error) ? 504 : Data(error) ? 503 : 500;
}
