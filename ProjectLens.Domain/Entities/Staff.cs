using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class Staff
    {
        public int Id { get; set; }

        public string StaffId { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public ICollection<MemberAssignedProject> MemberAssignedProjects { get; set; } = new List<MemberAssignedProject>();

        public ICollection<TeamMember> TeamMemberships { get; set; } = new List<TeamMember>();

        public ICollection<TaskDetail> TaskDetails { get; set; } = new List<TaskDetail>();

    }
}
