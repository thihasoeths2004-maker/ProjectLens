using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class TeamMember
    {
        public int Id { get; set; }

        public int TeamId { get; set; }

        public int StaffId { get; set; }

        public int RoleId { get; set; }

        public int DepartmentId { get; set; }

        public DateTime StartDate { get; set; }

        public DateTime AssignedDate { get; set; }

        public DateTime? EndDate { get; set; }

        public bool IsCurrent { get; set; }

        public Team Team { get; set; } = null!;

        public Staff Staff { get; set; } = null!;

        public Role Role { get; set; } = null!;

        public Department Department { get; set; } = null!;

    }
}
