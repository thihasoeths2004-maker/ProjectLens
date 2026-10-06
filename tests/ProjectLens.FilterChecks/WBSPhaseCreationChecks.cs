using ProjectLens.Application.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

internal static class WBSPhaseCreationChecks
{
    public static void Run(Action<bool, string> check)
    {
        var f = new Fixture();
        var draft = f.Draft();
        check(WBSRowEditing.CreateRequest(1, f.Row, draft).Phases.Count == 0,
            "An empty phase is never created merely because its draft values changed");
        var request = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 202 });
        check(request.Phases.Count == 1 && request.Phases[0].IsNew && request.Phases[0].TaskDetailId == null &&
              request.Phases[0].ProjectPhaseId == 202 && request.TaskId == 9,
            "An explicit phase addition carries real task and project-phase IDs without a temporary detail ID");
        check(request.Phases[0].Values.CustomValues.Keys.Order().SequenceEqual([21, 22, 23]) &&
              WBSRowEditing.Validate(request.Phases[0].Values, f.Row.Phases[1].CustomColumns!, true).Count == 0,
            "Creation includes hidden custom fields and validates their supplied values");
        draft.Phases[0].Remark = "Edited existing phase";
        request = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 202 });
        var addedValues = WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2], f.ProjectPhases);
        var created = f.Details.Single(d => d.ProjectPhaseId == 202);
        check(f.Details.Count == 2 && created.Id == 0 && created.TaskId == 9 && created.ProjectPhaseId == 202 &&
              created.ManHours == 3.5m && created.ActualManHours == 4.25m &&
              created.StaffId == 2 && created.TaskStatus == 0 && created.PlanStartDate == new DateTime(2026, 10, 2) &&
              f.Details[0].Remark == "Edited existing phase",
            "A row save inserts the missing detail and updates its existing phase together");
        check(addedValues.Count == 2 && addedValues.All(v => v.TaskId == 9) &&
              addedValues.Single(v => v.CustomFieldId == 21).Value == "6" &&
              addedValues.Single(v => v.CustomFieldId == 22).Value == "Hidden required value" &&
              f.Details.All(d => d.ProjectPhaseId != 303),
            "Creation saves visible and hidden values while leaving untouched empty phases absent");

        // Simulate generated IDs and persisted values before an ambiguous commit retry.
        created.Id = 902;
        f.Values.AddRange(addedValues);
        var retryIds = new Dictionary<int, int> { [202] = 902 };
        check(WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2], f.ProjectPhases, retryIds).Count == 0 && f.Details.Count == 2,
            "Retrying this invocation after a committed insert cannot duplicate the task phase or custom values");
        Reject(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2], f.ProjectPhases),
            "A separate save cannot silently adopt a phase another invocation created", check);
        created.Remark = "Other user's change";
        Reject(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2], f.ProjectPhases, retryIds),
            "An ambiguous commit retry cannot overwrite a subsequently changed phase", check);

        f = new();
        draft = f.Draft();
        var rolledBackRequest = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 202 });
        check(WBSRowUpdater.Apply(rolledBackRequest, f.Details, f.Fields, f.Values, [1, 2], [1, 2], f.ProjectPhases,
                  new Dictionary<int, int> { [202] = 902 }).Count == 2 && f.Details.Count == 2,
            "A retry after rollback can recreate an addition that is still absent");

        f = new();
        draft = f.Draft();
        draft.Phases[2].AssigneeId = 1;
        draft.Phases[2].PlanStartDate = new(2026, 10, 3);
        draft.Phases[2].PlanEndDate = new(2026, 10, 5);
        draft.Phases[2].TaskStatus = 0;
        request = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 202, 303 });
        WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2], f.ProjectPhases);
        check(f.Details.Count == 3 && request.Phases.All(p => p.IsNew && p.TaskDetailId == null),
            "One row can explicitly add multiple empty phases without duplicate null-ID rejection");

        void RejectCreation(Action<Fixture, WBSRowUpdateRequestDTO> mutate, string name)
        {
            var fixture = new Fixture();
            var changed = fixture.Draft();
            changed.Phases[0].Remark = "Must not be saved";
            var update = WBSRowEditing.CreateRequest(1, fixture.Row, changed, new HashSet<int> { 202 });
            mutate(fixture, update);
            var count = fixture.Details.Count;
            var remarks = fixture.Details.Select(d => d.Remark).ToArray();
            var values = fixture.Values.Select(v => v.Value).ToArray();
            Reject(() => WBSRowUpdater.Apply(update, fixture.Details, fixture.Fields, fixture.Values, [1, 2], [1, 2], fixture.ProjectPhases), name, check);
            check(count == fixture.Details.Count && remarks.SequenceEqual(fixture.Details.Select(d => d.Remark)) &&
                  values.SequenceEqual(fixture.Values.Select(v => v.Value)), name + " leaves additions and edits unchanged");
        }
        RejectCreation((x, r) => r.Phases.Last().Values.CustomValues[22] = "", "Missing hidden required values");
        RejectCreation((x, r) => r.Phases.Last().Values.CustomValues[21] = "bad", "Invalid new-phase custom numbers");
        RejectCreation((x, r) => r.Phases.Last().Values.PlanStartDate = null, "Missing new-phase planned dates");
        RejectCreation((x, r) => r.Phases.Last().Values.AssigneeId = 999, "An unavailable new-phase assignee");
        RejectCreation((x, r) => r.Phases.Last().Values.InternalReviewerId = 999, "An unavailable new-phase reviewer");
        RejectCreation((x, r) => r.Phases.Last().Values.TaskStatus = null, "A missing new-phase status");
        RejectCreation((x, r) => r.Phases.Last().Values.TaskStatus = WBSDefaults.TASK_STATUS_COMPLETED,
            "A new completed phase without an actual end date");
        RejectCreation((x, r) => r.Phases.Last().TaskDetailId = 900, "A forged detail ID on a creation");
        RejectCreation((x, r) => r.Phases.Last().Values.CustomValues[99] = "foreign", "A foreign custom field on a creation");
        RejectCreation((x, r) => x.ProjectPhases.RemoveAll(p => p.Id == 202), "A removed project phase");
        RejectCreation((x, r) => x.ProjectPhases.Single(p => p.Id == 202).ProjectId = 2, "A project phase belonging to another project");
        RejectCreation((x, r) => x.Details.Clear(), "A task with no membership in the selected project");
        RejectCreation((x, r) => r.TaskId = 99, "A foreign task on a phase creation");
        RejectCreation((x, r) => r.ProjectId = 99, "A foreign project on a phase creation");
        RejectCreation((x, r) => x.Fields.Single(p => p.Id == 23).IsRequired = true,
            "Hidden required values are always checked against server definitions");
        RejectCreation((x, r) => x.Fields.RemoveAll(p => p.Id == 22), "Changed new-phase custom definitions");
        RejectCreation((x, r) => x.Values.Add(new() { TaskId = 9, CustomFieldId = 21, Value = "Another save" }),
            "Custom values changed since the empty phase was loaded");
        RejectCreation((x, r) => r.Phases.Add(r.Phases.Last()), "Duplicate creation requests for the same phase");
        f = new();
        Reject(() => WBSRowEditing.CreateRequest(1, f.Row, f.Row.Clone(), new HashSet<int> { 101 }),
            "An existing phase cannot be staged as a new phase", check);

    }

    private static void Reject(Action action, string name, Action<bool, string> check)
    {
        try { action(); }
        catch (InvalidOperationException) { check(true, name + " is rejected"); return; }
        check(false, name + " should be rejected");
    }

    private sealed class Fixture
    {
        public List<ProjectPhase> ProjectPhases { get; } =
            [new() { Id = 101, ProjectId = 1 }, new() { Id = 202, ProjectId = 1 }, new() { Id = 303, ProjectId = 1 }];
        public List<ProjectPhaseCustomField> Fields { get; } =
            [new() { Id = 21, ProjectPhaseId = 202, FieldName = "Count", DataType = "Integer", ShowInGrid = true },
             new() { Id = 22, ProjectPhaseId = 202, FieldName = "Required hidden", DataType = "String", IsRequired = true },
             new() { Id = 23, ProjectPhaseId = 202, FieldName = "Optional hidden", DataType = "DateTime" }];
        public List<TaskDetail> Details { get; }
        public List<TaskCustomValue> Values { get; } = [];
        public WBSGridRowDTO Row { get; }
        public Fixture()
        {
            Details = [new() { Id = 501, TaskId = 9, ProjectPhaseId = 101, ProjectPhase = ProjectPhases[0],
                StaffId = 1, PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 5), TaskStatus = 1, Remark = "Original" }];
            Row = new() { TaskId = 9, Phases =
                [new() { TaskDetialId = 501, TaskId = 9, ProjectPhaseId = 101, TaskName = "Task", AssigneeId = 1,
                    PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 5), TaskStatus = 1, Remark = "Original" },
                 new() { TaskId = 9, ProjectPhaseId = 202, TaskStatus = null, CustomColumns = Fields.Select(f => new WBSPhaseCustomColumnDto
                    { Id = f.Id, ProjectPhaseId = f.ProjectPhaseId, FieldName = f.FieldName, DataType = f.DataType,
                      IsRequired = f.IsRequired, ShowInGrid = f.ShowInGrid }).ToList() },
                 new() { TaskId = 9, ProjectPhaseId = 303, TaskStatus = null }] };
        }
        public WBSGridRowDTO Draft()
        {
            var draft = Row.Clone();
            draft.Phases[1].AssigneeId = 2;
            draft.Phases[1].PlanStartDate = new(2026, 10, 2);
            draft.Phases[1].PlanEndDate = new(2026, 10, 5);
            draft.Phases[1].TaskStatus = 0;
            draft.Phases[1].PlanManHour = 3.5m;
            draft.Phases[1].ActualManHour = 4.25m;
            draft.Phases[1].CustomColumns![0].Value = "006";
            draft.Phases[1].CustomColumns![1].Value = "Hidden required value";
            return draft;
        }
    }
}
