using ProjectLens.Shared.Services;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services;

// All register, summary and setup operations recheck server-side project access.
public interface IExternalReviewService
{
    Task<ExternalReviewAccess> GetAccessAsync(CancellationToken cancellationToken = default, ProjectLifecycleView? lifecycle = null, ExternalReviewScope? reviewScope = null);
    Task<ExternalReviewPermissions> GetPermissionsAsync(int projectId, CancellationToken cancellationToken = default);
    Task<ExternalReviewLookups> GetLookupsAsync(int projectId, CancellationToken cancellationToken = default, ProjectLifecycleView? lifecycle = null, ExternalReviewScope? reviewScope = null);
    Task<ExternalReviewLookups> GetEditorLookupsAsync(int projectId, int? findingId = null, CancellationToken cancellationToken = default);
    Task<ExternalReviewFindingActions> GetFindingActionsAsync(int projectId, int findingId, CancellationToken cancellationToken = default);
    Task<ExternalReviewPage> GetPageAsync(ExternalReviewPageRequest request, CancellationToken cancellationToken = default);
    Task<ExternalReviewExportData> GetExportAsync(ExternalReviewFilter filter, CancellationToken cancellationToken = default);
    Task<ExternalReviewSummary> GetSummaryAsync(ExternalReviewFilter filter, ExternalReviewInterval interval, CancellationToken cancellationToken = default);
    Task<ExternalReviewRow> SaveAsync(ExternalReviewSave request, CancellationToken cancellationToken = default);
    Task DeleteAsync(int projectId, int id, byte[] rowVersion, CancellationToken cancellationToken = default);
    Task SaveMappingAsync(int projectId, int projectPhaseId, int? reviewPhaseId, byte[] rowVersion, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExternalReviewChildOption>> SaveMappingsAsync(int projectId, IReadOnlyList<ExternalReviewMappingSave> changes, CancellationToken cancellationToken = default);
    Task SaveCategoryAsync(int projectId, ExternalReviewCategorySave request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExternalReviewCategoryOption>> SaveCategoryOrderAsync(int projectId, int reviewPhaseId, IReadOnlyList<ExternalReviewCategoryOrderSave> order, CancellationToken cancellationToken = default);
    Task SavePhaseAsync(int projectId, ExternalReviewPhaseSave request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ExternalReviewPhaseOption>> SavePhaseOrderAsync(int projectId, IReadOnlyList<ExternalReviewPhaseOrderSave> order, CancellationToken cancellationToken = default);
}
