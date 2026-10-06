using ProjectLens.Shared.Constants;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class WBSTaskDetailDTO
    {
        public int? TaskDetialId { get; set; }
        public bool HasTaskDetail => TaskDetialId.HasValue;
        public int? ProjectPhaseId { get; set; }
        public int? ProjectPhaseMasterId { get; set; }
        public int? TaskId { get; set; }
        public string? TaskName { get; set; }
        public int? AssigneeId { get; set; }
        public string? AssigneePhoto { get; set; }
        public string? AssigneeName { get; set; }
        public DateTime? PlanStartDate { get; set; }
        public DateTime? PlanEndDate { get; set; }
        public DateTime? ActualStartDate { get; set; }
        public DateTime? ActualEndDate { get; set; }
        public decimal? PlanManHour { get; set; }
        public decimal? ActualManHour { get; set; }
        public List<WBSPhaseCustomColumnDto>? CustomColumns { get; set; } = new List<WBSPhaseCustomColumnDto>();
        public int? InternalReviewerId { get; set; }
        public string? InternalReviewerPhoto { get; set; }
        public string? InternalReviewerName { get; set; }
        public string? Remark { get; set; }
        public byte? TaskStatus { get; set; } = WBSDefaults.TASK_STATUS_NOT_STARTED;

        public WBSTaskDetailDTO Clone()
        {
            var clone = (WBSTaskDetailDTO)MemberwiseClone();
            clone.CustomColumns = CustomColumns?.Select(c => c.Clone()).ToList();
            return clone;
        }
    }
}
