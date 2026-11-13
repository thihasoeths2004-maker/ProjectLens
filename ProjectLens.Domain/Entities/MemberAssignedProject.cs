using System;
using System.Collections.Generic;

namespace ProjectLens.Domain.Entities
{
    public class MemberAssignedProject
    {
        public int Id { get; set; }

        public int ProjectId { get; set; }

        public int StaffId { get; set; }

        // Member assignment period
        public DateOnly StartDate { get; set; }

        public DateOnly? EndDate { get; set; }
        public bool IsCurrent { get; set; } = true;

        public DateTime CreatedDate { get; set; }


        // Who is assigned
        public Staff Staff { get; set; } = null!;


        // Who assigned this member
        public int AssignedById { get; set; }

        public Staff AssignedBy { get; set; } = null!;


        public Project Project { get; set; } = null!;


        public ICollection<TaskDetail> TaskDetails { get; set; }
            = new List<TaskDetail>();
    }
}
