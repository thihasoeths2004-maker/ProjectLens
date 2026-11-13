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

            modelBuilder.Entity<PhaseMaster>(phase =>
            {
                phase.Property(x => x.Name).HasMaxLength(100).IsRequired()
                    .UseCollation("Latin1_General_100_CI_AS");
                phase.HasIndex(x => x.Name).IsUnique();
                phase.ToTable(table => table.HasCheckConstraint("CK_PhaseMasters_Name",
                    "LEN(LTRIM(RTRIM([Name]))) > 0 AND DATALENGTH([Name]) = DATALENGTH(LTRIM(RTRIM([Name])))"));
                phase.HasMany(x => x.Projects).WithOne(x => x.PhaseMaster)
                    .HasForeignKey(x => x.PhaseMasterId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<Department>()
                .HasIndex(department => department.Name)
                .IsUnique();

            modelBuilder.Entity<Role>(role =>
            {
                role.Property(x => x.Name).HasMaxLength(200).IsRequired();
                role.Property<string>("NormalizedName").HasMaxLength(200)
                    .HasComputedColumnSql("UPPER(LTRIM(RTRIM([Name])) COLLATE Latin1_General_100_CI_AS)", stored: true);
                role.HasIndex("NormalizedName").IsUnique().HasFilter(null);
                role.ToTable(table => table.HasCheckConstraint("CK_Roles_Name", "LEN(LTRIM(RTRIM([Name]))) > 0"));
            });

            modelBuilder.Entity<Team>()
                .HasOne(team => team.Department)
                .WithMany(department => department.Teams)
                .HasForeignKey(team => team.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Team>()
                .HasIndex(team => team.DepartmentId);

            modelBuilder.Entity<TeamMember>()
                .HasOne(member => member.Team)
                .WithMany(team => team.Members)
                .HasForeignKey(member => member.TeamId)
                .OnDelete(DeleteBehavior.Restrict);


            modelBuilder.Entity<MemberAssignedProject>()
                .HasOne(m => m.AssignedBy)
                .WithMany()
                .HasForeignKey(m => m.AssignedById)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<MemberAssignedProject>().Property(x => x.IsCurrent).HasDefaultValue(true);
            modelBuilder.Entity<MemberAssignedProject>().HasIndex(x => new { x.ProjectId, x.StaffId })
                .IsUnique().HasFilter("[IsCurrent] = 1");

            modelBuilder.Entity<WorkingCalendar>()
                .HasIndex(x => x.Date)
                .IsUnique();
            
            modelBuilder.Entity<Permission>().Property(x => x.Key).HasMaxLength(200);
            modelBuilder.Entity<Permission>().Property(x => x.Name).HasMaxLength(200);
            modelBuilder.Entity<Permission>().Property(x => x.Module).HasMaxLength(100);
            modelBuilder.Entity<Permission>().Property(x => x.Description).HasMaxLength(500);
            modelBuilder.Entity<Permission>().HasIndex(x => x.Key).IsUnique();
            modelBuilder.Entity<RoleTeamPermission>().Property(x => x.IsDelegated).HasDefaultValue(false);
            modelBuilder.Entity<RoleTeamPermission>().HasIndex(x => new { x.RoleId, x.TeamId, x.PermissionId })
                .IsUnique().HasFilter("[ProjectId] IS NULL AND [StaffId] IS NULL");
            modelBuilder.Entity<RoleTeamPermission>().HasIndex(x => new { x.RoleId, x.TeamId, x.ProjectId, x.PermissionId })
                .IsUnique().HasFilter("[ProjectId] IS NOT NULL AND [StaffId] IS NULL");
            modelBuilder.Entity<RoleTeamPermission>().HasIndex(x => new { x.StaffId, x.TeamId, x.RoleId, x.PermissionId })
                .IsUnique().HasFilter("[StaffId] IS NOT NULL AND [ProjectId] IS NULL");
            modelBuilder.Entity<RoleTeamPermission>().HasIndex(x => new { x.StaffId, x.TeamId, x.RoleId, x.ProjectId, x.PermissionId })
                .IsUnique().HasFilter("[StaffId] IS NOT NULL AND [ProjectId] IS NOT NULL");
            modelBuilder.Entity<RoleTeamPermission>().HasOne(x => x.Staff).WithMany().HasForeignKey(x => x.StaffId)
                .OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<RoleTeamPermission>().HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.NoAction);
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
            modelBuilder.Entity<Project>().Property(x => x.ArchivedAtUtc).IsConcurrencyToken();
        }
    }
}
