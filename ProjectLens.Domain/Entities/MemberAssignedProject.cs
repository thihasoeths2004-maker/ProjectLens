using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class MemberAssignedProject
    {
        public int Id { get; set; }

        public int ProjectId { get; set; }

        public int StaffId { get; set; }

        public DateOnly StartDate { get; set; }

        public DateOnly? EndDate { get; set; }

        public int CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; }

        public Project Project { get; set; } = null!;

        public Staff Staff { get; set; } = null!;
        public ICollection<TaskDetail> TaskDetails { get; set; } = new List<TaskDetail>();
    }
}
