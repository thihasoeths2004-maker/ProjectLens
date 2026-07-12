using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class Role
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public ICollection<TeamMember> TeamMembers { get; set; } = new List<TeamMember>();
    }
}
