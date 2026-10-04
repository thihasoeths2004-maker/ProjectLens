using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Shared.DTOs
{
    public class WorkingCalendarDto
    {
        public DateTime Date { get; set; }

        public string Name { get; set; } = string.Empty;

        public bool IsNonWorkingDay { get; set; }

        public string? Description { get; set; }
    }
}
