using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Services
{
    public class TaskDetailsService : ITaskDetailsService
    {
        private readonly ITaskDetailsRepository _repository;

        public TaskDetailsService(ITaskDetailsRepository repository)
        {
            _repository = repository;
        }
        public async  Task AddTaskDetailAsync(TaskDetail taskDetail)
        {
            await _repository.AddAsync(taskDetail);
        }

        public async Task DeleteTaskDetailAsync(int id)
        {
            await _repository.DeleteAsync(id);
        }

        public async Task<TaskDetail?> GetTaskDetailAsync(int id)
        {
            return await _repository.GetByIdAsync(id);
        }

        public async Task<List<TaskDetail>> GetTaskDetailsAsync()
        {
            return await _repository.GetAll().ToListAsync();
        }

        public async Task<List<TaskDetail>> GetTaskDetailsBySizeAsync(int page, int size)
        {
            return await _repository
                .GetAll()
                .OrderBy(e => e.Id)
                .Skip((page - 1) * size)
                .Take(size)
                .ToListAsync();
        }

        public async Task UpdateTaskDetailAsync(TaskDetail taskDetail)
        {
            await _repository.UpdateAsync(taskDetail);
        }

        public async Task<List<TaskDetail>> GetTaskDetailsByProjectIdAsync(
    int projectId)
        {
            return await _repository
                .GetAll()
                .Where(x => x.ProjectPhase.ProjectId == projectId)
                .Include(x => x.Task)
                .Include(x => x.ProjectPhase)
                    .ThenInclude(x => x.PhaseMaster)
                .ToListAsync();
        }

    }
}
