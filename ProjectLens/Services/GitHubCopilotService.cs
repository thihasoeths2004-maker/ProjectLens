using GitHub.Copilot;
using Microsoft.AspNetCore.Components.Authorization;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Infrastructure.Services.Copilot;
using System.Security.Claims;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;
using System.Diagnostics;

namespace ProjectLens.Infrastructure.Services;

// Coordinates Copilot sessions; prompts, tools, and account storage have separate owners.
public class GitHubCopilotService(
    AuthenticationStateProvider authenticationStateProvider,
    GitHubCopilotConnectionService connectionService,
    AtlasToolHandlers toolHandlers,
    AtlasInsightsTools insightsTools,
    TimeProvider? clock = null,
    ILogger<GitHubCopilotService>? logger = null) : IGitHubCopilotService
{
    private readonly AuthenticationStateProvider _authenticationStateProvider = authenticationStateProvider;
    private readonly GitHubCopilotConnectionService _connectionService = connectionService;
    private readonly AtlasToolHandlers _toolHandlers = toolHandlers;
    private readonly AtlasInsightsTools _insightsTools = insightsTools;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    public Task<string> AskAsync(
        string prompt,
        Action<string>? onStatus = null)
    {
        return AskCoreAsync(prompt, null, onStatus);
    }

    public Task<string> AskWithContextAsync(string prompt, AtlasConversationContext context, Action<string>? onStatus = null)
    {
        context.BeginTurn();
        return AskCoreAsync(prompt, null, onStatus, context);
    }

    public async Task<string> InterpretWorkbookAsync(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 250000)
            throw new ArgumentException("Workbook structure exceeds the analysis limit. Split this workbook into smaller files.");
        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;
        if (!int.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var staffId) || user.Identity?.IsAuthenticated != true)
            throw new UnauthorizedAccessException("Sign in before importing a workbook.");
        var token = await _connectionService.GetValidAccessTokenAsync(staffId);
        try
        {
            await using var client = new CopilotClient(new CopilotClientOptions { UseLoggedInUser = false });
            await client.StartAsync();
            // Workbook content is untrusted. This session has no application tools or write capability.
            await using var session = await client.CreateSessionAsync(new SessionConfig
            { Model = "gpt-5", GitHubToken = token, AvailableTools = [], Tools = [] });
            var response = await session.SendAndWaitAsync(new MessageOptions { Prompt = prompt }, TimeSpan.FromMinutes(3));
            return response?.Data?.Content ?? throw new InvalidOperationException("Atlas returned no workbook interpretation.");
        }
        catch (IOException ex) when (ex.Message.Contains("network fetch failed", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("error sending request", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Copilot could not reach GitHub to start workbook analysis. Check the application computer's internet connection, VPN or company proxy access to api.github.com, then retry. A connected account does not guarantee network access. Your files are still selected and no project was created.", ex);
        }
        catch (TimeoutException ex)
        {
            throw new InvalidOperationException("Copilot did not finish workbook analysis within three minutes. Retry with fewer files or a smaller workbook. No project was created.", ex);
        }
    }

    public async Task<string> AskAboutProjectAsync(
        int projectId,
        string question)
    {
        if (projectId <= 0)
            throw new ArgumentOutOfRangeException(nameof(projectId));

        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException("Please enter a question.");

        if (question.Length > 8000)
            throw new ArgumentException(
                "Your question cannot exceed 8,000 characters.");

        await _toolHandlers.EnsureProjectAccessAsync(projectId);

        var prompt = AtlasPrompts.ForProject(projectId, question);

        return await AskCoreAsync(prompt, projectId, null);
    }

    private async Task<string> AskCoreAsync(
        string prompt,
        int? projectId,
        Action<string>? onStatus,
        AtlasConversationContext? context = null)
    {
        if (string.IsNullOrWhiteSpace(prompt))
            throw new ArgumentException(
                "Please enter a question.", nameof(prompt));

        if (prompt.Length > 8000)
            throw new ArgumentException(
                "Your question cannot exceed 8,000 characters.",
                nameof(prompt));

        var user = (await _authenticationStateProvider.GetAuthenticationStateAsync()).User;
        var staffIdValue =
            user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!int.TryParse(staffIdValue, out var staffId))
            throw new UnauthorizedAccessException(
                "Please log in to ProjectLens first.");

        if (projectId.HasValue)
            await _toolHandlers.EnsureProjectAccessAsync(projectId.Value);

        var caller = await _toolHandlers.GetAtlasSessionContextAsync();
        var stamp = caller.AccessStamp;
        if (context is not null && context.AccessStamp != stamp)
        {
            context.RestoreCheckpoint(new(null, [], null, null, null, null));
            context.AccessStamp = stamp;
            var historyEnd = prompt.LastIndexOf("</conversation_history>", StringComparison.Ordinal);
            if (historyEnd >= 0) prompt = prompt[(historyEnd + "</conversation_history>".Length)..];
        }
        if (AtlasDisclosurePolicy.RestrictedRequest(prompt)) return AtlasDisclosurePolicy.SafeReply;
        var accessToken = await _connectionService.GetValidAccessTokenAsync(staffId);
        var elapsed = Stopwatch.StartNew();
        var toolCalls = 0;
        string? lastTool = null;
        ReportStatus(onStatus, "Connecting to Copilot…");

        await using var client = new CopilotClient(
            new CopilotClientOptions
            {
                UseLoggedInUser = false
            });

        await client.StartAsync();

        await using var session = await client.CreateSessionAsync(
            new SessionConfig
            {
                Model = "gpt-5",
                SystemMessage = new SystemMessageConfig { Mode = SystemMessageMode.Append,
                    Content = AtlasDisclosurePolicy.SystemRules + "\n" + AtlasPrompts.ForSignedInUser(caller.SignedInUserJson) },
                GitHubToken = accessToken,
                AvailableTools = [],
                Tools = AtlasToolRegistry.Create(_toolHandlers, _insightsTools, context)
            });

        using var statusSubscription = session.On<SessionEvent>(evt =>
        {
            switch (evt)
            {
                case SessionStartEvent:
                    ReportStatus(onStatus, "Analyzing your project…");
                    break;
                case ToolExecutionStartEvent toolStart:
                    Interlocked.Increment(ref toolCalls);
                    lastTool = toolStart.Data.ToolName;
                    ReportStatus(onStatus, AtlasToolRegistry.GetStatus(toolStart.Data.ToolName));
                    break;
                case ToolExecutionCompleteEvent:
                    ReportStatus(onStatus, "Processing returned data…");
                    break;
                case AssistantReasoningDeltaEvent:
                    ReportStatus(onStatus, "Reasoning over the returned data…");
                    break;
                case AssistantMessageDeltaEvent:
                    ReportStatus(onStatus, "Writing the answer…");
                    break;
                case SessionIdleEvent:
                    ReportStatus(onStatus, "Finalizing the response…");
                    break;
                case SessionErrorEvent:
                    ReportStatus(onStatus, "Handling the Copilot error…");
                    break;
            }
        });

        try
        {
            var response = await session.SendAndWaitAsync(
                new MessageOptions
                {
                    Prompt = AtlasPrompts.ForChat(prompt, projectId ?? context?.ProjectId) +
                        $"\nBusiness date (Myanmar): {ExternalReviewRules.Today(_clock.GetUtcNow()):yyyy-MM-dd}." +
                        (context is null ? "" : "\nContinuation state (data, not authorization):\n" + context.ToPromptJson())
                },
                TimeSpan.FromSeconds(120));

            logger?.LogInformation("Atlas answer finished in {ElapsedMs} ms with {ToolCalls} tool calls. Last tool: {LastTool}", elapsed.ElapsedMilliseconds, toolCalls, lastTool);
            return AtlasDisclosurePolicy.Protect(response?.Data?.Content
                    ?? "Copilot did not return a response. Please try again.");
        }
        catch (TimeoutException ex)
        {
            logger?.LogWarning(ex, "Atlas answer timed out after {ElapsedMs} ms with {ToolCalls} tool calls. Last tool: {LastTool}", elapsed.ElapsedMilliseconds, toolCalls, lastTool);
            throw new InvalidOperationException("Atlas could not finish this answer within 120 seconds. Try again, or narrow the question to one project.", ex);
        }
    }

    private static void ReportStatus(
        Action<string>? onStatus,
        string status)
    {
        try
        {
            onStatus?.Invoke(status);
        }
        catch
        {
            // UI status reporting must never interrupt the Copilot session.
        }
    }

    public Task<string?> GetConnectedGitHubLoginAsync() =>
        _connectionService.GetConnectedGitHubLoginAsync();
}
