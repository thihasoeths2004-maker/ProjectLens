using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class ProjectPhaseCustomFieldSaveDto
    {
        public int Id { get; set; }

        public int ProjectPhaseId { get; set; }

        [Required]
        public string FieldName { get; set; } = string.Empty;

        [Required]
        public string DataType { get; set; } = "Text";

        public bool IsRequired { get; set; }

        public bool ShowInGrid { get; set; } = true;

        public int DisplayOrder { get; set; }

        public string? Placeholder { get; set; }

        public string? Unit { get; set; }

        public List<string> Options { get; set; } = new();
    }
}
