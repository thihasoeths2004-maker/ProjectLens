using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class TaskCustomValue
    {
        public int Id { get; set; }

        public int TaskId { get; set; }

        public int CustomFieldId { get; set; }

        public string Value { get; set; } = string.Empty;

        public Tasks Task { get; set; } = null!;

        public ProjectPhaseCustomField CustomField { get; set; } = null!;
    }
}
