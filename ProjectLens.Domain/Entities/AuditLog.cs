namespace ProjectLens.Domain.Entities
{
    public class AuditLog
    {
        public long Id { get; set; }

        public string EntityName { get; set; } = string.Empty;

        public int? EntityId { get; set; }

        public int? ProjectId { get; set; }

        public string Action { get; set; } = string.Empty;

        public int? ChangedByStaffId { get; set; }

        public DateTime ChangedAt { get; set; }

        public string? ChangesJson { get; set; }

        public string? Reason { get; set; }

        public string? IpAddress { get; set; }

        public string? Source { get; set; }

        public string? CorrelationId { get; set; }
    }
}