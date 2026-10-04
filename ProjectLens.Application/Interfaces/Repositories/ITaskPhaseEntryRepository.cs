using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface ITaskPhaseEntryRepository
    {
        Task<TaskDetail> AddAsync(TaskDetail taskDetail);

        Task<TaskDetail?> GetByIdAsync(int id);

        Task<IEnumerable<TaskDetail>> GetAllAsync();
    }
}
