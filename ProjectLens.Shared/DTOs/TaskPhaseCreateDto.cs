namespace ProjectLens.Shared.DTOs
{
    public class TaskPhaseCreateDto
    {
        public int ProjectPhaseId { get; set; }

        public string PhaseName { get; set; } = string.Empty;

        // Task-specific participation; unchecked phases do not create task details.
        public bool IsIncluded { get; set; } = true;

        public byte TaskStatus { get; set; }

        // Creation-form controls; calculation modes are not database fields.
        public bool AutoCalculatePlan { get; set; } = true;
        public bool AutoCalculateActual { get; set; } = true;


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
