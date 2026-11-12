using ProjectLens.Shared.Services;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Interfaces.Services;

public interface IDashboardService
{
    Task<DashboardAccess> GetAccessAsync(CancellationToken cancellationToken = default, ProjectLifecycleView view = ProjectLifecycleView.Active, int selectedProjectId = 0);
    Task<DashboardDelivery> GetDeliveryAsync(DashboardRequest request, CancellationToken cancellationToken = default);
    Task<DashboardReviews> GetReviewsAsync(int projectId, DateOnly month, CancellationToken cancellationToken = default, ProjectLifecycleView view = ProjectLifecycleView.Active);
    Task<DashboardTaskPage> GetTasksAsync(int projectId, DashboardTaskFilter filter, int page, CancellationToken cancellationToken = default, ProjectLifecycleView view = ProjectLifecycleView.Active);
}
