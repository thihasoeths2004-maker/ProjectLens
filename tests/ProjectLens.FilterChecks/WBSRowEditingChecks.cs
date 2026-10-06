using ProjectLens.Application.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

internal static partial class WBSRowEditingChecks
{
    public static void Run(Action<bool, string> check)
    {
        CheckCancelledPhases(check);
        CheckAssigneeEligibility(check);
        var f = new Fixture();
        var draft = f.Row.Clone();
        draft.Phases[0].Remark = "Draft";
        draft.Phases[0].CustomColumns![0].Value = "6";
        check(f.Row.Phases[0].Remark == "Original" && f.Row.Phases[0].CustomColumns![0].Value == "5",
            "Row drafts isolate scalar and custom values from the displayed row");
        draft.Phases[2].Remark = "Missing phase draft";
        draft.Phases[1].PlanManHour = 4.25m;
        draft.Phases[1].ActualManHour = 5.75m;
        draft.Phases[1].CustomColumns![0].Value = "4.25";
        var request = WBSRowEditing.CreateRequest(1, f.Row, draft);
        check(request.Phases.Select(p => p.ProjectPhaseId).SequenceEqual([101, 202]) &&
              request.Phases[0].Values.CustomValues.Keys.SequenceEqual([11]) &&
              request.Phases[1].Values.CustomValues.Keys.SequenceEqual([22]),
            "Save payload selects changed existing phases and visible custom fields by ID");
        var added = WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(added.Count == 0 && f.Details[0].Remark == "Draft" && f.Details[1].ManHours == 4.25m && f.Details[1].ActualManHours == 5.75m &&
              f.Values.Single(v => v.CustomFieldId == 11).Value == "6" && f.Values.Single(v => v.CustomFieldId == 22).Value == "4.25" &&
              f.Values.Single(v => v.CustomFieldId == 77).Value == "Hidden",
            "Saving updates both phases and preserves hidden fields despite duplicate column labels");
        check(WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2]).Count == 0,
            "Replaying a committed save is idempotent for database retry support");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].ActualManHour = 6.25m;
        request = WBSRowEditing.CreateRequest(1, f.Row, draft);
        check(request.Phases.Single().Original.ActualManHour == 4.5m &&
              request.Phases.Single().Values.ActualManHour == 6.25m && f.Row.Phases[0].ActualManHour == 4.5m,
            "An actual-hours-only edit creates an isolated save with its original concurrency snapshot");
        WBSRowUpdater.Apply(request, f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(f.Details[0].ActualManHours == 6.25m && f.Details[0].ManHours == 3.5m,
            "Saving actual hours preserves the independent planned hours");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].TaskName = "Changed name";
        draft.Phases[0].AssigneePhoto = "Changed photo";
        check(WBSRowEditing.CreateRequest(1, f.Row, draft).Phases.Count == 0,
            "Display names and photos cannot enter a phase update");
        draft.Phases[0].TaskDetialId = 999;
        ExpectFailure(() => WBSRowEditing.CreateRequest(1, f.Row, draft), "Draft identity changes are rejected", check);

        void Reject(Action<Fixture, WBSRowUpdateRequestDTO> mutate, string name)
        {
            var fixture = new Fixture();
            var changed = fixture.Row.Clone();
            changed.Phases[0].Remark = "Changed";
            changed.Phases[1].Remark = "Changed";
            var update = WBSRowEditing.CreateRequest(1, fixture.Row, changed);
            mutate(fixture, update);
            var before = fixture.Details.Select(d => d.Remark).ToArray();
            var beforeDatesAndStatus = fixture.Details.Select(d => (d.TaskStatus, d.ActualStartDate, d.ActualEndDate)).ToArray();
            var beforeCustom = fixture.Values.Select(v => v.Value).ToArray();
            ExpectFailure(() => WBSRowUpdater.Apply(update, fixture.Details, fixture.Fields, fixture.Values, [1, 2], [1, 2]), name, check);
            check(before.SequenceEqual(fixture.Details.Select(d => d.Remark)) && beforeCustom.SequenceEqual(fixture.Values.Select(v => v.Value)) &&
                  beforeDatesAndStatus.SequenceEqual(fixture.Details.Select(d => (d.TaskStatus, d.ActualStartDate, d.ActualEndDate))),
                name + " leaves every phase unchanged");
        }
        Reject((x, r) => r.Phases[1].Values.PlanEndDate = r.Phases[1].Values.PlanStartDate!.Value.AddDays(-1), "Invalid later-phase dates");
        Reject((x, r) => r.ProjectId = 99, "Cross-project updates");
        Reject((x, r) => r.TaskId = 99, "Cross-task updates");
        Reject((x, r) => r.Phases[1].TaskDetailId = 999, "Missing phase records");
        Reject((x, r) => r.Phases.Add(r.Phases[0]), "Duplicate phase updates");
        Reject((x, r) => r.Phases[1].Values.CustomValues[11] = "Foreign", "Fields from another phase");
        Reject((x, r) => x.Fields.RemoveAt(1), "Changed custom field definitions");
        Reject((x, r) => r.Phases[1].Values.AssigneeId = 999, "Removed staff members");
        Reject((x, r) => r.Phases[1].Values.InternalReviewerId = 999, "Removed reviewers");
        Reject((x, r) => r.Phases[1].Values.TaskStatus = 255, "Unsupported task statuses");
        Reject((x, r) => r.Phases[1].Values.TaskStatus = WBSDefaults.TASK_STATUS_COMPLETED,
            "A completed phase without an actual end date");
        foreach (var property in new[] { nameof(WBSTaskDetailDTO.PlanManHour), nameof(WBSTaskDetailDTO.ActualManHour) })
            Reject((x, r) =>
            {
                var values = r.Phases[1].Values;
                values.TaskStatus = WBSDefaults.TASK_STATUS_COMPLETED;
                values.ActualStartDate = new(2026, 10, 1);
                values.ActualEndDate = new(2026, 10, 2);
                if (property == nameof(WBSTaskDetailDTO.PlanManHour)) values.PlanManHour = null;
                else values.ActualManHour = null;
            }, "Completion without " + property);
        Reject((x, r) => r.Phases[1].Values.PlanManHour = 1.001m, "Excess hours precision");
        Reject((x, r) => r.Phases[1].Values.ActualManHour = 1.001m, "Excess actual-hours precision");
        Reject((x, r) => r.Phases[1].Values.ActualManHour = -1m, "Negative actual hours");
        Reject((x, r) => r.Phases[1].Values.ActualManHour = 10000000000000000m, "Actual hours exceeding storage precision");
        Reject((x, r) => r.Phases[1].Values.CustomValues[22] = "bad", "Invalid custom numbers");
        Reject((x, r) => r.Phases[0].Values.CustomValues[11] = "", "Missing required custom values");
        Reject((x, r) => x.Details[1].Remark = "Another user's update", "Stale row snapshots");
        Reject((x, r) => x.Details[1].ActualManHours = 9m, "Concurrent actual-hours changes");
        Reject((x, r) => x.Values.Add(new() { TaskId = 9, CustomFieldId = 22, Value = "Duplicate" }), "Duplicate stored custom values");
        Reject((x, r) => x.Details.Add(x.Details[1]), "Duplicate stored phase records");

        f = new();
        f.Row.Phases[1].CustomColumns![0].Value = "";
        f.Values.RemoveAll(v => v.CustomFieldId == 22);
        draft = f.Row.Clone();
        draft.Phases[1].CustomColumns![0].Value = "7.50";
        added = WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(added.Count == 1 && added[0].TaskId == 9 && added[0].CustomFieldId == 22 && added[0].Value == "7.50",
            "A new custom value uses the task and field IDs");
        f = new();
        draft = f.Row.Clone();
        draft.Phases[1].CustomColumns![0].Value = "";
        draft.Phases[1].InternalReviewerId = null;
        WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(f.Values.Single(v => v.CustomFieldId == 22).Value == "" && f.Details[1].InternalReviewerId == 0,
            "Optional custom values and reviewers can be cleared");
        check(!WBSRowEditing.TryNormalize("Double", "NaN", out _) && !WBSRowEditing.TryNormalize("DateTime", "bad", out _) &&
              WBSRowEditing.TryNormalize("DateTime", "2026-10-02T10:30:00", out var date) && date.StartsWith("2026-10-02T10:30:00"),
            "Custom dates and finite numeric values are validated and serialized invariantly");
        var invalid = WBSRowEditing.ReadValues(new Fixture().Row.Phases[0]);
        invalid.ActualEndDate = DateTime.Today;
        invalid.PlanStartDate = null;
        invalid.PlanManHour = -1;
        check(WBSRowEditing.Validate(invalid, []).Count == 3,
            "Planned dates, actual date dependencies, and nonnegative hours are validated");
        var issues = WBSRowEditing.ValidateFields(invalid, []);
        check(issues.Select(issue => issue.Property).SequenceEqual(["PlanStartDate", "ActualStartDate", "PlanManHour"]) &&
              issues.Select(issue => issue.Message).SequenceEqual(WBSRowEditing.Validate(invalid, [])),
            "Validation attaches precise editor keys while preserving existing validation messages");
        invalid.PlanStartDate = DateTime.Today;
        invalid.PlanEndDate = null;
        check(WBSRowEditing.ValidateFields(invalid, [])[0].Property == "PlanEndDate",
            "A missing planned end date targets the end editor when the start is present");
        var duplicates = new List<WBSPhaseCustomColumnDto>
        {
            new() { Id = 11, FieldName = "Same label", DataType = "String", IsRequired = true, ShowInGrid = true },
            new() { Id = 12, FieldName = "Same label", DataType = "String", IsRequired = true, ShowInGrid = true },
            new() { Id = 13, FieldName = "Changed field", DataType = "String", ShowInGrid = true }
        };
        invalid = WBSRowEditing.ReadValues(new Fixture().Row.Phases[0]);
        invalid.CustomValues = new() { [11] = "", [12] = "" };
        issues = WBSRowEditing.ValidateFields(invalid, duplicates);
        check(issues.Select(issue => issue.Property).SequenceEqual(["CustomField_11", "CustomField_12", null]),
            "Duplicate labels locate distinct custom IDs; changed definitions do not offer an editor target");

        var completion = WBSRowEditing.ReadValues(new Fixture().Row.Phases[0]);
        completion.TaskStatus = WBSDefaults.TASK_STATUS_COMPLETED;
        var completionIssues = WBSRowEditing.ValidateFields(completion, []);
        var completionIssue = completionIssues.Single(issue => issue.Property == nameof(WBSTaskDetailDTO.ActualEndDate));
        check(completionIssues.Count == 2 && completionIssues[0].Property == nameof(WBSTaskDetailDTO.ActualStartDate) &&
              completionIssues[0].Message == "Actual start date is required when the phase status is Completed." &&
              completionIssue.Message == "Actual end date is required when the phase status is Completed.",
            "A completed phase with both actual dates empty reports each date editor separately");
        completion.ActualStartDate = new(2026, 10, 1);
        check(WBSRowEditing.ValidateFields(completion, []).Single() == completionIssue,
            "A completed phase still needs an actual end date when its actual start is present");
        foreach (var status in new[] { WBSDefaults.TASK_STATUS_NOT_STARTED, WBSDefaults.TASK_STATUS_IN_PROGRESS,
            WBSDefaults.TASK_STATUS_ON_HOLD, WBSDefaults.TASK_STATUS_CANCELLED })
        {
            completion.ActualStartDate = null;
            completion.TaskStatus = status;
            check(WBSRowEditing.Validate(completion, []).Count == 0,
                $"Status {status} allows both actual dates to be empty");
        }
        completion.TaskStatus = WBSDefaults.TASK_STATUS_COMPLETED;
        completion.ActualStartDate = new(2026, 10, 1);
        completion.ActualEndDate = new(2026, 10, 1);
        check(WBSRowEditing.Validate(completion, []).Count == 0,
            "Completion on the actual start date is valid");
        completion.PlanManHour = null;
        completion.ActualManHour = null;
        check(WBSRowEditing.ValidateFields(completion, []).Select(issue => issue.Property)
                .SequenceEqual([nameof(WBSTaskDetailDTO.PlanManHour), nameof(WBSTaskDetailDTO.ActualManHour)]),
            "Completion requires both planned and actual hours and targets each missing editor");
        completion.PlanManHour = 0;
        check(WBSRowEditing.ValidateFields(completion, []).Single().Property == nameof(WBSTaskDetailDTO.ActualManHour),
            "Filling planned hours alone still requires actual hours");
        completion.ActualManHour = 0;
        check(WBSRowEditing.Validate(completion, []).Count == 0,
            "Zero planned and actual hours count as filled completion values");
        completion.PlanManHour = null;
        check(WBSRowEditing.ValidateFields(completion, []).Single().Property == nameof(WBSTaskDetailDTO.PlanManHour),
            "Filling actual hours alone still requires planned hours");
        completion.PlanManHour = 3.5m;
        completion.ActualEndDate = new(2026, 9, 30);
        check(WBSRowEditing.ValidateFields(completion, []).Single().Property == nameof(WBSTaskDetailDTO.ActualEndDate),
            "Completing a phase preserves the existing actual date ordering rule");
        completion.ActualEndDate = new(2026, 10, 2);
        completion.ActualStartDate = null;
        var startIssue = WBSRowEditing.ValidateFields(completion, []).Single();
        check(startIssue.Property == nameof(WBSTaskDetailDTO.ActualStartDate) &&
              startIssue.Message == "Actual start date is required when the phase status is Completed.",
            "A completed phase with an end date reports exactly one actual start warning");

        f = new();
        draft = f.Row.Clone();
        draft.Phases[0].TaskStatus = WBSDefaults.TASK_STATUS_COMPLETED;
        draft.Phases[0].ActualStartDate = new(2026, 10, 1);
        draft.Phases[0].ActualEndDate = new(2026, 10, 2);
        WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [1, 2]);
        check(f.Details[0].TaskStatus == WBSDefaults.TASK_STATUS_COMPLETED && f.Details[0].ActualEndDate == new DateTime(2026, 10, 2),
            "A completed phase with valid actual dates persists its status and dates together");
        f.Row.Phases[0].TaskStatus = WBSDefaults.TASK_STATUS_COMPLETED;
        f.Row.Phases[0].ActualStartDate = new(2026, 10, 1);
        f.Row.Phases[0].ActualEndDate = new(2026, 10, 2);
        draft = f.Row.Clone();
        draft.Phases[0].ActualEndDate = null;
        ExpectFailure(() => WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [1, 2]),
            "Clearing the actual end date while a phase remains Completed", check);
        check(f.Details[0].ActualEndDate == new DateTime(2026, 10, 2),
            "Rejecting a cleared completion date preserves the stored actual end date");
        draft = f.Row.Clone();
        draft.Phases[0].ActualStartDate = null;
        ExpectFailure(() => WBSRowUpdater.Apply(WBSRowEditing.CreateRequest(1, f.Row, draft), f.Details, f.Fields, f.Values, [1, 2], [1, 2]),
            "Clearing the actual start date while a phase remains Completed", check);
        check(f.Details[0].ActualStartDate == new DateTime(2026, 10, 1),
            "Rejecting a cleared completion start date preserves the stored actual start date");
    }

    private static void ExpectFailure(Action action, string name, Action<bool, string> check)
    {
        try { action(); check(false, name + " should be rejected"); }
        catch (InvalidOperationException) { check(true, name + " are rejected"); }
    }

    private sealed class Fixture
    {
        public List<ProjectPhaseCustomField> Fields { get; } =
        [new() { Id = 11, ProjectPhaseId = 101, FieldName = "Count", DataType = "Integer", ShowInGrid = true, IsRequired = true },
         new() { Id = 22, ProjectPhaseId = 202, FieldName = "Count", DataType = "Decimal", ShowInGrid = true },
         new() { Id = 77, ProjectPhaseId = 101, FieldName = "Hidden", DataType = "String", ShowInGrid = false }];
        public List<TaskDetail> Details { get; } = [Detail(501, 101), Detail(502, 202)];
        public List<TaskCustomValue> Values { get; } =
        [new() { TaskId = 9, CustomFieldId = 11, Value = "5" }, new() { TaskId = 9, CustomFieldId = 22, Value = "3.5" }, new() { TaskId = 9, CustomFieldId = 77, Value = "Hidden" }];
        public WBSGridRowDTO Row { get; }
        public Fixture()
        {
            Row = new() { TaskId = 9, Phases = Details.Select(d => new WBSTaskDetailDTO
            {
                TaskDetialId = d.Id, ProjectPhaseId = d.ProjectPhaseId, TaskId = d.TaskId,
                AssigneeId = d.StaffId, InternalReviewerId = d.InternalReviewerId,
                PlanStartDate = d.PlanStartDate, PlanEndDate = d.PlanEndDate, PlanManHour = d.ManHours, ActualManHour = d.ActualManHours,
                TaskStatus = d.TaskStatus, Remark = d.Remark,
                CustomColumns = Fields.Where(f => f.ProjectPhaseId == d.ProjectPhaseId).Select(f => new WBSPhaseCustomColumnDto
                {
                    Id = f.Id, ProjectPhaseId = f.ProjectPhaseId, FieldName = f.FieldName, DataType = f.DataType,
                    ShowInGrid = f.ShowInGrid, IsRequired = f.IsRequired, Value = Values.Single(v => v.CustomFieldId == f.Id).Value
                }).ToList()
            }).ToList() };
            Row.Phases.Add(new() { TaskId = 9, ProjectPhaseId = 303 });
        }
        private static TaskDetail Detail(int id, int phaseId) => new()
        {
            Id = id, TaskId = 9, ProjectPhaseId = phaseId, ProjectPhase = new() { Id = phaseId, ProjectId = 1 },
            StaffId = 1, InternalReviewerId = 2, PlanStartDate = new(2026, 10, 1), PlanEndDate = new(2026, 10, 5),
            ManHours = 3.5m, ActualManHours = 4.5m, TaskStatus = 1, Remark = "Original"
        };
    }
}
