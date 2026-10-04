using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class ProjectPhaseCustomFieldDto
    {
        public int Id { get; set; }

        public int ProjectPhaseId { get; set; } 

        public string FieldName { get; set; } = "";

        public string DataType { get; set; } = "";

        public bool IsRequired { get; set; }

        public bool ShowInGrid { get; set; }

        public int DisplayOrder { get; set; }

        public string? Unit { get; set; }

        public string? Placeholder { get; set; }
    }
}
