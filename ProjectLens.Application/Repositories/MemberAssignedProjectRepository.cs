using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Repositories
{
    public class MemberAssignedProjectRepository
    : IMemberAssignedProjectRepository
    {
        private readonly IDbContextFactory<ApplicationDbContext> _factory;


        public MemberAssignedProjectRepository(
            IDbContextFactory<ApplicationDbContext> factory)
        {
            _factory = factory;
        }


        public async Task AddAsync(MemberAssignedProject member)
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            await context.MemberAssignedProjects.AddAsync(member);

            await context.SaveChangesAsync();
        }


        public async Task SaveChangesAsync()
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            await context.SaveChangesAsync();
        }

        public async Task EndAssignmentAsync(
    int projectId,
    int staffId,
    DateOnly endDate)
        {
            await using var context =
                await _factory.CreateDbContextAsync();

            var assignment = await context.MemberAssignedProjects
                .FirstOrDefaultAsync(x =>
                    x.ProjectId == projectId &&
                    x.StaffId == staffId &&
                    x.EndDate == null);

            if (assignment is null)
                return;

            assignment.EndDate = endDate;

            await context.SaveChangesAsync();
        }
    }
}
