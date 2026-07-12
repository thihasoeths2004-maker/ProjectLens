using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class ProjectPhase
    {
        public int Id { get; set; }

        public int ProjectId { get; set; }

        public int PhaseMasterId { get; set; }

        public Project Project { get; set; } = null!;

        public PhaseMaster PhaseMaster { get; set; } = null!;

        public ICollection<TaskDetail> Tasks { get; set; } = new List<TaskDetail>();

        public ICollection<ProjectPhaseCustomField> ProjectPhaseCustomFields { get; set; } = new List<ProjectPhaseCustomField>();
    }
}
