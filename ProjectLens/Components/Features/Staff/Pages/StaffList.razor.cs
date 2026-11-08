using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using ProjectLens.Application.Interfaces;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Models;
using ProjectLens.Components.Features.Staff.Components;
using ProjectLens.Components.Features.Staff.Models;
using ProjectLens.Domain.Entities;
using ProjectLens.Services;
using Radzen;

namespace ProjectLens.Components.Features.Staff.Pages;

public partial class StaffList
{
    [Inject] protected NavigationManager NavigationManager { get; set; } = default!;
    [Inject] protected DialogService DialogService { get; set; } = default!;
    [Inject] protected NotificationService NotificationService { get; set; } = default!;
    [Inject] protected IStaffDirectoryService StaffService { get; set; } = default!;
    [Inject] protected IStaffPhotoStorage PhotoStorage { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider AuthenticationStateProvider { get; set; } = default!;
    [Inject] protected IPermissionService PermissionService { get; set; } = default!;
    [Inject] protected IStaffManagementAuthorization StaffAuthorization { get; set; } = default!;

    const string DefaultAvatarUrl = "/images/default-avatar.svg";
    string viewMode = "card";
    string searchText = string.Empty;
    string? selectedDepartment;
    string? selectedTeam;
    bool isLoading = true;
    bool canManageStaff;
    bool canPermanentlyDelete;
    readonly HashSet<int> changingStaffIds = [];
    List<StaffViewModel> allStaff = [];
    List<Team> teamOptions = [];
    List<Role> roleOptions = [];
    List<Department> departmentOptions = [];

    IEnumerable<StaffViewModel> FilteredStaff => ApplyFilterLogic();
    IEnumerable<string> departments => allStaff.Select(x => x.Department).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Order();
    IEnumerable<string> teams => allStaff
        .Where(x => string.IsNullOrEmpty(selectedDepartment) || x.Department == selectedDepartment)
        .Select(x => x.TeamName).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Order();
    bool HasActiveFilters => !string.IsNullOrWhiteSpace(searchText) || selectedDepartment is not null || selectedTeam is not null;
    int NewJoinersCount => allStaff.Count(x => x.JoinDate >= DateTime.Today.AddMonths(-12));

    protected override async Task OnInitializedAsync() => await LoadDirectoryAsync();

    async Task LoadDirectoryAsync()
    {
        isLoading = true;
        canManageStaff = false;
        try
        {
            var user = (await AuthenticationStateProvider.GetAuthenticationStateAsync()).User;
            var teamClaim = user.FindFirst("team_id")?.Value;
            int? currentTeamId = int.TryParse(teamClaim, out var parsedTeamId) ? parsedTeamId : null;
            if (user.Identity?.IsAuthenticated != true ||
                !int.TryParse(user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var currentStaffId) || currentStaffId <= 0)
            {
                NavigationManager.NavigateTo("/access-denied");
                return;
            }
            var isAdmin = await PermissionService.IsAdministratorAsync(currentStaffId);
            if (((currentTeamId is null or <= 0) && !isAdmin) ||
                !await PermissionService.HasPermissionAsync(currentStaffId, "staff.view", currentTeamId))
            {
                NavigationManager.NavigateTo("/access-denied");
                return;
            }
            canManageStaff = await StaffAuthorization.CanManageAsync();
            canPermanentlyDelete = isAdmin;
            var staffTask = isAdmin
                ? StaffService.GetAllAsync()
                : int.TryParse(teamClaim, out var teamId)
                    ? StaffService.GetByTeamAsync(teamId, includeInactive: canManageStaff)
                    : Task.FromResult(new List<StaffDirectoryItem>());
            var teamsTask = StaffService.GetTeamsAsync();
            var rolesTask = StaffService.GetRolesAsync();
            var departmentsTask = StaffService.GetDepartmentsAsync();
            await Task.WhenAll(staffTask, teamsTask, rolesTask, departmentsTask);
            allStaff = staffTask.Result.Select(ToViewModel).ToList();
            teamOptions = teamsTask.Result;
            roleOptions = rolesTask.Result;
            departmentOptions = departmentsTask.Result;
        }
        catch (Exception ex)
        {
            Notify(NotificationSeverity.Error, "Could not load staff directory", ex.Message);
            Console.WriteLine(ex.ToString());
        }
        finally { isLoading = false; }
    }

    void ApplyFilters() =>StateHasChanged();

    void DepartmentFilterChanged()
    {
        if (selectedTeam is not null && !teams.Contains(selectedTeam, StringComparer.OrdinalIgnoreCase))
            selectedTeam = null;
        ApplyFilters();
    }

    IEnumerable<StaffViewModel> ApplyFilterLogic()
    {
        var query = allStaff.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var search = searchText.Trim();
            query = query.Where(x =>
                x.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                x.EmployeeId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                x.Department.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                x.Position.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                x.TeamName.Contains(search, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrEmpty(selectedDepartment)) query = query.Where(x => x.Department == selectedDepartment);
        if (!string.IsNullOrEmpty(selectedTeam)) query = query.Where(x => x.TeamName == selectedTeam);
        return query.OrderBy(x => x.Name).ToList();
    }

    void ClearFilters()
    {
        searchText = string.Empty;
        selectedDepartment = null;
        selectedTeam = null;
    }

    async Task NavigateToRegister()
    {
        if (await CheckManagePermissionAsync()) NavigationManager.NavigateTo("/staff/register");
    }

    async Task<bool> CheckManagePermissionAsync(int? staffId = null)
    {
        canManageStaff = false;
        canManageStaff = await StaffAuthorization.CanManageAsync();
        if (canManageStaff && (!staffId.HasValue || await StaffAuthorization.CanManageAsync(staffId))) return true;
        Notify(NotificationSeverity.Warning, "Access denied", "You do not have Manage Staff permission for this employee's teams.");
        return false;
    }
    string AvatarFor(StaffViewModel staff) => string.IsNullOrWhiteSpace(staff.AvatarUrl) ? DefaultAvatarUrl : staff.AvatarUrl;

    async Task OpenEditDialog(StaffViewModel staff)
    {
        if (!await CheckManagePermissionAsync(staff.Id)) return;
        Console.WriteLine($"Opening edit dialog for {staff.Name} ({staff.EmployeeId})");
        var result = await DialogService.OpenAsync<StaffEditDialog>(
            "Edit employee profile",
            new Dictionary<string, object?>
            {
                [nameof(StaffEditDialog.Staff)] = staff,
                [nameof(StaffEditDialog.Teams)] = teamOptions,
                [nameof(StaffEditDialog.Roles)] = roleOptions,
                [nameof(StaffEditDialog.Departments)] = departmentOptions,
                [nameof(StaffEditDialog.ExistingStaff)] = allStaff
            },
            new DialogOptions
            {
                Width = "720px",
                Resizable = false,
                Draggable = true,
                CloseDialogOnOverlayClick = false,
                Style = "--rz-dialog-close-color: var(--pl-glass-muted); --rz-dialog-close-hover-color: var(--pl-glass-ink);",
                CssClass = "pl-smoky-glass pl-glass-dialog pl-glass-dialog--frosted",
                WrapperCssClass = "pl-glass-dialog-wrapper"
            });

        if (result is not StaffEditDialog.StaffEditResult editResult) return;
        var updated = editResult.Staff;
        string? newPhotoUrl = null;
        var previousPhotoUrl = staff.AvatarUrl;
        try
        {
            var preserveMembership = staff.Status == StaffMembershipStatus.Inactive;
            await StaffAuthorization.EnsureCanManageAsync(staff.Id, preserveMembership ? null : updated.TeamId,
                preserveMembership ? null : updated.RoleId, updated.EmployeeId);
            if (updated.Id != staff.Id) throw new UnauthorizedAccessException("The employee selection cannot be changed.");
            var photoUrl = previousPhotoUrl;
            if (editResult.Photo is not null)
            {
                newPhotoUrl = await PhotoStorage.SaveAsync(editResult.Photo, updated.EmployeeId);
                photoUrl = newPhotoUrl;
            }
            else if (editResult.RemovePhoto)
            {
                photoUrl = null;
            }

            var updateResult = await StaffService.UpdateAsync(updated.Id, new StaffUpdateRequest(
                updated.Name, updated.EmployeeId, updated.Nrc, updated.CompanyEmail, updated.DateOfBirth, updated.JoinDate,
                updated.TeamId ?? 0, updated.RoleId ?? 0, photoUrl, preserveMembership));
            if (!updateResult.Saved)
            {
                PhotoStorage.Delete(newPhotoUrl);
                Notify(NotificationSeverity.Warning, "Duplicate employee information",
                    updateResult.Error ?? "Employee ID and NRC must be unique.");
                return;
            }
            var saved = updateResult.Staff;
            if (saved is null) throw new InvalidOperationException("The employee no longer exists.");
            var savedViewModel = ToViewModel(saved);
            ReplaceStaff(savedViewModel);
            if (newPhotoUrl is not null || editResult.RemovePhoto)
                PhotoStorage.Delete(previousPhotoUrl);
            Notify(NotificationSeverity.Success, "Profile updated", $"{saved.Name}'s information was saved.");
        }
        catch (DuplicateStaffDirectoryEntryException)
        {
            PhotoStorage.Delete(newPhotoUrl);
            Notify(NotificationSeverity.Warning, "Duplicate employee information", "Employee ID and NRC must be unique.");
        }
        catch (UnauthorizedAccessException ex)
        {
            PhotoStorage.Delete(newPhotoUrl);
            canManageStaff = await StaffAuthorization.CanManageAsync();
            Notify(NotificationSeverity.Warning, "Access denied", ex.Message);
        }
        catch (Exception ex)
        {
            PhotoStorage.Delete(newPhotoUrl);
            Notify(NotificationSeverity.Error, "Update failed", ex.Message);
        }
    }

    static bool HasMembershipAction(StaffViewModel staff) =>
        staff.Status != StaffMembershipStatus.Unassigned &&
        !string.Equals(staff.EmployeeId, "Admin001", StringComparison.OrdinalIgnoreCase);

    static string MembershipActionLabel(StaffViewModel staff) =>
        staff.Status == StaffMembershipStatus.Active ? "Deactivate" : "Reactivate";

    static string StatusColor(StaffMembershipStatus status) => status switch
    {
        StaffMembershipStatus.Active => "green",
        StaffMembershipStatus.Inactive => "employee-inactive",
        _ => "neutral"
    };

    async Task ChangeMembership(StaffViewModel staff)
    {
        if (!HasMembershipAction(staff) || !changingStaffIds.Add(staff.Id)) return;
        var action = MembershipActionLabel(staff);
        try
        {
            if (!await CheckManagePermissionAsync(staff.Id)) return;
            if (staff.Status == StaffMembershipStatus.Active)
            {
                var confirmed = await DialogService.Confirm(
                    $"Deactivate {staff.Name} ({staff.EmployeeId})? This ends all current team memberships and blocks sign-in. Their profile and project history are kept.",
                    "Deactivate employee",
                    new ConfirmOptions
                    {
                        OkButtonText = "Deactivate", CancelButtonText = "Cancel", Width = "470px",
                        CssClass = "pl-smoky-glass pl-glass-dialog pl-glass-dialog--danger",
                        WrapperCssClass = "pl-glass-dialog-wrapper"
                    });
                if (confirmed != true) return;
                await StaffService.DeactivateAsync(staff.Id);
            }
            else
            {
                var allowedTeams = new List<Team>();
                foreach (var team in teamOptions)
                    if (canPermanentlyDelete || await StaffAuthorization.CanManageAsync(teamId: team.Id))
                        allowedTeams.Add(team);
                var allowedRoles = canPermanentlyDelete ? roleOptions : roleOptions
                    .Where(role => role.Name is not (AuthorizationRoles.Administrator or AuthorizationRoles.ProjectManager)).ToList();
                var result = await DialogService.OpenAsync<StaffLifecycleDialog>(
                    "Reactivate employee",
                    new Dictionary<string, object?>
                    {
                        [nameof(StaffLifecycleDialog.Staff)] = staff,
                        [nameof(StaffLifecycleDialog.Teams)] = allowedTeams,
                        [nameof(StaffLifecycleDialog.Roles)] = allowedRoles
                    },
                    LifecycleDialogOptions(danger: false));
                if (result is not StaffReactivationRequest request) return;
                await StaffService.ReactivateAsync(staff.Id, request);
            }

            await LoadDirectoryAsync();
            Notify(NotificationSeverity.Success, $"Employee {action.ToLowerInvariant()}d", staff.Name);
        }
        catch (Exception ex)
        {
            Notify(NotificationSeverity.Error, $"Could not {action.ToLowerInvariant()} employee", ex.Message);
        }
        finally { changingStaffIds.Remove(staff.Id); }
    }

    async Task ConfirmDelete(StaffViewModel staff)
    {
        if (!canPermanentlyDelete || !changingStaffIds.Add(staff.Id)) return;
        try
        {
            var block = await StaffService.GetPermanentDeleteBlockReasonAsync(staff.Id);
            var result = await DialogService.OpenAsync<StaffLifecycleDialog>(
                "Delete employee permanently",
                new Dictionary<string, object?>
                {
                    [nameof(StaffLifecycleDialog.Staff)] = staff,
                    [nameof(StaffLifecycleDialog.IsPermanentDelete)] = true,
                    [nameof(StaffLifecycleDialog.DeleteBlockReason)] = block
                },
                LifecycleDialogOptions(danger: true));
            if (result is not string confirmation) return;

            var photoUrl = await StaffService.DeleteAsync(staff.Id, confirmation);
            allStaff.RemoveAll(x => x.Id == staff.Id);
            PhotoStorage.Delete(photoUrl);
            Notify(NotificationSeverity.Success, "Employee deleted", $"{staff.Name} was removed from the directory.");
        }
        catch (UnauthorizedAccessException ex)
        {
            canManageStaff = await StaffAuthorization.CanManageAsync();
            Notify(NotificationSeverity.Warning, "Access denied", ex.Message);
        }
        catch (Exception ex)
        {
            Notify(NotificationSeverity.Error, "Employee could not be deleted",
                $"This employee may be linked to projects or tasks. {ex.Message}");
        }
        finally { changingStaffIds.Remove(staff.Id); }
    }

    static DialogOptions LifecycleDialogOptions(bool danger) => new()
    {
        Width = "470px",
        CloseDialogOnOverlayClick = false,
        Style = "--rz-dialog-close-color: var(--pl-glass-muted); --rz-dialog-close-hover-color: var(--pl-glass-ink);",
        CssClass = "holiday-modal holiday-editor-dialog pl-smoky-glass pl-glass-dialog pl-glass-dialog--frosted" +
            (danger ? " pl-glass-dialog--danger" : ""),
        WrapperCssClass = "pl-glass-dialog-wrapper"
    };

    void ReplaceStaff(StaffViewModel updated)
    {
        var index = allStaff.FindIndex(x => x.Id == updated.Id);
        if (index >= 0) allStaff[index] = updated;
    }

    void Notify(NotificationSeverity severity, string summary, string detail) =>
        NotificationService.Notify(new NotificationMessage
        {
            Severity = severity, Summary = summary, Detail = detail, Duration = 4500,
            Style = "--pl-smoky-message: 1"
        });

    static StaffViewModel ToViewModel(StaffDirectoryItem staff) => new()
    {
        Id = staff.Id,
        Name = staff.Name,
        EmployeeId = staff.EmployeeId,
        CompanyEmail = staff.CompanyEmail ?? string.Empty,
        Nrc = staff.Nrc,
        DateOfBirth = staff.DateOfBirth,
        JoinDate = staff.JoinDate,
        DepartmentId = staff.DepartmentId,
        Department = staff.DepartmentName,
        TeamId = staff.TeamId,
        TeamName = staff.TeamName,
        RoleId = staff.RoleId,
        Position = staff.Position,
        AvatarUrl = staff.PhotoUrl ?? string.Empty,
        Status = staff.Status
    };
}
