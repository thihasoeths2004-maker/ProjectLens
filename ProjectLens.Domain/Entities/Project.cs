using System;
using System.Collections.Generic;
using System.Text;
using ProjectLens.Domain.Enums;

namespace ProjectLens.Domain.Entities
{
    public class Project
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public int TeamId { get; set; }

        public DateOnly? PlanStartDate { get; set; }

        public DateOnly? PlanEndDate { get; set; }

        public DateTime? ActualStartDate { get; set; }

        public DateTime? ActualEndDate { get; set; }

        public bool IsActive { get; set; }

        public ProjectStatus Status { get; set; } = ProjectStatus.Active;

        public string? Remark { get; set; }

        public DateTime? ArchivedAtUtc { get; set; }

        public Team Team { get; set; } = null!;

        public SystemSetting? SystemSetting { get; set; }

        public ICollection<ProjectPhase> Phases { get; set; } = new List<ProjectPhase>();

        public ICollection<MemberAssignedProject> Members { get; set; } = new List<MemberAssignedProject>();
    }
}
