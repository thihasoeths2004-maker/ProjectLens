using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.DTOs;
using ProjectLens.Shared.Constants;
using ProjectLens.Infrastructure;
using ProjectLens.Application.Repositories;
using ProjectLens.Shared.Services;

namespace ProjectLens.Application.Services
{
    public class TaskPhaseEntryService : ITaskPhaseEntryService
    {
        private readonly ITaskPhaseEntryRepository _repository;
        private readonly IDbContextFactory<ApplicationDbContext> _factory;
        private readonly ITaskAuthorization _authorization;

        public TaskPhaseEntryService(
            ITaskPhaseEntryRepository repository,
            IDbContextFactory<ApplicationDbContext> factory,
            ITaskAuthorization authorization)
        {
            _repository = repository;
            _factory = factory;
            _authorization = authorization;
        }

        public async Task<int> CreateAsync(TaskCreateDto dto)
        {
            await _authorization.EnsurePermissionAsync(dto.ProjectId, "tasks.create");
            if (string.IsNullOrWhiteSpace(dto.Name))
                throw new ArgumentException("Task name is required.", nameof(dto));
            var includedPhases = TaskCreationValidation.GetIncludedPhases(dto.Phases);
            foreach (var phase in includedPhases)
            {
                var issues = TaskCreationValidation.ValidatePhase(phase);
                if (issues.Count > 0)
                    throw new ArgumentException($"{phase.PhaseName}: {string.Join(" ", issues)}", nameof(dto));
            }
            await using var context =
                await _factory.CreateDbContextAsync();

            var strategy =
                context.Database.CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                await using var transaction =
                    await context.Database.BeginTransactionAsync();

                try
                {
                    var lifecycle = await TaskLifecycleGuard.LockEditableAsync(context, dto.ProjectId);
                    await _authorization.EnsurePermissionAsync(dto.ProjectId, "tasks.create");
                    if (TaskProjectLifecycleRules.IsPreparation(lifecycle.Status, lifecycle.IsActive))
                        foreach (var phase in includedPhases)
                            TaskLifecycleGuard.CheckExecution(new WBSPhaseValuesDTO
                            {
                                TaskStatus = phase.TaskStatus, ActualStartDate = phase.ActualStartDate,
                                ActualEndDate = phase.ActualEndDate, ActualManHour = phase.ActualManHours
                            }, null);
                    var phaseIds = includedPhases.Select(phase => phase.ProjectPhaseId).ToList();
                    if (phaseIds.Count == 0 || phaseIds.Distinct().Count() != phaseIds.Count ||
                        await context.ProjectPhases.CountAsync(phase => phase.ProjectId == dto.ProjectId && phaseIds.Contains(phase.Id)) != phaseIds.Count)
                        throw new ArgumentException("Every task phase must belong to the selected project.", nameof(dto));
                    var fields = await context.ProjectPhaseCustomFields
                        .Where(field => phaseIds.Contains(field.ProjectPhaseId))
                        .Select(field => new WBSPhaseCustomColumnDto
                        {
                            Id = field.Id, FieldName = field.FieldName,
                            DataType = field.DataType, IsRequired = field.IsRequired
                        }).ToListAsync();
                    var customValues = CustomFieldTypes.NormalizeValues(fields, dto.CustomValues);
                    var selectedStaff = includedPhases.SelectMany(phase => new[] { phase.StaffId, phase.InternalReviewerId })
                        .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
                    var validStaff = await context.MemberAssignedProjects
                        .Where(member => member.ProjectId == dto.ProjectId && member.IsCurrent && member.EndDate == null && selectedStaff.Contains(member.StaffId))
                        .Select(member => member.StaffId).Distinct().CountAsync();
                    if (validStaff != selectedStaff.Count)
                        throw new ArgumentException("Assignees and reviewers must be current project members.", nameof(dto));
                    // 1. CREATE TASK
                    await TaskMutationGuard.EnsureUniqueTaskNameAsync(context, dto.ProjectId, dto.Name);

                    var task = new Tasks
                    {
                        Name = dto.Name.Trim()
                    };

                    context.Tasks.Add(task);

                    await context.SaveChangesAsync();

                    var taskId = task.Id;


                    // 2. CREATE TASK DETAILS

                    foreach (var phase in includedPhases)
                    {
                        var taskDetail = new TaskDetail
                        {
                            TaskId =
                                taskId,

                            ProjectPhaseId =
                                phase.ProjectPhaseId,

                            PlanStartDate =
                                phase.PlanStartDate!.Value,

                            PlanEndDate =
                                phase.PlanEndDate!.Value,

                            ActualStartDate =
                                phase.ActualStartDate,

                            ActualEndDate =
                                phase.ActualEndDate,

                            StaffId =
                                phase.StaffId,

                            Remark =
                                phase.Remark,

                            InternalReviewerId =
                                phase.InternalReviewerId,

                            ManHours =
                                phase.ManHours,

                            ActualManHours = phase.ActualManHours,
                            TaskStatus = phase.TaskStatus
                        };

                        context.TaskDetails.Add(taskDetail);
                    }

                    context.TaskCustomValues.AddRange(customValues.Where(value => value.Value.Length > 0)
                        .Select(value => new TaskCustomValue
                        {
                            TaskId = taskId, CustomFieldId = value.Key, Value = value.Value
                        }));

                    await context.SaveChangesAsync();


                    // 3. COMMIT

                    await transaction.CommitAsync();

                    return taskId;
                }
                catch
                {
                    await transaction.RollbackAsync();

                    throw;
                }
            });
        }




        public async Task<TaskDetailSaveDto?> GetByIdAsync(int id)
        {
            var entity =
                await _repository.GetByIdAsync(id);

            if (entity is null)
                return null;

            return new TaskDetailSaveDto
            {
                ProjectPhaseId =
                    entity.ProjectPhaseId,

                TaskId =
                    entity.TaskId,

                PlanStartDate =
                    entity.PlanStartDate,

                PlanEndDate =
                    entity.PlanEndDate,

                ActualStartDate =
                    entity.ActualStartDate,

                ActualEndDate =
                    entity.ActualEndDate,

                StaffId =
                    entity.StaffId,

                Remark =
                    entity.Remark,

                InternalReviewerId =
    entity.InternalReviewerId,

                ManHours =
                    entity.ManHours,
                ActualManHours = entity.ActualManHours
            };
        }


        public async Task<IEnumerable<TaskDetailSaveDto>> GetAllAsync()
        {
            var entities =
                await _repository.GetAllAsync();

            return entities.Select(entity =>
                new TaskDetailSaveDto
                {
                    ProjectPhaseId =
                        entity.ProjectPhaseId,

                    TaskId =
                        entity.TaskId,

                    PlanStartDate =
                        entity.PlanStartDate,

                    PlanEndDate =
                        entity.PlanEndDate,

                    ActualStartDate =
                        entity.ActualStartDate,

                    ActualEndDate =
                        entity.ActualEndDate,

                    StaffId =
                        entity.StaffId,

                    Remark =
                        entity.Remark,
                    InternalReviewerId =
    entity.InternalReviewerId,

                    ManHours =
                        entity.ManHours,
                    ActualManHours = entity.ActualManHours
                });
        }
    }
}
