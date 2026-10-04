using ProjectLens.Domain.Enums;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.Constants
{
    public class GridColumn
    {
        public const string CustomFieldPropertyPrefix = "CustomField_";

        public GridColumnMode Col_Mode { get; set; } = GridColumnMode.Default;
        public GridColumnType Col_Type { get; set; } = GridColumnType.Text;
        public string Property { get; set; } = "";
        public int? CustomFieldId { get; set; }
        public string Title { get; set; } = "";
        public Type DataType { get; set; } = typeof(string);
        public bool Visible { get; set; } = true;
        public string Width { get; set; } = "200px";
        public bool Sortable { get; set; } = true;
        public bool Filterable { get; set; } = true;
        public bool Resizable { get; set; } = true;
        public bool Frozen { get; set; } = false;

        public Func<WBSTaskDetailDTO, object?> Selector { get; set; } = _ => null;

        public bool IsDate =>
            DataType == typeof(DateTime) ||
            DataType == typeof(DateTime?);

        public bool IsNumeric =>
            DataType == typeof(int) ||
            DataType == typeof(int?) ||
            DataType == typeof(decimal) ||
            DataType == typeof(decimal?) ||
            DataType == typeof(double) ||
            DataType == typeof(double?);

        public bool IsString =>
            DataType == typeof(string);

        // Create a shallow clone of this GridColumn. Delegates (Selector)
        // are copied by reference which is acceptable because they reference static logic.
        public GridColumn Clone()
        {
            return new GridColumn
            {
                Col_Mode = this.Col_Mode,
                Col_Type = this.Col_Type,
                Property = this.Property,
                CustomFieldId = this.CustomFieldId,
                Title = this.Title,
                DataType = this.DataType,
                Visible = this.Visible,
                Width = this.Width,
                Sortable = this.Sortable,
                Filterable = this.Filterable,
                Resizable = this.Resizable,
                Frozen = this.Frozen,
                Selector = this.Selector
            };
        }

        
    }
}
