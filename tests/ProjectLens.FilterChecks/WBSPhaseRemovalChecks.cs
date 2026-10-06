using ProjectLens.Application.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

internal static class WBSPhaseRemovalChecks
{
    public static void Run(Action<bool, string> check)
    {
        var f = new Fixture();
        var draft = f.Row.Clone();
        draft.Phases[0].AssigneeId = null;
        draft.Phases[0].PlanEndDate = null;
        draft.Phases[0].CustomColumns![0].Value = "Unsaved invalid value";
        var request = WBSRowEditing.CreateRequest(1, f.Row, draft, removedPhaseIds: new HashSet<int> { 101 });
        var removal = request.Phases.Single();
        check(removal.IsRemoved && !removal.IsNew && removal.TaskDetailId == 501 &&
              removal.Original.CustomValues.Keys.ToHashSet().SetEquals([11, 77]) &&
              removal.Original.CustomValues[77] == "Hidden" && WBSRowEditing.ValuesEqual(removal.Original, removal.Values),
            "Phase-removal payload preserves persisted identity and hidden snapshot while ignoring draft edits");
        var deletedDetails = new List<TaskDetail>();
        var deletedValues = new List<TaskCustomValue>();
        var added = Apply(f, request, deletedDetails, deletedValues);
        check(added.Count == 0 && deletedDetails.Select(d => d.Id).SequenceEqual([501]) &&
              deletedValues.Select(v => v.CustomFieldId).ToHashSet().SetEquals([11, 77]) &&
              f.Details.Single().Id == 502 && f.Values.Select(v => v.CustomFieldId).ToHashSet().SetEquals([22, 99]),
            "Phase removal selects both visible and hidden values without touching other phases or projects");
        check(f.Row.Phases[0].HasTaskDetail && f.Row.Phases[0].CustomColumns![0].Value == "5",
            "Staging and saving requests do not mutate the loaded DTO snapshot");

        f = new();
        check(WBSRowEditing.CreateRequest(1, f.Row, f.Row.Clone(), removedPhaseIds: new HashSet<int>()).Phases.Count == 0,
            "Undoing a staged phase removal restores the unchanged save payload");
        ExpectFailure(() => WBSRowEditing.CreateRequest(1, f.Row, f.Row.Clone(), removedPhaseIds: new HashSet<int> { 303 }),
            "An empty phase cannot be marked for persisted removal", check);
        ExpectFailure(() => WBSRowEditing.CreateRequest(1, f.Row, f.Row.Clone(), new HashSet<int> { 101 }, new HashSet<int> { 101 }),
            "A phase cannot be staged for both addition and removal", check);
        ExpectFailure(() => WBSRowEditing.CreateRequest(1, f.Row, f.Row.Clone(), removedPhaseIds: new HashSet<int> { 999 }),
            "Removal IDs outside the loaded phase layout are rejected", check);
        ExpectFailure(() => WBSRowEditing.CreateRequest(1, f.Row, f.Row.Clone(), removedPhaseIds: new HashSet<int> { 101, 202 }),
            "The request builder prevents removing every project phase without a replacement", check);
        draft = f.Row.Clone();
        draft.Phases[0].TaskDetialId = 999;
        ExpectFailure(() => WBSRowEditing.CreateRequest(1, f.Row, draft, removedPhaseIds: new HashSet<int> { 101 }),
            "Removal cannot disguise a changed task-detail identity", check);

        void Reject(Action<Fixture, WBSRowUpdateRequestDTO> mutate, string name, bool includeUpdate = false)
        {
            var fixture = new Fixture();
            var changed = fixture.Row.Clone();
            if (includeUpdate) changed.Phases[1].Remark = "Updated";
            var update = WBSRowEditing.CreateRequest(1, fixture.Row, changed, removedPhaseIds: new HashSet<int> { 101 });
            mutate(fixture, update);
            var originalDetails = fixture.Details.ToArray();
            var originalRemarks = fixture.Details.Select(d => d.Remark).ToArray();
            var originalValues = fixture.Values.Select(v => (v.CustomFieldId, v.Value)).ToArray();
            var removedDetails = new List<TaskDetail>();
            var removedValues = new List<TaskCustomValue>();
            ExpectFailure(() => Apply(fixture, update, removedDetails, removedValues), name, check);
            check(originalDetails.SequenceEqual(fixture.Details) && originalRemarks.SequenceEqual(fixture.Details.Select(d => d.Remark)) &&
                  originalValues.SequenceEqual(fixture.Values.Select(v => (v.CustomFieldId, v.Value))) && removedDetails.Count == 0 && removedValues.Count == 0,
                name + " leaves every entity and deletion output unchanged");
        }
        Reject((x, r) => r.Phases[0].IsNew = true, "Conflicting phase operation flags");
        Reject((x, r) => r.ProjectId = 2, "Cross-project phase removal");
        Reject((x, r) => r.TaskId = 10, "Cross-task phase removal");
        Reject((x, r) => r.Phases[0].TaskDetailId = 502, "A phase removal using another detail ID");
        Reject((x, r) => r.Phases[0].ProjectPhaseId = 404, "A phase removal using another project's phase");
        Reject((x, r) => x.Values.Single(v => v.CustomFieldId == 77).Value = "Concurrent hidden change", "Stale hidden custom values");
        Reject((x, r) => x.Details[0].Remark = "Concurrent scalar change", "Stale phase detail snapshots");
        Reject((x, r) => x.Details[0].ActualManHours = 9m, "Concurrent actual-hours changes before removal");
        Reject((x, r) => x.Fields.Add(new() { Id = 78, ProjectPhaseId = 101, FieldName = "New hidden", DataType = "String" }),
            "Changed hidden custom-field definitions");
        Reject((x, r) => r.Phases[0].Original.CustomValues.Remove(77), "An incomplete phase-removal snapshot");
        Reject((x, r) => r.Phases.Add(r.Phases[0]), "Duplicate phase removal operations");
        Reject((x, r) => r.Phases[1].Values.AssigneeId = 999, "An invalid retained phase after staged removal", true);
        Reject((x, r) => r.Phases.Add(Removal(x.Row.Phases[1])), "The backend's final-phase protection");

        f = new();
        request = WBSRowEditing.CreateRequest(1, f.Row, f.Row.Clone(), removedPhaseIds: new HashSet<int> { 101 });
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [], [], f.ProjectPhases),
            "Removals require explicit detail and custom-value deletion outputs", check);
        check(f.Details.Count == 2 && f.Values.Count == 4, "Missing deletion tracking leaves stored entities unchanged");
        request.Phases[0].Values = new();
        Apply(f, request, [], []);
        check(f.Details.Count == 1, "Removed phases skip desired-value validation and staff requirements");

        f = new();
        f.Details.RemoveAt(1);
        f.Row.Phases[1].TaskDetialId = null;
        draft = f.Row.Clone();
        FillNewPhase(draft.Phases[2]);
        request = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 303 }, new HashSet<int> { 101 });
        added = Apply(f, request, [], [], staffIds: [1, 2]);
        check(f.Details.Single().ProjectPhaseId == 303 && f.Details.Single().Id == 0 &&
              added.Single().CustomFieldId == 33 && !f.Values.Any(v => v.CustomFieldId is 11 or 77),
            "A single atomic save can remove the last old phase while adding its replacement");

        f = new();
        draft = f.Row.Clone();
        FillNewPhase(draft.Phases[2]);
        draft.Phases[1].Remark = "Retained update";
        request = WBSRowEditing.CreateRequest(1, f.Row, draft, new HashSet<int> { 303 }, new HashSet<int> { 101 });
        deletedDetails = [];
        deletedValues = [];
        added = Apply(f, request, deletedDetails, deletedValues, staffIds: [1, 2]);
        f.Details.Single(d => d.ProjectPhaseId == 303).Id = 503;
        f.Values.AddRange(added);
        var replayRemovedDetails = new List<TaskDetail>();
        var replayRemovedValues = new List<TaskCustomValue>();
        added = WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2], f.ProjectPhases,
            new Dictionary<int, int> { [303] = 503 }, new Dictionary<int, int> { [101] = 501 }, replayRemovedDetails, replayRemovedValues);
        check(added.Count == 0 && replayRemovedDetails.Count == 0 && replayRemovedValues.Count == 0 &&
              f.Details.Count == 2 && f.Details.Single(d => d.ProjectPhaseId == 202).Remark == "Retained update",
            "An ambiguous-commit replay safely verifies mixed add, update, and removal identities");

        f = new();
        request = WBSRowEditing.CreateRequest(1, f.Row, f.Row.Clone(), removedPhaseIds: new HashSet<int> { 101 });
        Apply(f, request, [], []);
        ExpectFailure(() => Apply(f, request, [], []), "An absent phase cannot be removed by a separate invocation", check);
        f.Details.Add(Fixture.Detail(900, 101));
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [], [], f.ProjectPhases,
            attemptedRemovalIds: new Dictionary<int, int> { [101] = 501 }, removedDetails: [], removedCustomValues: []),
            "A retry cannot delete a newly created replacement detail for the same phase", check);
        check(f.Details.Any(d => d.Id == 900), "Replacement phases remain intact after a rejected retry");
        f.Details.RemoveAll(d => d.Id == 900);
        f.Values.Add(new() { TaskId = 9, CustomFieldId = 77, Value = "" });
        ExpectFailure(() => WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [], [], f.ProjectPhases,
            attemptedRemovalIds: new Dictionary<int, int> { [101] = 501 }, removedDetails: [], removedCustomValues: []),
            "A deletion retry rejects custom values recreated after the original commit", check);
    }

    private static List<TaskCustomValue> Apply(Fixture f, WBSRowUpdateRequestDTO request,
        List<TaskDetail> removedDetails, List<TaskCustomValue> removedValues, HashSet<int>? staffIds = null) =>
        WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, staffIds ?? [], staffIds ?? [], f.ProjectPhases,
            removedDetails: removedDetails, removedCustomValues: removedValues);

    private static WBSPhaseUpdateDTO Removal(WBSTaskDetailDTO phase) => new()
    {
        TaskDetailId = phase.TaskDetialId, ProjectPhaseId = phase.ProjectPhaseId!.Value, IsRemoved = true,
        Original = WBSRowEditing.ReadValues(phase, true)
    };

    private static void FillNewPhase(WBSTaskDetailDTO phase)
    {
        phase.AssigneeId = 1;
        phase.InternalReviewerId = 2;
        phase.PlanStartDate = new(2026, 10, 1);
        phase.PlanEndDate = new(2026, 10, 5);
        phase.PlanManHour = 3.5m;
        phase.TaskStatus = 1;
        phase.Remark = "New";
        phase.CustomColumns![0].Value = "7";
    }

    private static void ExpectFailure(Action action, string name, Action<bool, string> check)
    {
        try { action(); check(false, name + " should be rejected"); }
        catch (InvalidOperationException) { check(true, name + " is rejected"); }
    }

    private sealed class Fixture
    {
        public List<ProjectPhase> ProjectPhases { get; } =
            [new() { Id = 101, ProjectId = 1 }, new() { Id = 202, ProjectId = 1 }, new() { Id = 303, ProjectId = 1 }];
        public List<ProjectPhaseCustomField> Fields { get; } =
            [new() { Id = 11, ProjectPhaseId = 101, FieldName = "Count", DataType = "Integer", ShowInGrid = true, IsRequired = true },
             new() { Id = 77, ProjectPhaseId = 101, FieldName = "Hidden", DataType = "String", ShowInGrid = false, IsRequired = true },
             new() { Id = 22, ProjectPhaseId = 202, FieldName = "Count", DataType = "Decimal", ShowInGrid = true },
             new() { Id = 33, ProjectPhaseId = 303, FieldName = "Count", DataType = "Integer", ShowInGrid = true }];
        public List<TaskDetail> Details { get; } = [Detail(501, 101), Detail(502, 202)];
        public List<TaskCustomValue> Values { get; } =
            [new() { TaskId = 9, CustomFieldId = 11, Value = "5" }, new() { TaskId = 9, CustomFieldId = 77, Value = "Hidden" },
             new() { TaskId = 9, CustomFieldId = 22, Value = "3.5" }, new() { TaskId = 9, CustomFieldId = 99, Value = "Other project" }];
        public WBSGridRowDTO Row { get; }

        public Fixture()
        {
            Row = new() { TaskId = 9, Phases = ProjectPhases.Select(phase =>
            {
                var detail = Details.SingleOrDefault(d => d.ProjectPhaseId == phase.Id);
                return new WBSTaskDetailDTO
                {
                    TaskDetialId = detail?.Id, ProjectPhaseId = phase.Id, TaskId = 9,
                    AssigneeId = detail?.StaffId, InternalReviewerId = detail?.InternalReviewerId,
                    PlanStartDate = detail?.PlanStartDate, PlanEndDate = detail?.PlanEndDate,
                    PlanManHour = detail?.ManHours, ActualManHour = detail?.ActualManHours,
                    TaskStatus = detail?.TaskStatus, Remark = detail?.Remark,
                    CustomColumns = Fields.Where(f => f.ProjectPhaseId == phase.Id).Select(f => new WBSPhaseCustomColumnDto
                    {
                        Id = f.Id, ProjectPhaseId = f.ProjectPhaseId, FieldName = f.FieldName, DataType = f.DataType,
                        ShowInGrid = f.ShowInGrid, IsRequired = f.IsRequired,
                        Value = Values.SingleOrDefault(v => v.CustomFieldId == f.Id)?.Value ?? ""
                    }).ToList()
                };
            }).ToList() };
        }

        public static TaskDetail Detail(int id, int phaseId) => new()
        {
            Id = id, TaskId = 9, ProjectPhaseId = phaseId, ProjectPhase = new() { Id = phaseId, ProjectId = 1 },
            StaffId = 1, InternalReviewerId = 2, PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 5),
            ManHours = 3.5m, ActualManHours = 4.5m, TaskStatus = 1, Remark = "Original"
        };
    }
}
