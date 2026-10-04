using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class WBSPhaseDTO
    {
        public int PhaseId { get; set; }

        // Null for the phase-master catalogue; populated for a project's phases.
        public int? ProjectPhaseId { get; set; }

        // Field definitions are available even when this phase has no task details.
        public List<WBSPhaseCustomColumnDto> CustomColumns { get; set; } = new();

        public string Name { get; set; } = string.Empty;

        public bool Status { get; set; } = true;// Indicates whether the phase is shown or not
    }
}
