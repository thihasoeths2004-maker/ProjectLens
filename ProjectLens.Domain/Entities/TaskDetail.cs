using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class TaskDetail
    {
        public int Id { get; set; }

        public int ProjectPhaseId { get; set; }

        public int TaskId { get; set; }

        public DateTime PlanStartDate { get; set; }

        public DateTime PlanEndDate { get; set; }

        public DateTime? ActualStartDate { get; set; }

        public DateTime? ActualEndDate { get; set; }

        public int StaffId { get; set; }

        public string? Remark { get; set; }

        public string? InternalReviewer { get; set; }

        [Precision(18, 2)]
        public decimal? ManHours { get; set; }

        public ProjectPhase ProjectPhase { get; set; } = null!;

        public Tasks Task { get; set; } = null!;

        public Staff Staff{ get; set; } = null!;
    }
}
