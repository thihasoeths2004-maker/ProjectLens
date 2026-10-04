using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class ProjectPhaseDto
    {
        public int Id { get; set; }

        public int PhaseMasterId { get; set; }

        public int ProjectId { get; set; }

        public string Name { get; set; } = "";

        public int CustomFieldCount { get; set; }
    }
}
