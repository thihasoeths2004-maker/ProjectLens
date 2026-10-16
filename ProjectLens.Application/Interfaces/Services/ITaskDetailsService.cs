using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface ITaskDetailsService
    {
        Task<List<TaskDetail>> GetTaskDetailsAsync();

        Task<List<TaskDetail>> GetTaskDetailsBySizeAsync(int page, int size);

        Task<TaskDetail?> GetTaskDetailAsync(int id);

        Task AddTaskDetailAsync(TaskDetail taskDetail);

        Task UpdateTaskDetailAsync(TaskDetail taskDetail);

        Task DeleteTaskDetailAsync(int id);

        Task<List<TaskDetail>> GetTaskDetailsByProjectIdAsync(int projectId);
    }
}
