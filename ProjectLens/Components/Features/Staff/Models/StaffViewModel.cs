namespace ProjectLens.Components.Features.Staff.Models
{
    public class StaffViewModel
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string EmployeeId { get; set; } = string.Empty;
        public string CompanyEmail { get; set; } = string.Empty;
        public string Position { get; set; } = string.Empty;
        public int? RoleId { get; set; }
        public string Nrc { get; set; } = string.Empty;
        public DateTime? DateOfBirth { get; set; }
        public string Department { get; set; } = string.Empty;
        public int? DepartmentId { get; set; }
        public string TeamName { get; set; } = string.Empty;
        public int? TeamId { get; set; }
        public DateTime? JoinDate { get; set; }
        public string AvatarUrl { get; set; } = string.Empty;
        public ProjectLens.Application.Models.StaffMembershipStatus Status { get; set; }
        public string ImportStatus { get; set; } = string.Empty;
        public string ImportMessage { get; set; } = string.Empty;
    }
}
