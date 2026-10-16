
namespace ProjectLens.Application.Interfaces.Services;

public interface IGitHubCopilotService
{
    Task<string> AskAsync(string prompt);

    Task<string> AskAboutProjectAsync(int projectId, string question);

    Task<string?> GetConnectedGitHubLoginAsync();
}