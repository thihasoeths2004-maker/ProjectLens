using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class Tasks
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public ICollection<TaskDetail> TaskDetails { get; set; } = new List<TaskDetail>();

        public ICollection<TaskCustomValue> CustomValues { get; set; } = new List<TaskCustomValue>();
    }
}
