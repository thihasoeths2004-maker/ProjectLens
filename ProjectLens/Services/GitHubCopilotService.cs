using GitHub.Copilot;
using Microsoft.AspNetCore.Components.Authorization;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Infrastructure.Services.Copilot;
using System.Security.Claims;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;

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

    public Task<string> AskWithContextAsync(string prompt, AtlasConversationContext context, Action<string>? onStatus = null, string? currentQuestion = null, string? conversationHistory = null)
    {
        context.BeginTurn();
        return AskCoreAsync(prompt, null, onStatus, context, currentQuestion, conversationHistory);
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

        AtlasQuestionInput.Validate(question);

        await _toolHandlers.EnsureProjectAccessAsync(projectId);

        return await AskCoreAsync(question, projectId, null, currentQuestion: question);
    }

    private async Task<string> AskCoreAsync(
        string prompt,
        int? projectId,
        Action<string>? onStatus,
        AtlasConversationContext? context = null,
        string? currentQuestion = null,
        string? conversationHistory = null)
    {
        // Only user input belongs to the question limit; history has its own budget.
        var question = AtlasQuestionInput.Validate(currentQuestion ?? prompt);
        var history = AtlasConversationHistory.Bound(conversationHistory);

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
            history = "";
        }
        if (AtlasDisclosurePolicy.RestrictedRequest(question)) return new AtlasAnswerLanguage(question).Protect(AtlasDisclosurePolicy.SafeReply);
        var accessToken = await _connectionService.GetValidAccessTokenAsync(staffId);
        var workStarted = 0;
        return await AtlasReadRetry.RunAsync(async (attempt, remaining) =>
        {
            var attemptContext = context?.ForkForTurn();
            var answer = await AtlasConversationRunner.RunAsync(question,projectId,caller.SignedInUserJson,
                _toolHandlers,_insightsTools,attemptContext,_clock,accessToken,onStatus:onStatus,logger:logger,
                currentQuestion:question,conversationHistory:history,requestBudget:remaining,workStarted:() => Interlocked.Exchange(ref workStarted, 1),
                reconnecting:attempt > 0);
            if (context is not null && attemptContext is not null) context.AdoptTurn(attemptContext);
            return answer;
        }, error =>
        {
            logger?.LogWarning("Atlas is retrying a failed read attempt once: {FailureType}, underlying {CauseType}", error.GetType().Name, error.GetBaseException().GetType().Name);
        }, canRestart:() => Volatile.Read(ref workStarted) == 0);
    }
    public Task<string?> GetConnectedGitHubLoginAsync() =>
        _connectionService.GetConnectedGitHubLoginAsync();
}
