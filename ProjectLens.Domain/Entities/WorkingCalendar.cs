namespace ProjectLens.Domain.Entities
{
    public class WorkingCalendar
    {
        public int Id { get; set; }

        /// <summary>
        /// Date that is not a normal working day.
        /// </summary>
        public DateTime Date { get; set; }

        /// <summary>
        /// Name of the holiday or exception.
        /// Example: Thingyan Holiday.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// True when this date is a non-working day.
        /// </summary>
        public bool IsNonWorkingDay { get; set; } = true;

        public string? Description { get; set; }
    }
}