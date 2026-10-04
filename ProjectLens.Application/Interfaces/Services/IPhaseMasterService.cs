using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface IPhaseMasterService
    {
        Task<List<PhaseLookupDto>> GetAllAsync();
    }
}
