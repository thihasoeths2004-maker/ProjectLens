using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface ITaskDetailsRepository
    {

        IQueryable<TaskDetail> GetAll();

        Task<TaskDetail?> GetByIdAsync(int id);

        Task AddAsync(TaskDetail taskDetail);

        Task UpdateAsync(TaskDetail taskDetail);

        Task DeleteAsync(int id);
    }
}
