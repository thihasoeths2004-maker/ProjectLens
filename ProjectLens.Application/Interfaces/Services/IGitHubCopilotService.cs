
using System;

namespace ProjectLens.Application.Interfaces.Services;

public interface IGitHubCopilotService
{
    Task<string> AskAsync(string prompt, Action<string>? onStatus = null);

    Task<string> AskAboutProjectAsync(int projectId, string question);

    Task<string?> GetConnectedGitHubLoginAsync();

    Task<string> InterpretWorkbookAsync(string prompt);
}
