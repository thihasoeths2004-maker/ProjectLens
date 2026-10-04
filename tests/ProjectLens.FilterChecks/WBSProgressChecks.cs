using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

internal static class WBSProgressChecks
{
    public static void Run(Action<bool, string> check)
    {
        var monday = new DateTime(2026, 10, 5);
        check(WBSProgressCalculator.CountWorkingDays(monday, monday.AddDays(2)) == 3,
            "Progress counts Monday through Wednesday as three working days");
        check(WBSProgressCalculator.CountWorkingDays(monday, monday) == 1 &&
              WBSProgressCalculator.CountWorkingDays(monday.AddDays(5), monday.AddDays(6)) == 0,
            "Same-day weekday work counts once and a weekend-only interval counts zero");
        check(WBSProgressCalculator.CountWorkingDays(monday.AddDays(4), monday.AddDays(7)) == 2 &&
              WBSProgressCalculator.CountWorkingDays(monday, monday.AddDays(13)) == 10,
            "Progress excludes Saturdays and Sundays across partial and complete weeks");
        check(WBSProgressCalculator.CountWorkingDays(monday.AddHours(23), monday.AddDays(2).AddHours(1)) == 3,
            "Stored times do not introduce fractional days into the date-only summary");
        check(WBSProgressCalculator.CountWorkingDays(monday.AddDays(1), monday) == 0 &&
              WBSProgressCalculator.CountWorkingDays(DateTime.MaxValue.Date, DateTime.MaxValue.Date) == 1,
            "Working-day counting handles reversed intervals and the maximum date without overflow");

        // Compare the fast whole-week calculation against an independent daily count.
        var referenceMatches = true;
        for (var startOffset = 0; startOffset < 35; startOffset++)
            for (var length = 0; length < 65; length++)
            {
                var start = new DateTime(2028, 2, 1).AddDays(startOffset);
                var end = start.AddDays(length);
                var expected = Enumerable.Range(0, length + 1).Count(offset =>
                    start.AddDays(offset).DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
                referenceMatches &= WBSProgressCalculator.CountWorkingDays(start, end) == expected;
            }
        check(referenceMatches, "Working-day counting agrees with 2,275 daily reference ranges across leap day");

        WBSTaskDetailDTO Detail(int phaseId, byte status = 0) => new()
        {
            TaskDetialId = phaseId + 100, ProjectPhaseId = phaseId, TaskStatus = status,
            PlanStartDate = monday, PlanEndDate = monday.AddDays(1),
            ActualStartDate = monday.AddDays(2), ActualEndDate = monday.AddDays(3)
        };
        var delayed = Detail(101);
        check(!WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Starting later with the same working duration is not overdue");
        delayed.ActualEndDate = monday.AddDays(4);
        check(WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Actual three working days exceeding planned two working days is overdue");
        delayed.PlanStartDate = monday.AddDays(4);
        delayed.PlanEndDate = monday.AddDays(7);
        delayed.ActualStartDate = monday.AddDays(4);
        delayed.ActualEndDate = monday.AddDays(7);
        check(!WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "A Friday-to-Monday interval has two working days and equal durations are not overdue");
        var ongoing = Detail(101, 1);
        ongoing.ActualStartDate = monday;
        ongoing.ActualEndDate = null;
        check(WBSProgressCalculator.IsOverdue(ongoing, monday.AddDays(2)) &&
              !WBSProgressCalculator.IsOverdue(ongoing, monday.AddDays(1)),
            "Unfinished actual duration runs through the supplied current day inclusively");
        ongoing.ActualStartDate = monday.AddDays(4);
        check(!WBSProgressCalculator.IsOverdue(ongoing, monday.AddDays(6)),
            "An unfinished weekend does not add working days");
        ongoing.ActualStartDate = null;
        check(!WBSProgressCalculator.IsOverdue(ongoing, monday.AddDays(10)),
            "A phase without an actual start cannot establish a duration overrun");
        ongoing.ActualStartDate = monday.AddDays(10);
        check(!WBSProgressCalculator.IsOverdue(ongoing, monday), "A future actual start is not overdue");
        ongoing.ActualStartDate = monday;
        ongoing.ActualEndDate = monday.AddDays(-1);
        check(!WBSProgressCalculator.IsOverdue(ongoing, monday), "A reversed actual interval is not overdue");
        ongoing.ActualEndDate = monday.AddDays(10);
        ongoing.PlanEndDate = monday.AddDays(-1);
        check(!WBSProgressCalculator.IsOverdue(ongoing, monday), "A reversed planned interval is not overdue");
        ongoing.PlanEndDate = null;
        check(!WBSProgressCalculator.IsOverdue(ongoing, monday), "Missing planned dates do not fabricate overdue results");
        ongoing.PlanEndDate = monday.AddDays(1);
        ongoing.TaskDetialId = null;
        check(!WBSProgressCalculator.IsOverdue(ongoing, monday), "An empty phase is never overdue");

        var metadata = new List<WBSPhaseDTO>
        {
            new() { PhaseId = 1, ProjectPhaseId = 101, Name = "Development", Status = false },
            new() { PhaseId = 2, ProjectPhaseId = 202, Name = "Testing" },
            new() { PhaseId = 3, ProjectPhaseId = 303, Name = "Unassigned phase" }
        };
        WBSGridRowDTO Row(int id, params byte[] statuses) => new()
        {
            TaskId = id, Phases = statuses.Select((status, index) => Detail(metadata[index].ProjectPhaseId!.Value, status)).ToList()
        };
        var rows = new List<WBSGridRowDTO>
        {
            Row(1, 2, 2), Row(2, 1, 2), Row(3, 0), Row(4, 3, 2), Row(5, 4, 4)
        };
        // Multiple overrunning phases still count their parent task only once.
        rows[0].Phases.ForEach(phase => phase.ActualEndDate = monday.AddDays(4));
        rows[2].Phases.Add(new() { ProjectPhaseId = 202, TaskStatus = 0 });
        var summary = WBSProgressCalculator.Calculate(new() { Rows = rows, Phases = metadata }, monday.AddDays(2));
        var overall = summary.Overall;
        check(overall.Total == 5 && overall.Completed == 1 && overall.InProgress == 1 && overall.NotStarted == 1 &&
              overall.OnHold == 1 && overall.Cancelled == 1 && overall.Unknown == 0,
            "Overall tasks combine assigned phases and retain On hold and Cancelled as separate counts");
        check(overall.Overdue == 1 && overall.Completed == 1,
            "Overdue counts each task once and can overlap Completed without changing saved status");
        check(summary.Phases.Count == 3 && summary.Phases[0].Counts.Total == 5 && summary.Phases[0].Counts.OnHold == 1 &&
              summary.Phases[1].Counts.Total == 4 && summary.Phases[1].Unassigned == 1 &&
              summary.Phases[2].Counts.Total == 0 && summary.Phases[2].Unassigned == 5,
            "Phase summaries include hidden and unused project phases while empty cells remain unassigned");
        check(overall.CompletionPercent == 20 && summary.AsOfDate == monday.AddDays(2),
            "Completion percentage uses all tasks and the summary records its calculation date");
        check(rows[0].Phases.All(phase => phase.TaskStatus == 2) && metadata[0].Status == false,
            "Summary calculations do not mutate task statuses or grid phase visibility");

        var partlyComplete = WBSProgressCalculator.Calculate(new() { Rows = [Row(6, 2, 0)], Phases = metadata }, monday);
        var activeAndHeld = WBSProgressCalculator.Calculate(new() { Rows = [Row(7, 1, 3)], Phases = metadata }, monday);
        check(partlyComplete.Overall.InProgress == 1 && activeAndHeld.Overall.InProgress == 1,
            "Partly completed work is In progress and an active phase takes priority over On hold");
        var completedAndCancelled = WBSProgressCalculator.Calculate(new() { Rows = [Row(8, 2, 4)], Phases = metadata }, monday);
        check(completedAndCancelled.Overall.Completed == 0 && completedAndCancelled.Overall.Cancelled == 0 &&
              completedAndCancelled.Overall.InProgress == 1,
            "A task is Completed or Cancelled only when every assigned phase has that status");
        var unknown = WBSProgressCalculator.Calculate(new() { Rows = [Row(9, 99)], Phases = metadata }, monday);
        check(unknown.Overall.Unknown == 1 && unknown.Phases[0].Counts.Unknown == 1 && unknown.Overall.NotStarted == 0,
            "Unexpected saved statuses stay visible instead of being misclassified as Not started");
        var empty = WBSProgressCalculator.Calculate(new() { Phases = metadata }, monday);
        check(empty.Overall.Total == 0 && empty.Overall.CompletionPercent == 0 && empty.Phases.All(p => p.Unassigned == 0),
            "An empty project has valid zero totals and completion percentages");
        var placeholders = WBSProgressCalculator.Calculate(new()
        {
            Phases = metadata,
            Rows = [new() { TaskId = 10, Phases = [new() { ProjectPhaseId = 101 }, Detail(999)] }]
        }, monday);
        check(placeholders.Overall.Total == 0 && placeholders.Phases.All(phase => phase.Counts.Total == 0),
            "Placeholder-only rows and details outside the selected project do not create summary tasks");
    }
}
