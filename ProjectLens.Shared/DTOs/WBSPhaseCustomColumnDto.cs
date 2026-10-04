using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class WBSPhaseCustomColumnDto
    {
        public int Id { get; set; }

        public int ProjectPhaseId { get; set; }

        public string FieldName { get; set; } = "";

        public string DataType { get; set; } = "";

        public string? Value { get; set; } = "";

        public bool IsRequired { get; set; }

        public bool ShowInGrid { get; set; }

        public int DisplayOrder { get; set; }

        public string? Placeholder { get; set; }

        public string? Unit { get; set; }

        public WBSPhaseCustomColumnDto Clone() => (WBSPhaseCustomColumnDto)MemberwiseClone();
    }
}
