using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface IMemberAssignedProjectRepository
    {
        Task AddAsync(MemberAssignedProject member);
        Task SaveChangesAsync();

        Task EndAssignmentAsync(
    int projectId,
    int staffId,
    DateOnly endDate);
    }
}
