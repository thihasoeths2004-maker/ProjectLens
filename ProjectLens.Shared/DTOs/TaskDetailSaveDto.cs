namespace ProjectLens.Shared.DTOs
{
    public class TaskDetailSaveDto
    {
        public int ProjectPhaseId { get; set; }

        public int TaskId { get; set; }

        public DateTime? PlanStartDate { get; set; }

        public DateTime? PlanEndDate { get; set; }

        public DateTime? ActualStartDate { get; set; }

        public DateTime? ActualEndDate { get; set; }

        public int? StaffId { get; set; }

        public string? Remark { get; set; }

        public int? InternalReviewerId { get; set; }

        public decimal? ManHours { get; set; }
        public decimal? ActualManHours { get; set; }
    }
}
