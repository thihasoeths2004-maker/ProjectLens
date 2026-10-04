using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Repositories
{
    public class PhaseMasterRepository : IPhaseMasterRepository
    {

        private readonly IDbContextFactory<ApplicationDbContext> _factory;

        public PhaseMasterRepository(IDbContextFactory<ApplicationDbContext> factory)
        {
            _factory = factory;
        }
        public async Task<List<PhaseMaster>> GetAllAsync()
        {
            await using var context = await _factory.CreateDbContextAsync();

            return await context.PhaseMasters
                .OrderBy(x => x.Id)
                .ToListAsync();
        }
    }
}
