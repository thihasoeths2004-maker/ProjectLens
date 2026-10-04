using System;

namespace ProjectLens.Shared.DTOs
{
    public class CodePhaseDTO
    {
        public string? Assignee { get; set; }

        public string? Pgm { get; set; }

        public int? Loc { get; set; }

        public decimal? PlannedManDays { get; set; }

        public DateTime? PlannedStart { get; set; }

        public DateTime? PlannedEnd { get; set; }

        public DateTime? ActualStart { get; set; }

        public DateTime? ActualEnd { get; set; }

        public decimal? ManualCorrectionHours { get; set; }

        public decimal? InvestigationHours { get; set; }

        public decimal? QaReportHours { get; set; }

        public decimal? Internal_Support_ReviewerHours { get; set; }

        public decimal? ExternalReviewHours { get; set; }

        public decimal? TotalManHours { get; set; }

        public decimal? Days { get; set; }

        public string? QANumbers { get; set; }

        public string? Remark { get; set; }
    }
}
