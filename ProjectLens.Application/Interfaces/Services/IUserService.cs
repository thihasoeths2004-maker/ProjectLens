using ProjectLens.Shared.DTOs;
using System;
using System.Collections.Generic;
using System.Text;

namespace ProjectLens.Application.Interfaces.Services
{
    public interface IUserService
    {
        Task<IEnumerable<TeamMemberLookupDto>> GetMembersByTeamIdAsync(int teamId);


        Task<Dictionary<int, string>>
            GetStaffNamesByIdsAsync(IEnumerable<int> staffIds);
    }
}

