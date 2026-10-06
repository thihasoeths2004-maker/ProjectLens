namespace ProjectLens.Application.Interfaces.Services
{
    public interface ICurrentUserService
    {
        Task<int?> GetUserIdAsync();
        Task<int?> GetTeamIdAsync();
        Task<string?> GetNameAsync();
        Task<string?> GetStaffIdAsync();
        Task<string?> GetRoleAsync();
        Task<bool> IsAuthenticatedAsync();
    }
}