using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface IProjectRepository
    {
        Task<IEnumerable<Project>> GetAllAsync();
        Task<Project?> GetByIdAsync(int id);
        Task AddAsync(Project project);
        Task UpdateAsync(Project project);
        Task DeleteAsync(int id);
        Task<bool> SaveChangesAsync();

        Task<Project?> GetByIdWithMembersAsync(int id);

        Task<IEnumerable<Project>> GetByStaffIdAsync(int staffId);
    }
}
