using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;

namespace ProjectLens.Infrastructure.Services.Copilot;

internal static class GitHubOAuthHttp
{
    internal const string ClientName = "GitHubOAuth";
    private const int MaxAttempts = 3;

    internal static void Register(IServiceCollection services)
        => services.AddHttpClient(ClientName, client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ProjectLens");
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }).ConfigurePrimaryHttpMessageHandler(() => CreateHandler());

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        // A redirect could send the code before a later handshake fails. Keep
        // the retry boundary at the original, canonical GitHub endpoint.
        AllowAutoRedirect = false
        // System proxy, TLS selection and certificate validation retain their defaults.
    };

    internal static async Task<HttpResponseMessage> SendAsync(HttpClient client,
        Func<HttpRequestMessage> createRequest, string stage, ILogger? logger, CancellationToken cancellationToken,
        TimeSpan? readAttemptTimeout = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var request = createRequest();
            var isRead = request.Method == HttpMethod.Get;
            using var readDeadline = isRead ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken) : null;
            readDeadline?.CancelAfter(readAttemptTimeout ?? TimeSpan.FromSeconds(20));
            try
            {
                var response = await client.SendAsync(request, readDeadline?.Token ?? cancellationToken);
                if (!response.IsSuccessStatusCode)
                    logger?.LogError("GitHub OAuth {Stage} received HTTP {Status}; no automatic retry was made.",
                        stage, (int)response.StatusCode);
                return response;
            }
            catch (HttpRequestException ex) when (IsHandshakeReset(ex) && attempt < MaxAttempts)
            {
                // Do not log messages, URLs, headers or bodies: they may contain credentials.
                logger?.LogWarning("GitHub OAuth {Stage}: TLS handshake connection reset on attempt {Attempt}/{MaxAttempts}; retrying the secure connection.",
                    stage, attempt, MaxAttempts);
                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                logger?.LogError("GitHub OAuth {Stage} failed after attempt {Attempt}. Category={Category}; SocketError={SocketError}; InnerType={InnerType}",
                    stage, attempt, ex.HttpRequestError, Causes(ex).OfType<SocketException>().FirstOrDefault()?.SocketErrorCode,
                    Causes(ex).Last().GetType().Name);
                throw;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                logger?.LogInformation("GitHub OAuth {Stage} stopped because the caller cancelled the request.", stage);
                throw;
            }
            catch (OperationCanceledException ex)
            {
                var reason = readDeadline?.IsCancellationRequested == true ? "ReadDeadline" :
                    ex.InnerException is TimeoutException ? "HttpClientTimeout" : "TransportCancellation";
                if (isRead && attempt < MaxAttempts)
                {
                    logger?.LogWarning("GitHub OAuth {Stage} did not complete on attempt {Attempt}/{MaxAttempts}. Reason={Reason}; retrying the read-only request.",
                        stage, attempt, MaxAttempts, reason);
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
                    continue;
                }
                logger?.LogError("GitHub OAuth {Stage} did not complete after attempt {Attempt}. Reason={Reason}; CallerCancelled=false",
                    stage, attempt, reason);
                // Never replay a token-exchange POST after an unknown outcome.
                throw new TimeoutException("The GitHub connection request did not complete. Start the connection again.", ex);
            }
        }
    }

    internal static bool IsHandshakeReset(HttpRequestException error)
        => error.HttpRequestError == HttpRequestError.SecureConnectionError && error.StatusCode is null &&
            !Causes(error).Any(e => e is AuthenticationException) &&
            Causes(error).OfType<SocketException>().Any(e => e.SocketErrorCode == SocketError.ConnectionReset);

    private static IEnumerable<Exception> Causes(Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException) yield return cause;
    }

    internal static void LogOAuthError(ILogger? logger, string stage, JsonElement root)
    {
        var value = root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String ? error.GetString() : null;
        var safeCode = value switch
        {
            "incorrect_client_credentials" or "bad_verification_code" or "redirect_uri_mismatch" or
            "bad_refresh_token" or "expired_token" or "access_denied" or "unverified_user_email" => value,
            _ => "unrecognized_oauth_error"
        };
        logger?.LogError("GitHub OAuth {Stage} rejected the request. OAuthError={OAuthError}", stage, safeCode);
    }
}
