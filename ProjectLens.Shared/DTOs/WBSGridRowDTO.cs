using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class WBSGridRowDTO
    {
        public int TaskId { get; set; }

        public List<WBSTaskDetailDTO> Phases { get; set; } = new();
        public WBSRowAccessDTO Access { get; set; } = WBSRowAccessDTO.None;
        public bool HasUnassignedCustomValues { get; set; }

        public WBSGridRowDTO Clone() => new() { TaskId = TaskId, Phases = Phases.Select(p => p.Clone()).ToList(), Access = Access, HasUnassignedCustomValues = HasUnassignedCustomValues };
    }
}
