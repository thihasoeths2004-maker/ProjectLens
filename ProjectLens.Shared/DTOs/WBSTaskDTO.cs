using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class WBSTaskDTO
    {
        //Code Phase(CP)
        public int? CP_TaskDetialId { get; set; }
        public int? CP_AssigneeId { get; set; }
        public string? CP_Assignee { get; set; }
        public string? Pgm { get; set; }
        public int? Loc { get; set; }
        public decimal? CP_PlannedManDays { get; set; }
        public DateTime? CP_PlannedStart { get; set; }
        public DateTime? CP_PlannedEnd { get; set; }
        public DateTime? CP_ActualStart { get; set; }
        public DateTime? CP_ActualEnd { get; set; }
        public decimal? CP_ManualCorrectionHours { get; set; }
        public decimal? CP_InvestigationHours { get; set; }
        public decimal? CP_QaReportHours { get; set; }
        public decimal? CP_Internal_Support_ReviewerHours { get; set; }
        public decimal? CP_ExternalReviewHours { get; set; }
        public decimal? CP_TotalManHours { get; set; }
        public decimal? CP_Days { get; set; }
        public string? CP_QANumbers { get; set; }
        public string? CP_Remark { get; set; }

        //UT Creation Phase(UTCP)
        public int? UTCP_TaskDetialId { get; set; }
        public int? UTCP_AssigneeId { get; set; }
        public string? UTCP_Assignee { get; set; }
        public decimal? UTCP_PlannedManDays { get; set; }
        public int? UTCP_PlanTestCaseCount { get; set; }
        public int? UTCP_ActualTestCaseCount { get; set; }
        public DateTime? UTCP_PlannedStart { get; set; }
        public DateTime? UTCP_PlannedEnd { get; set; }
        public DateTime? UTCP_ActualStart { get; set; }
        public DateTime? UTCP_ActualEnd { get; set; }
        public decimal? UTCP_ManHour { get; set; }
        public decimal? UTCP_InternalReviewerManHour { get; set; }
        public decimal? UTCP_ExternalReviewModificationManHour { get; set; }
        public decimal? UTCP_TotalManHours { get; set; }
        public decimal? UTCP_Days { get; set; }
        public string? UTCP_Remark { get; set; }

        //UT Execution Phase(UTEP)
        public int? UTEP_TaskDetialId { get; set; }
        public int? UTEP_AssigneeId { get; set; }
        public string? UTEP_Assignee { get; set; }
        public decimal? UTEP_PlannedManDays { get; set; }
        public DateTime? UTEP_PlannedStart { get; set; }
        public DateTime? UTEP_PlannedEnd { get; set; }
        public DateTime? UTEP_ActualStart { get; set; }
        public DateTime? UTEP_ActualEnd { get; set; }
        public decimal? UTEP_ManHour { get; set; }
        public decimal? UTEP_InternalReviewerManHour { get; set; }
        public decimal? UTEP_ExternalReviewModificationManHour { get; set; }
        public decimal? UTEP_TotalManHours { get; set; }
        public decimal? UTEP_Days { get; set; }
        public string? UTEP_Remark { get; set; }
    }
}
