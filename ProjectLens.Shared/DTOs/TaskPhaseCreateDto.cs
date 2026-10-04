namespace ProjectLens.Shared.DTOs
{
    public class TaskPhaseCreateDto
    {
        public int ProjectPhaseId { get; set; }

        public string PhaseName { get; set; } = string.Empty;


        // PLAN
        public DateTime? PlanStartDate { get; set; }

        public DateTime? PlanEndDate { get; set; }


        // ACTUAL
        public DateTime? ActualStartDate { get; set; }

        public DateTime? ActualEndDate { get; set; }

        public decimal? ActualManHours { get; set; }


        // ASSIGNMENT
        public int? StaffId { get; set; }

        public int? InternalReviewerId { get; set; }


        // ESTIMATION
        public decimal? ManHours { get; set; }


        public string? Remark { get; set; }
    }
}