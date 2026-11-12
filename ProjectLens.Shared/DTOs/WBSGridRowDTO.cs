using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class WBSGridRowDTO
    {
        public int TaskId { get; set; }
        public string? TaskName { get; set; }

        public List<WBSTaskDetailDTO> Phases { get; set; } = new();
        public WBSRowAccessDTO Access { get; set; } = WBSRowAccessDTO.None;
        public bool HasUnassignedCustomValues { get; set; }

        public WBSGridRowDTO Clone() => new() { TaskId = TaskId, TaskName = TaskName, Phases = Phases.Select(p => p.Clone()).ToList(), Access = Access, HasUnassignedCustomValues = HasUnassignedCustomValues };
    }
}
