using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;
using ProjectLens.Application.Interfaces.Services;

namespace ProjectLens.Application.Repositories
{
    public class TaskDetailsRepository : ITaskDetailsRepository
    {
        private readonly ApplicationDbContext _context;
        private readonly IDbContextFactory<ApplicationDbContext> _factory;
        private readonly ITaskAuthorization _authorization;
        public TaskDetailsRepository(ApplicationDbContext context, IDbContextFactory<ApplicationDbContext> factory, ITaskAuthorization authorization)
        {
            _context = context;
            _factory = factory;
            _authorization = authorization;
        }
        public async Task AddAsync(TaskDetail taskDetail)
        {
            if (taskDetail.Id != 0) throw new ArgumentException("A new task phase cannot have an existing identifier.", nameof(taskDetail));
            await TaskDetailMutationWriter.WriteAsync(_factory, _authorization, taskDetail);
        }

        public async Task DeleteAsync(int id)
        {
            await TaskDetailMutationWriter.WriteAsync(_factory, _authorization, null, id);
        }

        public IQueryable<TaskDetail> GetAll()
        {
            return _context.TaskDetails.AsNoTracking();
        }

        public async Task<TaskDetail?> GetByIdAsync(int id)
        {
            return await _context.TaskDetails.FindAsync(id);
        }

        public async Task UpdateAsync(TaskDetail taskDetail)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(taskDetail.Id);
            await TaskDetailMutationWriter.WriteAsync(_factory, _authorization, taskDetail);
        }

    }
}
