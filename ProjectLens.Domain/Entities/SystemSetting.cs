using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Domain.Entities
{
    public class SystemSetting
    {
        public int Id { get; set; }

        public int ProjectId { get; set; }

        public decimal Value { get; set; } = 7.5m;

        public Project Project { get; set; } = null!;
    }
}
