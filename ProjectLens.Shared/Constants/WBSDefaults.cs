using Microsoft.Data.SqlTypes;
using ProjectLens.Domain.Enums;
using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;
using System.Linq;

namespace ProjectLens.Shared.Constants
{
    public static class WBSDefaults
    {
        /*public static readonly int CODE_PHASE_ID = 1;
        public static readonly int UT_CREATION_PHASE_ID = 2;
        public static readonly int UT_EXECUTION_PHASE_ID = 3;*/
        public const byte TASK_STATUS_NOT_STARTED = 0;
        public const byte TASK_STATUS_IN_PROGRESS = 1;
        public const byte TASK_STATUS_COMPLETED = 2;
        public const byte TASK_STATUS_ON_HOLD = 3;
        public const byte TASK_STATUS_CANCELLED = 4;
        public static readonly string COL_WD_PHOTO = "75px";
        public static readonly string DATE_FORMAT = "{0:d}";


        public static List<GridColumn> WBSColumns = new()
        {
            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Text,
                DataType = typeof(string),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Frozen = false,
                Property = "TaskName",
                Title = "Task Name",
                Visible = true,
                Width = "200px",
                Selector = x => x.TaskName
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Status,
                DataType = typeof(string),
                Sortable = true,
                Filterable = true,
                Resizable = false,
                Frozen = false,
                Property = "TaskStatus",
                Title = "Status",
                Visible = true,
                Width = "150px",
                Selector = x => x.TaskStatus
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Image,
                DataType = typeof(string),
                Sortable = false,
                Filterable = false,
                Resizable = false,
                Frozen = false,
                Property = "AssigneePhoto",
                Title = "Photo",
                Visible = true,
                Width = COL_WD_PHOTO,
                Selector = x => x.AssigneePhoto
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Text,
                DataType = typeof(string),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Frozen = false,
                Property = "AssigneeName",
                Title = "Assignee",
                Visible = true,
                Width = "200px",
                Selector = x => x.AssigneeName
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.DateTime,
                DataType = typeof(DateTime?),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Property = "PlanStartDate",
                Title = "Start Plan",
                Visible = true,
                Width = "200px",
                Selector = x => x.PlanStartDate
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.DateTime,
                DataType = typeof(DateTime?),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Property = "PlanEndDate",
                Title = "End Plan",
                Visible = true,
                Width = "200px",
                Selector = x => x.PlanEndDate
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.DateTime,
                DataType = typeof(DateTime?),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Property = "ActualStartDate",
                Title = "Start Actual",
                Visible = true,
                Width = "200px",
                Selector = x => x.ActualStartDate
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.DateTime,
                DataType = typeof(DateTime?),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Property = "ActualEndDate",
                Title = "End Actual",
                Visible = true,
                Width = "200px",
                Selector = x => x.ActualEndDate
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Number,
                DataType = typeof(decimal?),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Property = "PlanManHour",
                Title = "Man-hour Plan",
                Visible = true,
                Width = "200px",
                Selector = x => x.PlanManHour
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Number,
                DataType = typeof(decimal?),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Property = "ActualManHour",
                Title = "Man-hour Actual",
                Visible = true,
                Width = "200px",
                Selector = x => x.ActualManHour
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Image,
                DataType = typeof(string),
                Sortable = false,
                Filterable = false,
                Resizable = false,
                Property = "InternalReviewerPhoto",
                Title = "Photo",
                Visible = true,
                Width = COL_WD_PHOTO,
                Selector = x => x.InternalReviewerPhoto
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Text,
                DataType = typeof(string),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Property = "InternalReviewerName",
                Title = "Internal Reviewer",
                Visible = true,
                Width = "200px",
                Selector = x => x.InternalReviewerName
            },

            new GridColumn
            {
                Col_Mode = GridColumnMode.Default,
                Col_Type = GridColumnType.Text,
                DataType = typeof(string),
                Sortable = true,
                Filterable = true,
                Resizable = true,
                Property = "Remark",
                Title = "Remark",
                Visible = true,
                Width = "250px",
                Selector = x => x.Remark
            }
        };

        public static void AddCustomColumns(List<WBSPhaseCustomColumnDto> customColumns, List<GridColumn> defaultColumns)
        {
            var customGridColumns = customColumns
                        .OrderBy(c => c.DisplayOrder)
                        .Select(customColumn => new GridColumn
                        {
                            Col_Mode = GridColumnMode.Custom,
                            Col_Type = CustomFieldTypes.Normalize(customColumn.DataType) switch
                            {
                                CustomFieldTypes.Number => GridColumnType.Number,
                                CustomFieldTypes.Date => GridColumnType.DateTime,
                                CustomFieldTypes.Boolean => GridColumnType.Boolean,
                                _ => GridColumnType.Text
                            },
                            DataType = CustomFieldTypes.Normalize(customColumn.DataType) switch
                            {
                                CustomFieldTypes.Number => typeof(decimal?),
                                CustomFieldTypes.Date => typeof(DateTime?),
                                CustomFieldTypes.Boolean => typeof(bool?),
                                _ => typeof(string)
                            },
                            Sortable = true,
                            Filterable = true,
                            Resizable = true,
                            Property = GridColumn.CustomFieldPropertyPrefix + customColumn.Id,
                            CustomFieldId = customColumn.Id,
                            Title = customColumn.FieldName,
                            Visible = customColumn.ShowInGrid,
                            Width = "200px",
                            Selector = task =>
                            {
                                return task?.CustomColumns?.FirstOrDefault(c => c.Id == customColumn.Id)?.Value;
                            }
                        })
                        .ToList();

            var insertIndex = Math.Max(defaultColumns.Count - 1, 0);
            if (customGridColumns.Count > 0)
            {
                defaultColumns.InsertRange(insertIndex, customGridColumns);
            }
        }
    }
}
