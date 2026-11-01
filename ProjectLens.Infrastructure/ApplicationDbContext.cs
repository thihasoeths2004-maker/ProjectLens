using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure.Configurations;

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

        public DbSet<PasswordRecoverySession> PasswordRecoverySessions
            => Set<PasswordRecoverySession>();

        public DbSet<PasswordRecoveryRateLimit> PasswordRecoveryRateLimits
            => Set<PasswordRecoveryRateLimit>();

        public DbSet<Tasks> Tasks
            => Set<Tasks>();

        public DbSet<TaskCustomValue> TaskCustomValues
            => Set<TaskCustomValue>();

        public DbSet<TaskDetail> TaskDetails
            => Set<TaskDetail>();

        public DbSet<ExternalReviewPhase> ExternalReviewPhases => Set<ExternalReviewPhase>();
        public DbSet<ExternalReviewPhaseCategory> ExternalReviewPhaseCategories => Set<ExternalReviewPhaseCategory>();
        public DbSet<ExternalReviewPhaseMapping> ExternalReviewPhaseMappings => Set<ExternalReviewPhaseMapping>();
        public DbSet<ExternalReview> ExternalReviews => Set<ExternalReview>();

        public DbSet<Team> Teams
            => Set<Team>();

        public DbSet<TeamMember> TeamMembers
            => Set<TeamMember>();

        public DbSet<WorkingCalendar> WorkingCalendars
            => Set<WorkingCalendar>();

        public DbSet<SystemSetting> SystemSettings
            => Set<SystemSetting>();

        public DbSet<Permission> Permissions => Set<Permission>();

        public DbSet<RoleTeamPermission> RoleTeamPermissions => Set<RoleTeamPermission>();

        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

        public DbSet<GitHubCopilotConnection> GitHubCopilotConnections
    => Set<GitHubCopilotConnection>();

        protected override void OnModelCreating(
            ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ConfigureExternalReviews();

            modelBuilder.Entity<SystemSetting>(setting =>
            {
                setting.Property(x => x.Value).HasPrecision(4, 2).HasDefaultValue(7.5m);
                setting.HasIndex(x => x.ProjectId).IsUnique();
                setting.HasOne(x => x.Project).WithOne(x => x.SystemSetting)
                    .HasForeignKey<SystemSetting>(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
                setting.ToTable(table => table.HasCheckConstraint("CK_SystemSettings_WorkingHours",
                    "[Value] > 0 AND [Value] <= 24"));
            });

            modelBuilder.Entity<Staff>(staff =>
            {
                staff.Property(x => x.CompanyEmail).HasMaxLength(254).IsUnicode(false);
                staff.HasIndex(x => x.CompanyEmail).IsUnique().HasFilter("[CompanyEmail] IS NOT NULL");
                staff.Property(x => x.RecoveryEmailVersion).IsConcurrencyToken().HasDefaultValue(0);
                staff.Property(x => x.AuthenticationVersion).IsConcurrencyToken().HasDefaultValue(0);
            });

            modelBuilder.Entity<PasswordRecoverySession>(session =>
            {
                session.Property(x => x.Id).ValueGeneratedNever();
                session.Property(x => x.CompanyEmail).HasMaxLength(254).IsUnicode(false);
                session.Property(x => x.OtpDigest).HasMaxLength(64).IsUnicode(false);
                session.Property(x => x.ResetTokenDigest).HasMaxLength(64).IsUnicode(false);
                session.Property(x => x.RowVersion).IsRowVersion();
                session.HasOne(x => x.Staff).WithMany().HasForeignKey(x => x.StaffId)
                    .OnDelete(DeleteBehavior.Cascade);
                session.HasIndex(x => new { x.StaffId, x.SessionExpiresAtUtc });
                session.HasIndex(x => x.SessionExpiresAtUtc);
                session.ToTable(table => table.HasCheckConstraint("CK_PasswordRecoverySessions_Counters",
                    "[SendCount] >= 0 AND [FailedAttempts] >= 0"));
            });

            modelBuilder.Entity<PasswordRecoveryRateLimit>(limit =>
            {
                limit.HasKey(x => x.EmailDigest);
                limit.Property(x => x.EmailDigest).HasMaxLength(64).IsUnicode(false);
                limit.Property(x => x.RowVersion).IsRowVersion();
                limit.HasIndex(x => x.WindowStartedAtUtc);
                limit.ToTable(table => table.HasCheckConstraint("CK_PasswordRecoveryRateLimits_Counters",
                    "[SendCount] >= 0 AND [FailedAttempts] >= 0"));
            });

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
            
            modelBuilder.Entity<Permission>().Property(x => x.Key).HasMaxLength(200);
            modelBuilder.Entity<Permission>().Property(x => x.Name).HasMaxLength(200);
            modelBuilder.Entity<Permission>().Property(x => x.Module).HasMaxLength(100);
            modelBuilder.Entity<Permission>().Property(x => x.Description).HasMaxLength(500);
            modelBuilder.Entity<Permission>().HasIndex(x => x.Key).IsUnique();
            modelBuilder.Entity<RoleTeamPermission>().HasIndex(x => new { x.RoleId, x.TeamId, x.PermissionId }).IsUnique();
            modelBuilder.Entity<RoleTeamPermission>().HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<RoleTeamPermission>().HasOne(x => x.Team).WithMany().HasForeignKey(x => x.TeamId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<RoleTeamPermission>().HasOne(x => x.Permission).WithMany(x => x.RoleTeamPermissions).HasForeignKey(x => x.PermissionId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<RoleTeamPermission>().HasOne(x => x.AssignedByStaff).WithMany().HasForeignKey(x => x.AssignedByStaffId).OnDelete(DeleteBehavior.SetNull);
            modelBuilder.Entity<AuditLog>()
    .HasIndex(x => new { x.ProjectId, x.ChangedAt });

            modelBuilder.Entity<GitHubCopilotConnection>(connection =>
            {
                connection.HasKey(x => x.Id);

                connection.Property(x => x.GitHubLogin)
                    .HasMaxLength(100)
                    .IsRequired();

                connection.Property(x => x.ProtectedAccessToken)
                    .IsRequired();

                connection.HasIndex(x => x.StaffId)
                    .IsUnique();

                connection.HasOne(x => x.Staff)
                    .WithMany()
                    .HasForeignKey(x => x.StaffId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}
