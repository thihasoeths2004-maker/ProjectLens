using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Infrastructure;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;
using System.Linq.Expressions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ProjectLens.Application.Repositories
{
    public partial class WBSRepository : IWBSRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _dbContextFactory;
        private readonly ITaskAuthorization _authorization;
        private static readonly Expression<Func<Staff, WBSStaffOptionDTO>> StaffOptionProjection = s => new()
        {
            Id = s.Id,
            StaffId = s.StaffId,
            Name = s.Name,
            PhotoUrl = s.PhotoUrl,
            HasAdministratorRole = s.TeamMemberships.Any(member => member.IsCurrent &&
                member.Role.Name.Trim().ToUpper() == WBSAssigneeEligibility.NormalizedAdministratorRoleName)
        };

        public WBSRepository(IDbContextFactory<ApplicationDbContext> factory, ITaskAuthorization authorization)
        {
            _dbContextFactory = factory;
            _authorization = authorization;
        }

        public async Task<List<WBSStaffOptionDTO>> GetWBSStaffOptionsAsync()
        {
            using var context = _dbContextFactory.CreateDbContext();
            return await context.Staffs.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id)
                .Select(StaffOptionProjection).ToListAsync();
        }

        public async Task<bool> RemoveWBSRowAsync(int projectId, int taskId)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(projectId);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(taskId);
            using var strategyContext = _dbContextFactory.CreateDbContext();
            return await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                using var context = _dbContextFactory.CreateDbContext();
                await using var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                try
                {
                    // Cooperate with row edits and phase additions using the same task lock.
                    await WBSRowSaveLock.AcquireAsync(context, taskId);
                    await TaskLifecycleGuard.LockEditableAsync(context, projectId);
                    var scope = await _authorization.GetMutationScopeAsync(context, projectId);
                    if (!scope.Delete) throw TaskMutationGuard.Denied();
                    var details = await context.TaskDetails.Where(d => d.TaskId == taskId && d.ProjectPhase.ProjectId == projectId)
                        .Select(d => new { d.Id, d.StaffId }).ToListAsync();
                    if (details.Any(d => !scope.Owns(d.StaffId))) throw TaskMutationGuard.Denied();
                    if (details.Count == 0)
                    {
                        // Already absent (including an ambiguous commit retry), or outside this project.
                        await transaction.CommitAsync();
                        return false;
                    }
                    if (!scope.ManageAllTasks && await context.TaskCustomValues.AnyAsync(v => v.TaskId == taskId &&
                        v.CustomField.ProjectPhase.ProjectId == projectId && !context.TaskDetails.Any(d => d.TaskId == taskId && d.ProjectPhaseId == v.CustomField.ProjectPhaseId)))
                        throw TaskMutationGuard.Denied();
                    await TaskMutationGuard.EnsureNoLinkedReviewsAsync(context, details.Select(d => d.Id).ToArray(), wholeTask: true);
                    // Field ownership, rather than visible phase/details, includes hidden fields
                    // and values attached to a phase whose task detail is still empty.
                    await context.TaskCustomValues
                        .Where(v => v.TaskId == taskId && v.CustomField.ProjectPhase.ProjectId == projectId)
                        .ExecuteDeleteAsync();
                    await context.TaskDetails
                        .Where(d => d.TaskId == taskId && d.ProjectPhase.ProjectId == projectId)
                        .ExecuteDeleteAsync();
                    await context.Tasks.Where(t => t.Id == taskId &&
                        !context.TaskDetails.Any(d => d.TaskId == t.Id) &&
                        !context.TaskCustomValues.Any(v => v.TaskId == t.Id)).ExecuteDeleteAsync();
                    await transaction.CommitAsync();
                    return true;
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync();
                    if (TaskMutationGuard.IsLinkedReviewConstraintViolation(ex))
                        throw new WBSRowEditing.LinkedExternalReviewsException(wholeTask: true, innerException: ex);
                    throw;
                }
            });
        }

        public async Task<WBSRowSaveResultDTO> UpdateWBSRowAsync(WBSRowUpdateRequestDTO request)
        {
            if (request.Phases.Count == 0 && request.TaskName == null) return new();
            // Retained only for retries of this invocation, never supplied by the client.
            var attemptedCreationIds = new Dictionary<int, int>();
            var attemptedRemovalIds = new Dictionary<int, int>();
            var attemptedRemovalAssignees = new Dictionary<int, int?>();
            using var strategyContext = _dbContextFactory.CreateDbContext();
            // SQL retry support requires replaying the whole transaction with a fresh context.
            return await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                using var context = _dbContextFactory.CreateDbContext();
                await using var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                try
                {
                    await WBSRowSaveLock.AcquireAsync(context, request.TaskId);
                    var lifecycle = await TaskLifecycleGuard.LockEditableAsync(context, request.ProjectId);
                    var planningOnly = ProjectLens.Shared.Services.TaskProjectLifecycleRules.IsPreparation(lifecycle.Status, lifecycle.IsActive);
                    var phaseIds = request.Phases.Select(p => p.ProjectPhaseId).ToList();
                    var details = await context.TaskDetails.Include(d => d.ProjectPhase)
                        .Where(d => d.TaskId == request.TaskId && d.ProjectPhase.ProjectId == request.ProjectId)
                        .ToListAsync();
                    var scope = await _authorization.GetMutationScopeAsync(context, request.ProjectId);
                    TaskMutationGuard.CheckChanges(scope, request, details, attemptedRemovalIds, attemptedRemovalAssignees);
                    if (request.TaskName != null) await RenameTaskAsync(context, request, scope, details);
                    else if (request.Phases.Any(p => p.IsNew))
                    {
                        var taskName = await context.Tasks.Where(t => t.Id == request.TaskId).Select(t => t.Name).SingleAsync();
                        await TaskMutationGuard.EnsureUniqueTaskNameAsync(context, request.ProjectId, taskName, request.TaskId);
                    }
                    if (planningOnly)
                        foreach (var phase in request.Phases.Where(p => !p.IsRemoved))
                            TaskLifecycleGuard.CheckExecution(phase.Values, phase.IsNew ? null : details.SingleOrDefault(d => d.Id == phase.TaskDetailId && d.ProjectPhaseId == phase.ProjectPhaseId));
                    var projectPhases = await context.ProjectPhases
                        .Where(p => p.ProjectId == request.ProjectId && phaseIds.Contains(p.Id)).ToListAsync();
                    var fields = await context.ProjectPhaseCustomFields.AsNoTracking()
                        .Where(f => f.ProjectPhase.ProjectId == request.ProjectId && phaseIds.Contains(f.ProjectPhaseId)).ToListAsync();
                    var fieldIds = fields.Select(f => f.Id).ToList();
                    var values = await context.TaskCustomValues
                        .Where(v => v.TaskId == request.TaskId && fieldIds.Contains(v.CustomFieldId)).ToListAsync();
                    var requestedStaff = request.Phases.Where(p => !p.IsRemoved)
                        .SelectMany(p => new[] { p.Values.AssigneeId.GetValueOrDefault(), p.Values.InternalReviewerId.GetValueOrDefault() }).ToList();
                    var staffOptions = await context.Staffs.AsNoTracking().Where(s => requestedStaff.Contains(s.Id))
                        .Select(StaffOptionProjection).ToListAsync();
                    var staffIds = staffOptions.Select(s => s.Id).ToHashSet();
                    var eligibleStaffIds = staffOptions.Where(s => WBSAssigneeEligibility.IsEligible(s.StaffId, s.HasAdministratorRole))
                        .Select(s => s.Id).ToHashSet();
                    var removedDetails = new List<TaskDetail>();
                    var removedValues = new List<TaskCustomValue>();
                    if (request.Phases.Count > 0)
                        context.TaskCustomValues.AddRange(WBSRowUpdater.Apply(request, details, fields, values, staffIds, eligibleStaffIds,
                            projectPhases, attemptedCreationIds, attemptedRemovalIds, removedDetails, removedValues, planningOnly));
                    await TaskMutationGuard.EnsureNoLinkedReviewsAsync(context, removedDetails.Select(d => d.Id).ToArray());
                    context.TaskCustomValues.RemoveRange(removedValues);
                    context.TaskDetails.RemoveRange(removedDetails);
                    var addedDetails = details.Where(d => d.Id == 0).ToList();
                    context.TaskDetails.AddRange(addedDetails);
                    await context.SaveChangesAsync();
                    foreach (var detail in addedDetails) attemptedCreationIds[detail.ProjectPhaseId] = detail.Id;
                    foreach (var detail in removedDetails)
                    {
                        attemptedRemovalIds[detail.ProjectPhaseId] = detail.Id;
                        attemptedRemovalAssignees[detail.ProjectPhaseId] = detail.StaffId;
                    }
                    var result = new WBSRowSaveResultDTO
                    {
                        TaskDetailIds = details.Where(d => phaseIds.Contains(d.ProjectPhaseId)).ToDictionary(d => d.ProjectPhaseId, d => d.Id),
                        RemovedPhaseIds = request.Phases.Where(p => p.IsRemoved).Select(p => p.ProjectPhaseId).ToHashSet()
                    };
                    await transaction.CommitAsync();
                    return result;
                }
                catch (Exception ex)
                {
                    try { await transaction.RollbackAsync(); }
                    catch
                    {
                        // A commit may already have completed. Preserve its original failure so
                        // the execution strategy can retry and verify the exact saved identities.
                    }
                    if (TaskMutationGuard.IsLinkedReviewConstraintViolation(ex))
                        throw new WBSRowEditing.LinkedExternalReviewsException(wholeTask: false, innerException: ex);
                    throw;
                }
            });
        }
        public async Task<List<CodePhaseDTO>> GetAllCodePhaseAsync(int projectId)
        {
            using var _context = _dbContextFactory.CreateDbContext();
            return await _context.TaskDetails
                .Include(e => e.Task)
                .Include(e => e.Staff)
                .Include(e => e.ProjectPhase)
                .Include(e => e.ProjectPhase.PhaseMaster)
                .Where(e => e.ProjectPhase.ProjectId == projectId)
                .Where(e => e.ProjectPhaseId == e.ProjectPhase.PhaseMasterId)
                .Where(e => e.ProjectPhase.PhaseMasterId == 1)
                .Where(e => e.ProjectPhase.PhaseMasterId == e.ProjectPhase.PhaseMaster.Id)
                .Select(e => new CodePhaseDTO
                {
                    Assignee = e.Staff.Name,
                    Pgm = e.Task.Name,
                    Loc = 999,
                    PlannedManDays = 99,
                    PlannedStart = e.PlanStartDate,
                    PlannedEnd = e.PlanEndDate,
                    ActualStart = e.ActualStartDate,
                    ActualEnd = e.ActualEndDate,
                    ManualCorrectionHours = 99,
                    InvestigationHours = 99,
                    QaReportHours = 99,
                    Internal_Support_ReviewerHours = 99,
                    ExternalReviewHours = 99,
                    TotalManHours = (1 + 2 + 3 + 4 + 5),
                    Days = (decimal?)1.5,
                    QANumbers = "12,1,9",
                    Remark = e.Remark
                })
                .ToListAsync();
        }

        public async Task<List<UTCreationPhaseDTO>> GetAllUTCreationPhaseAsync(int projectId)
        {
            using var _context = _dbContextFactory.CreateDbContext();
            return await _context.TaskDetails
                .Include(e => e.Task)
                .Include(e => e.Staff)
                .Include(e => e.ProjectPhase)
                .Include(e => e.ProjectPhase.PhaseMaster)
                .Where(e => e.ProjectPhase.ProjectId == projectId)
                .Where(e => e.ProjectPhaseId == e.ProjectPhase.PhaseMasterId)
                .Where(e => e.ProjectPhase.PhaseMasterId == 1)
                .Where(e => e.ProjectPhase.PhaseMasterId == e.ProjectPhase.PhaseMaster.Id)
                .Select(e => new UTCreationPhaseDTO
                {
                    Assignee = e.Staff.Name,
                    PlannedManDays = 99,
                    PlanTestCaseCount = 99,
                    PlannedStart = e.PlanStartDate,
                    PlannedEnd = e.PlanEndDate,
                    ActualStart = e.ActualStartDate,
                    ActualEnd = e.ActualEndDate,
                    ActualTestCaseCount = 99,
                    ManHour = 99,
                    InternalReviewerManHour = 99,
                    ExternalReviewModificationManHour = 99,
                    TotalManHours = (1 + 2 + 3),
                    Days = (decimal?)1.5,
                    Remark = e.Remark
                })
                .ToListAsync();
        }

        public async Task<List<WBSGridRowDTO>> GetAllWBSTaskDetialAsync(int projectId)
        {
            return (await GetWBSGridDataAsync(projectId)).Rows;
        }

        public async Task<WBSGridDataDTO> GetWBSGridDataAsync(int projectId)
        {
            using var context = _dbContextFactory.CreateDbContext();
            var phases = await LoadProjectPhasesAsync(context, projectId);
            var gridData = new WBSGridDataDTO { Phases = phases };
            if (phases.Count == 0)
                return gridData;

            var taskDetails = await context.TaskDetails
                .AsNoTracking()
                .Include(d => d.Task)
                .Include(d => d.Staff)
                .Where(d => d.ProjectPhase.ProjectId == projectId)
                .ToListAsync();
            if (taskDetails.Count == 0)
                return gridData;

            var reviewerIds = taskDetails.Select(d => d.InternalReviewerId).Distinct().ToList();
            var reviewers = await context.Staffs.AsNoTracking()
                .Where(s => reviewerIds.Contains(s.Id))
                .ToListAsync();

            var taskIds = taskDetails.Select(d => d.TaskId).Distinct().ToList();
            var fieldIds = phases.SelectMany(p => p.CustomColumns).Select(f => f.Id).ToList();
            var customValues = fieldIds.Count == 0
                ? new List<TaskCustomValue>()
                : await context.TaskCustomValues.AsNoTracking()
                    .Where(v => taskIds.Contains(v.TaskId) && fieldIds.Contains(v.CustomFieldId))
                    .ToListAsync();

            gridData.Rows = BuildGridRows(phases, taskDetails, reviewers, customValues);
            return gridData;
        }

        private static List<WBSGridRowDTO> BuildGridRows(
            List<WBSPhaseDTO> phases, List<TaskDetail> taskDetails,
            List<Staff> reviewers, List<TaskCustomValue> customValues)
        {
            ValidateProjectPhases(phases);
            var projectPhaseIds = phases.Select(p => p.ProjectPhaseId!.Value).ToHashSet();
            if (taskDetails.Any(d => !projectPhaseIds.Contains(d.ProjectPhaseId)))
                throw new InvalidOperationException("WBS task details reference a phase outside the loaded metadata. Refresh the grid to reload the project's phases.");

            var duplicateDetail = taskDetails.GroupBy(d => (d.TaskId, d.ProjectPhaseId))
                .FirstOrDefault(g => g.Count() > 1);
            if (duplicateDetail != null)
                throw new InvalidOperationException(
                    $"Task {duplicateDetail.Key.TaskId} has multiple details for project phase {duplicateDetail.Key.ProjectPhaseId}.");

            var duplicateValue = customValues.GroupBy(v => (v.TaskId, v.CustomFieldId))
                .FirstOrDefault(g => g.Count() > 1);
            if (duplicateValue != null)
                throw new InvalidOperationException(
                    $"Task {duplicateValue.Key.TaskId} has multiple values for custom field {duplicateValue.Key.CustomFieldId}.");

            var detailsByKey = taskDetails.ToDictionary(d => (d.TaskId, d.ProjectPhaseId));
            var valuesByKey = customValues.ToDictionary(v => (v.TaskId, v.CustomFieldId), v => v.Value);
            var reviewersById = reviewers.ToDictionary(s => s.Id);
            var rows = new List<WBSGridRowDTO>();

            foreach (var taskId in taskDetails.Select(d => d.TaskId).Distinct().OrderBy(id => id))
            {
                var row = new WBSGridRowDTO { TaskId = taskId };
                foreach (var phase in phases)
                {
                    var detailDto = new WBSTaskDetailDTO
                    {
                        TaskId = taskId,
                        ProjectPhaseId = phase.ProjectPhaseId,
                        ProjectPhaseMasterId = phase.PhaseId,
                        TaskStatus = null,
                        CustomColumns = phase.CustomColumns.Select(field => new WBSPhaseCustomColumnDto
                        {
                            Id = field.Id,
                            ProjectPhaseId = field.ProjectPhaseId,
                            FieldName = field.FieldName,
                            DataType = field.DataType,
                            IsRequired = field.IsRequired,
                            ShowInGrid = field.ShowInGrid,
                            DisplayOrder = field.DisplayOrder,
                            Placeholder = field.Placeholder,
                            Unit = field.Unit,
                            Value = valuesByKey.GetValueOrDefault((taskId, field.Id)) ?? string.Empty
                        }).ToList()
                    };

                    if (detailsByKey.TryGetValue((taskId, phase.ProjectPhaseId!.Value), out var detail))
                    {
                        detailDto.TaskDetialId = detail.Id;
                        detailDto.TaskName = detail.Task?.Name;
                        detailDto.AssigneeId = detail.StaffId;
                        detailDto.AssigneePhoto = detail.Staff?.PhotoUrl;
                        detailDto.AssigneeName = detail.Staff?.Name;
                        detailDto.PlanStartDate = detail.PlanStartDate;
                        detailDto.PlanEndDate = detail.PlanEndDate;
                        detailDto.ActualStartDate = detail.ActualStartDate;
                        detailDto.ActualEndDate = detail.ActualEndDate;
                        detailDto.PlanManHour = detail.ManHours;
                        detailDto.ActualManHour = detail.ActualManHours;
                        detailDto.InternalReviewerId = detail.InternalReviewerId;
                        reviewersById.TryGetValue(detail.InternalReviewerId.GetValueOrDefault(), out var reviewer);
                        detailDto.InternalReviewerPhoto = reviewer?.PhotoUrl ?? string.Empty;
                        detailDto.InternalReviewerName = reviewer?.Name ?? string.Empty;
                        detailDto.Remark = detail.Remark;
                        detailDto.TaskStatus = detail.TaskStatus;
                    }
                    row.Phases.Add(detailDto);
                }
                row.HasUnassignedCustomValues = row.Phases.Where(p => !p.HasTaskDetail)
                    .SelectMany(p => p.CustomColumns ?? [])
                    .Any(f => valuesByKey.ContainsKey((taskId, f.Id)));
                rows.Add(row);
            }
            return rows;
        }

        private static void ValidateProjectPhases(List<WBSPhaseDTO> phases)
        {
            if (phases.Any(p => !p.ProjectPhaseId.HasValue))
                throw new InvalidOperationException("WBS project phases must include their project-phase identifiers.");

            var duplicatePhase = phases.GroupBy(p => p.PhaseId).FirstOrDefault(g => g.Count() > 1);
            if (duplicatePhase != null)
                throw new InvalidOperationException(
                    $"Multiple project-phase records reference phase master {duplicatePhase.Key}; the WBS grid requires an unambiguous phase mapping.");
        }

        public async Task<int> GetDistinctTaskCountByProjectAsync(int projectId)
        {
            using var _context = _dbContextFactory.CreateDbContext();

            var taskIdsQuery = _context.TaskDetails
                .Where(e => e.ProjectPhaseId == e.ProjectPhase.Id)
                .Where(e => e.ProjectPhase.ProjectId == projectId)
                .Where(e => e.ProjectPhase.PhaseMasterId == e.ProjectPhase.PhaseMaster.Id)
                .Where(e => e.TaskId == e.Task.Id)
                .Select(e => e.TaskId)
                .Distinct();

            return await taskIdsQuery.CountAsync();
        }

        public async Task<List<WBSPhaseDTO>> GetWBSPhasesByProjectIDAsync(int projectId)
        {
            using var _context = _dbContextFactory.CreateDbContext();
            return await LoadProjectPhasesAsync(_context, projectId);
        }

        private static async Task<List<WBSPhaseDTO>> LoadProjectPhasesAsync(ApplicationDbContext context, int projectId)
        {
            var phases = await context.ProjectPhases.AsNoTracking()
                .Where(e => e.ProjectId == projectId)
                .OrderBy(e => e.PhaseMasterId)
                .Select(e => new WBSPhaseDTO
                {
                    PhaseId = e.PhaseMasterId,
                    ProjectPhaseId = e.Id,
                    Name = e.PhaseMaster.Name ?? string.Empty,
                    Status = true
                })
                .ToListAsync();

            ValidateProjectPhases(phases);
            if (phases.Count == 0)
                return phases;

            var phaseIds = phases.Select(p => p.ProjectPhaseId!.Value).ToList();
            var fields = await context.ProjectPhaseCustomFields.AsNoTracking()
                .Where(f => phaseIds.Contains(f.ProjectPhaseId))
                .OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id)
                .Select(f => new WBSPhaseCustomColumnDto
                {
                    Id = f.Id,
                    ProjectPhaseId = f.ProjectPhaseId,
                    FieldName = f.FieldName,
                    DataType = f.DataType,
                    IsRequired = f.IsRequired,
                    ShowInGrid = f.ShowInGrid,
                    DisplayOrder = f.DisplayOrder,
                    Placeholder = f.Placeholder,
                    Unit = f.Unit
                }).ToListAsync();

            foreach (var phase in phases)
                phase.CustomColumns = fields.Where(f => f.ProjectPhaseId == phase.ProjectPhaseId).ToList();
            return phases;
        }

        public async Task<List<WBSPhaseDTO>> GetAllWBSPhasesAsync()
        {
            using var _context = _dbContextFactory.CreateDbContext();
            return await _context.PhaseMasters
                .Select(g => new WBSPhaseDTO
                {
                    PhaseId = g.Id,
                    Name = g.Name ?? string.Empty,
                    Status = true
                })
                .OrderBy(e => e.PhaseId)
                .ToListAsync();
        }

        public Task<List<ProjectResponseDto>> GetActiveProjectsAsync() => GetActiveProjectsAsync(null);

        public Task<List<ProjectResponseDto>> GetActiveProjectsByTeamAsync(int teamId) => GetActiveProjectsAsync(teamId);

        private async Task<List<ProjectResponseDto>> GetActiveProjectsAsync(int? teamId)
        {
            using var _context = _dbContextFactory.CreateDbContext();

            // The service authorizes all-team access before choosing a null team.
            // Retain active/configured-phase eligibility for both scopes.
            return await _context.Projects
                .Where(p => (!teamId.HasValue || p.TeamId == teamId.Value) && p.IsActive)
                .Where(p => _context.ProjectPhases.Any(pp => pp.ProjectId == p.Id))
                /*.Where(p => _context.TaskDetails.Any(td => td.ProjectPhase != null && td.ProjectPhase.ProjectId == p.Id))*/
                .Select(p => new ProjectResponseDto
                {
                    Id = p.Id,
                    Name = p.Name,
                    TeamId = p.TeamId,
                    TeamName = p.Team != null ? p.Team.Name : string.Empty,
                    PlanStartDate = p.PlanStartDate,
                    PlanEndDate = p.PlanEndDate,
                    ActualStartDate = p.ActualStartDate,
                    ActualEndDate = p.ActualEndDate,
                    IsActive = p.IsActive,
                    MemberCount = p.Members.Where(m => m.IsCurrent && m.EndDate == null).Select(m => m.StaffId).Distinct().Count(),
                    PhaseCount = p.Phases.Count
                })
                .ToListAsync();
        }
       // private Task<List<ProjectResponseDto>> GetActiveProjectsAsync(int? teamId) =>
           // GetProjectsAsync(ProjectLens.Shared.Services.TaskProjectLifecycleView.Active, teamId);
    }
}
