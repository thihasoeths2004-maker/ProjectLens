using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ProjectLens.Infrastructure;

namespace ProjectLens.Application.Repositories
{
    public class TaskDetailsRepository : ITaskDetailsRepository
    {
        private readonly ApplicationDbContext _context;
        public TaskDetailsRepository(ApplicationDbContext context)
        {
            _context = context;
        }
        public async Task AddAsync(TaskDetail taskDetail)
        {
            _context.TaskDetails.Add(taskDetail);
            await _context.SaveChangesAsync();
        }

        public async Task DeleteAsync(int id)
        {
            var taskDeatil = await _context.TaskDetails.FindAsync(id);

            if (taskDeatil != null)
            {
                _context.TaskDetails.Remove(taskDeatil);
                await _context.SaveChangesAsync();
            }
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
            _context.TaskDetails.Update(taskDetail);
            await _context.SaveChangesAsync();
        }

    }
}
