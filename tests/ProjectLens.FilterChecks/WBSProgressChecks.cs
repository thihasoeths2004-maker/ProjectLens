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
            ActualStartDate = monday.AddDays(2), ActualEndDate = monday.AddDays(3),
            PlanManHour = 8, ActualManHour = 8
        };
        var delayed = Detail(101);
        check(!WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Starting later with equal hours is not overdue");
        delayed.ActualManHour = 10;
        check(WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Exceeding planned hours with equal working duration is overdue");
        delayed.ActualEndDate = monday.AddDays(4);
        check(WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Exceeding both planned working days and planned hours is overdue");
        delayed.ActualManHour = 8;
        check(!WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Extra working days with equal man-hours are not overdue");
        delayed.ActualManHour = 7;
        check(!WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Extra working days with fewer actual man-hours are not overdue");
        foreach (var hours in new (decimal? Plan, decimal? Actual)[] { (null, 10), (8, null), (-1, 10), (8, -1) })
        {
            delayed.PlanManHour = hours.Plan;
            delayed.ActualManHour = hours.Actual;
            check(!WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
                $"Missing or negative hour values cannot establish overdue ({hours.Plan}, {hours.Actual})");
        }
        delayed.PlanManHour = 0;
        delayed.ActualManHour = 0.25m;
        check(WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "A zero-hour plan can be exceeded by a positive actual-hours value");
        delayed.PlanManHour = 8;
        delayed.ActualManHour = 10;
        delayed.PlanStartDate = monday.AddDays(4);
        delayed.PlanEndDate = monday.AddDays(7);
        delayed.ActualStartDate = monday.AddDays(4);
        delayed.ActualEndDate = monday.AddDays(7);
        check(WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Extra man-hours with equal Friday-to-Monday working durations are overdue");
        delayed.ActualEndDate = monday.AddDays(4);
        check(WBSProgressCalculator.IsOverdue(delayed, monday.AddDays(7)),
            "Extra man-hours with fewer actual working days are overdue");
        var ongoing = Detail(101, 1);
        ongoing.ActualManHour = 10;
        ongoing.ActualStartDate = monday;
        ongoing.ActualEndDate = null;
        check(WBSProgressCalculator.IsOverdue(ongoing, monday.AddDays(2)) &&
              WBSProgressCalculator.IsOverdue(ongoing, monday.AddDays(1)),
            "An ongoing phase's hour overrun does not depend on the calculation date");
        ongoing.ActualStartDate = monday.AddDays(4);
        check(WBSProgressCalculator.IsOverdue(ongoing, monday.AddDays(6)),
            "Weekend timing does not suppress an hour overrun");
        ongoing.ActualStartDate = null;
        check(WBSProgressCalculator.IsOverdue(ongoing, monday.AddDays(10)),
            "A phase without an actual start can still exceed planned hours");
        ongoing.ActualStartDate = monday.AddDays(10);
        check(WBSProgressCalculator.IsOverdue(ongoing, monday), "A future actual start does not suppress an hour overrun");
        ongoing.ActualStartDate = monday;
        ongoing.ActualEndDate = monday.AddDays(-1);
        check(WBSProgressCalculator.IsOverdue(ongoing, monday), "A reversed actual interval does not suppress an hour overrun");
        ongoing.ActualEndDate = monday.AddDays(10);
        ongoing.PlanEndDate = monday.AddDays(-1);
        check(WBSProgressCalculator.IsOverdue(ongoing, monday), "A reversed planned interval does not suppress an hour overrun");
        ongoing.PlanEndDate = null;
        ongoing.PlanStartDate = null;
        ongoing.ActualStartDate = null;
        ongoing.ActualEndDate = null;
        check(WBSProgressCalculator.IsOverdue(ongoing, monday), "Missing dates do not suppress an hour overrun");
        foreach (var status in new byte[] { 0, 1, 2, 3, 4 })
        {
            ongoing.TaskStatus = status;
            check(WBSProgressCalculator.IsOverdue(ongoing, monday), $"Hour overruns remain overdue for status {status}");
        }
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
        rows[0].Phases.ForEach(phase => { phase.ActualEndDate = monday.AddDays(4); phase.ActualManHour = 10; });
        rows[2].Phases.Add(new() { ProjectPhaseId = 202, TaskStatus = 0 });
        var summary = WBSProgressCalculator.Calculate(new() { Rows = rows, Phases = metadata }, monday.AddDays(2));
        var overall = summary.Overall;
        check(overall.Total == 5 && overall.Completed == 1 && overall.InProgress == 1 && overall.NotStarted == 1 &&
              overall.OnHold == 1 && overall.Cancelled == 1 && overall.Unknown == 0,
            "Overall tasks combine assigned phases and retain On hold and Cancelled as separate counts");
        check(overall.Overdue == 1 && overall.Completed == 1,
            "Overdue counts each task once and can overlap Completed without changing saved status");
        var splitOverruns = Row(11, 1, 1);
        splitOverruns.Phases[0].ActualEndDate = monday.AddDays(4);
        splitOverruns.Phases[0].ActualManHour = 8;
        splitOverruns.Phases[1].ActualManHour = 10;
        var splitSummary = WBSProgressCalculator.Calculate(new() { Rows = [splitOverruns], Phases = metadata }, monday);
        check(splitSummary.Overall.Overdue == 1 && splitSummary.Phases[0].Counts.Overdue == 0 &&
              splitSummary.Phases[1].Counts.Overdue == 1,
            "Only the phase with an hour overrun is overdue, and its task is counted once");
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
