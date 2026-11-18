using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class Staff
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public string StaffId { get; set; } = string.Empty;

        public string Password { get; set; } = string.Empty;
        public bool MustChangePassword { get; set; }

        // Optional until an administrator assigns this staff member's company mailbox.
        public string? CompanyEmail { get; set; }

        public int RecoveryEmailVersion { get; set; }

        public Guid? RecoveryEmailChangeId { get; set; }

        public int AuthenticationVersion { get; set; }

        public string? NRC { get; set; }

        public DateTime? BtithDay { get; set; }

        public DateTime JoinDate { get; set; }

        public string? PhotoUrl { get; set; }

        public ICollection<MemberAssignedProject> MemberAssignedProjects { get; set; } = new List<MemberAssignedProject>();

        public ICollection<TeamMember> TeamMemberships { get; set; } = new List<TeamMember>();

        public ICollection<TaskDetail> TaskDetails { get; set; } = new List<TaskDetail>();

    }
}
