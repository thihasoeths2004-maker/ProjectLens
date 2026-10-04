using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class WBSGridRowDTO
    {
        public int TaskId { get; set; }

        public List<WBSTaskDetailDTO> Phases { get; set; } = new();

        public WBSGridRowDTO Clone() => new() { TaskId = TaskId, Phases = Phases.Select(p => p.Clone()).ToList() };
    }
}
