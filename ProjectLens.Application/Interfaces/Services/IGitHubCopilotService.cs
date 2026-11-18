
using System;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services;

public interface IGitHubCopilotService
{
    Task<string> AskAsync(string prompt, Action<string>? onStatus = null);

    Task<string> AskWithContextAsync(string prompt, AtlasConversationContext context, Action<string>? onStatus = null, string? currentQuestion = null, string? conversationHistory = null)
        => AskAsync(prompt, onStatus);

    Task<string> AskAboutProjectAsync(int projectId, string question);

    Task<string?> GetConnectedGitHubLoginAsync();

    Task<string> InterpretWorkbookAsync(string prompt);
}
