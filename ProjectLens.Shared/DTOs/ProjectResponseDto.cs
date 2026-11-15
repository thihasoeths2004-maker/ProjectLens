using System;
using System.Collections.Generic;
using System.Text;
using ProjectLens.Domain.Enums;

namespace ProjectLens.Shared.DTOs
{
    public class ProjectResponseDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int TeamId { get; set; }
        public string TeamName { get; set; } = "Default Team"; // Useful for displaying flat data
        public DateOnly? PlanStartDate { get; set; }
        public DateOnly? PlanEndDate { get; set; }
        public DateTime? ActualStartDate { get; set; }
        public DateTime? ActualEndDate { get; set; }
        public bool IsActive { get; set; }
        public ProjectStatus Status { get; set; } = ProjectStatus.Active;
        public string? Remark { get; set; }
        public DateTime? ArchivedAtUtc { get; set; }
        public bool IsArchived => ArchivedAtUtc.HasValue;

        public int MemberCount { get; set; }

        public int PhaseCount { get; set; }
    }
}
