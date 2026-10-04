using System;

namespace ProjectLens.Shared.DTOs
{
    public class UTCreationPhaseDTO
    {
        public string? Assignee { get; set; }

        // Planned values
        public decimal? PlannedManDays { get; set; }
        public int? PlanTestCaseCount { get; set; }
        public DateTime? PlannedStart { get; set; }
        public DateTime? PlannedEnd { get; set; }

        // Actual values
        public DateTime? ActualStart { get; set; }
        public DateTime? ActualEnd { get; set; }
        public int? ActualTestCaseCount { get; set; }

        // Man-hour breakdown
        public decimal? ManHour { get; set; }
        public decimal? InternalReviewerManHour { get; set; }
        public decimal? ExternalReviewModificationManHour { get; set; }

        public decimal? TotalManHours { get; set; }

        public decimal? Days { get; set; }

        public string? Remark { get; set; }
    }
}
