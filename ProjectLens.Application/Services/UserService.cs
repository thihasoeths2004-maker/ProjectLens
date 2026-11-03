
using Microsoft.EntityFrameworkCore;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Domain.Entities;
using ProjectLens.Infrastructure;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services
{
    public class UserService : IUserService
    {
        private readonly ApplicationDbContext _context;

        public UserService(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<TeamMemberLookupDto>>
            GetMembersByTeamIdAsync(int teamId)
        {
            return await _context.TeamMembers
                .AsNoTracking()
                .Where(tm =>
                    tm.TeamId == teamId &&
                    tm.IsCurrent)
                .Select(tm => new TeamMemberLookupDto
                {
                    Id = tm.StaffId,
                    FullName = tm.Staff.Name,
                    RoleName = tm.Role.Name,
                    DepartmentName = tm.Team.Department.Name
                })
                .Distinct()
                .ToListAsync();
        }


        public async Task<Dictionary<int, string>> GetStaffNamesByIdsAsync(
            IEnumerable<int> staffIds)
        {
            var ids = staffIds
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            if (ids.Count == 0)
            {
                return new Dictionary<int, string>();
            }

            return await _context.Set<Staff>()
                .AsNoTracking()
                .Where(staff => ids.Contains(staff.Id))
                .ToDictionaryAsync(
                    staff => staff.Id,
                    staff => staff.Name);
        }

    }
}
