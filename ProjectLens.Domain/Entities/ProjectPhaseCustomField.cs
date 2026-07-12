using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class ProjectPhaseCustomField
    {
        public int Id { get; set; }

        public int ProjectPhaseId { get; set; }

        public string FieldName { get; set; } = string.Empty;

        public string DataType { get; set; } = string.Empty;

        public ProjectPhase ProjectPhase { get; set; } = null!;

        public ICollection<TaskCustomValue> Values { get; set; } = new List<TaskCustomValue>();
    }
}
