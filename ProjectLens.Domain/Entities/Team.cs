using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class Team
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public int DepartmentId { get; set; }

        public Department Department { get; set; } = null!;

        public ICollection<Project> Projects { get; set; } = new List<Project>();

        public ICollection<TeamMember> Members { get; set; } = new List<TeamMember>();
    }
}
