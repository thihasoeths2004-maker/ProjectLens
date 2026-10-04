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

        public bool IsRequired { get; set; }

        public bool ShowInGrid { get; set; } = true;

        public int DisplayOrder { get; set; }

        public string? Placeholder { get; set; }

        public string? Unit { get; set; }

        public ProjectPhase ProjectPhase { get; set; } = null!;

        public ICollection<TaskCustomValue> Values { get; set; } = new List<TaskCustomValue>();
    }
}
