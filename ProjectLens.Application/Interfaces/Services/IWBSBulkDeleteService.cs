using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services;

public interface IWBSBulkDeleteService
{
    Task<bool> CanDeleteAsync(int projectId);
    Task<WBSBulkDeletePreview> PreviewAsync(int projectId, CancellationToken cancellationToken = default);
    Task DeleteAsync(WBSBulkDeletePreview preview, string confirmationName,
        Func<WBSBulkDeleteProgress, Task> reportProgress, Func<Task<bool>> tryBeginCommit,
        CancellationToken cancellationToken);
}
