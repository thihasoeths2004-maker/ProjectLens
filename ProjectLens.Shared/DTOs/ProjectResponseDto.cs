using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class ProjectResponseDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int TeamId { get; set; }
        public string TeamName { get; set; } = "Default Team"; // Useful for displaying flat data
        public DateOnly PlanStartDate { get; set; }
        public DateOnly PlanEndDate { get; set; }
        public DateTime? ActualStartDate { get; set; }
        public DateTime? ActualEndDate { get; set; }
        public bool IsActive { get; set; }

        public int MemberCount { get; set; }

        public int PhaseCount { get; set; }
    }
}
