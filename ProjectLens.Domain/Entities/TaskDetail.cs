using Microsoft.EntityFrameworkCore;

namespace ProjectLens.Domain.Entities
{
    public class TaskDetail
    {
        public int Id { get; set; }

        public int ProjectPhaseId { get; set; }

        public int TaskId { get; set; }

        public DateTime? PlanStartDate { get; set; }

        public DateTime? PlanEndDate { get; set; }

        public DateTime? ActualStartDate { get; set; }

        public DateTime? ActualEndDate { get; set; }

        public int? StaffId { get; set; }

        public string? Remark { get; set; }

        public int? InternalReviewerId { get; set; }

        [Precision(18, 2)]
        public decimal? ManHours { get; set; }

        [Precision(18, 2)]
        public decimal? ActualManHours { get; set; }

        public byte TaskStatus { get; set; } = 0;

        public ProjectPhase ProjectPhase { get; set; } = null!;

        public Tasks Task { get; set; } = null!;

        public Staff? Staff { get; set; }
    }
}
