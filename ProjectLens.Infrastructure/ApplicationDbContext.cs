using Microsoft.EntityFrameworkCore;
using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;


namespace ProjectLens.Infrastructure
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<MemberAssignedProject> MemberAssignedProjects => Set<MemberAssignedProject>();
        public DbSet<PhaseMaster> PhaseMasters => Set<PhaseMaster>();
        public DbSet<Project> Projects => Set<Project>();
        public DbSet<ProjectPhase> ProjectPhases => Set<ProjectPhase>();
        public DbSet<ProjectPhaseCustomField> ProjectPhaseCustomFields => Set<ProjectPhaseCustomField>();
        public DbSet<Role> Roles => Set<Role>();
        public DbSet<Staff> Staffs => Set<Staff>();
        public DbSet<Tasks> Tasks => Set<Tasks>();
        public DbSet<TaskCustomValue> TaskCustomValues => Set<TaskCustomValue>();
        public DbSet<TaskDetail> TaskDetails => Set<TaskDetail>();
        public DbSet<Team> Teams => Set<Team>();
        public DbSet<TeamMember> TeamMembers => Set<TeamMember>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

        }
    }
}