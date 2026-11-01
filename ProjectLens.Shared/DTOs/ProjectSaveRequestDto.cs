using System;
using System.Collections.Generic;
using System.Text;
using ProjectLens.Domain.Enums;

namespace ProjectLens.Shared.DTOs
{
    // Used when Creating or Updating a project via the Dialog form
    public class ProjectSaveRequestDto
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public int TeamId { get; set; }

        public DateOnly PlanStartDate { get; set; }

        public DateOnly PlanEndDate { get; set; }

        public bool IsActive { get; set; }

        public DateTime? ActualStartDate { get; set; }

        public DateTime? ActualEndDate { get; set; }

        public ProjectStatus Status { get; set; } = ProjectStatus.Active;

        public string? Remark { get; set; }

        public List<int> SelectedMemberIds { get; set; } = new();

        public List<int> SelectedPhaseIds { get; set; } = new();
    }

    public class TeamMemberLookupDto
    {
        public int Id { get; set; }
        public string FullName { get; set; } = string.Empty;

        public string RoleName { get; set; } = string.Empty;

        public string DepartmentName { get; set; } = string.Empty;
    }
}
