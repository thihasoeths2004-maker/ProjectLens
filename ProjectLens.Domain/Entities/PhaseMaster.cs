using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class PhaseMaster
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public ICollection<ProjectPhase> Projects { get; set; } = new List<ProjectPhase>();

    }
}
