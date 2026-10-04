using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Application.Services
{
    public class PhaseMasterService : IPhaseMasterService
    {
        private readonly IPhaseMasterRepository _repository;

        public PhaseMasterService(IPhaseMasterRepository repository)
        {
            _repository = repository;
        }

        public async Task<List<PhaseLookupDto>> GetAllAsync()
        {
            var phases = await _repository.GetAllAsync();

            return phases
                .OrderBy(p => p.Id)
                .Select(p => new PhaseLookupDto
                {
                    Id = p.Id,
                    Name = p.Name
                })
                .ToList();
        }
    }
}