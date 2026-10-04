using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.DTOs;
using ProjectLens.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ProjectLens.Application.Services
{
        public class UserService : IUserService
        {
            private readonly ApplicationDbContext _context;

            public UserService(ApplicationDbContext context)
            {
                _context = context;
            }

            public async Task<IEnumerable<TeamMemberLookupDto>> GetMembersByTeamIdAsync(int teamId)
            {
                return await _context.TeamMembers
                    .Include(tm => tm.Staff)
                    .Where(tm => tm.TeamId == teamId && tm.IsCurrent)
                    .Select(tm => new TeamMemberLookupDto
                    {
                        // The Staff PK Id (int) matches what MemberAssignedProject expects
                        Id = tm.StaffId,

                        // Adjusted to match your Staff entity string property: Name
                        FullName = tm.Staff.Name
                    })
                    .Distinct()
                    .ToListAsync();
            }
        }
    }
