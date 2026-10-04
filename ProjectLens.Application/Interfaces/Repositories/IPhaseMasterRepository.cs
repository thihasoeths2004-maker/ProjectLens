using ProjectLens.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Repositories
{
    public interface IPhaseMasterRepository
    {
        Task<List<PhaseMaster>> GetAllAsync();
    }
}
