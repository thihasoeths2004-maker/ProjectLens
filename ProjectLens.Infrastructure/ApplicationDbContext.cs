using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;

namespace ProjectLens.Infrastructure
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<MemberAssignedProject> MemberAssignedProjects
            => Set<MemberAssignedProject>();

        public DbSet<PhaseMaster> PhaseMasters
            => Set<PhaseMaster>();

        public DbSet<Project> Projects
            => Set<Project>();

        public DbSet<ProjectPhase> ProjectPhases
            => Set<ProjectPhase>();

        public DbSet<ProjectPhaseCustomField> ProjectPhaseCustomFields
            => Set<ProjectPhaseCustomField>();

        public DbSet<Role> Roles
            => Set<Role>();

        public DbSet<Department> Departments 
            => Set<Department>();

        public DbSet<Staff> Staffs
            => Set<Staff>();

        public DbSet<Tasks> Tasks
            => Set<Tasks>();

        public DbSet<TaskCustomValue> TaskCustomValues
            => Set<TaskCustomValue>();

        public DbSet<TaskDetail> TaskDetails
            => Set<TaskDetail>();

        public DbSet<Team> Teams
            => Set<Team>();

        public DbSet<TeamMember> TeamMembers
            => Set<TeamMember>();

        public DbSet<WorkingCalendar> WorkingCalendars
            => Set<WorkingCalendar>();

        public DbSet<SystemSetting> SystemSettings
            => Set<SystemSetting>();

        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<MemberAssignedProject>()
                .HasOne(m => m.Staff)
                .WithMany(s => s.MemberAssignedProjects)
                .HasForeignKey(m => m.StaffId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Department>()
                .HasIndex(department => department.Name)
                .IsUnique();

            modelBuilder.Entity<TeamMember>()
                .HasOne(member => member.Department)
                .WithMany(department => department.TeamMembers)
                .HasForeignKey(member => member.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);


            modelBuilder.Entity<MemberAssignedProject>()
                .HasOne(m => m.AssignedBy)
                .WithMany()
                .HasForeignKey(m => m.AssignedById)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<WorkingCalendar>()
                .HasIndex(x => x.Date)
                .IsUnique();

            modelBuilder.Entity<AuditLog>()
    .HasIndex(x => new { x.ProjectId, x.ChangedAt });
        }
    }
}