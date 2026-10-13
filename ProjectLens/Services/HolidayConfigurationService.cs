using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Services;

public interface IHolidayConfigurationService
{
    Task<List<HolidayEntry>> GetAllAsync();
    Task<HolidayEntry> SaveAsync(HolidayValues values, HolidayEntry? original);
    Task DeleteAsync(HolidayEntry original);
    Task<HolidayImportPreview> PreviewAsync(IReadOnlyList<HolidayImportRow> rows, bool updateExisting);
    Task<HolidayImportResult> ImportAsync(HolidayImportPreview preview);
}

// This dedicated operation boundary leaves the existing public calendar reads/calculations unchanged.
public sealed class HolidayConfigurationService(IHolidayRepository repository,
    AuthenticationStateProvider authentication, IAuthorizationService authorization) : IHolidayConfigurationService
{
    private async Task AuthorizeAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        if (!(await authorization.AuthorizeAsync(user, null, ConfigurationAuthorization.HolidaysAccess)).Succeeded)
            throw new UnauthorizedAccessException("Manage holidays permission is required for the current team.");
    }
    public async Task<List<HolidayEntry>> GetAllAsync() { await AuthorizeAsync(); return await repository.GetHolidaysAsync(); }
    public async Task<HolidayEntry> SaveAsync(HolidayValues values, HolidayEntry? original)
    { await AuthorizeAsync(); return await repository.SaveHolidayAsync(values, original); }
    public async Task DeleteAsync(HolidayEntry original) { await AuthorizeAsync(); await repository.DeleteHolidayAsync(original); }
    public async Task<HolidayImportPreview> PreviewAsync(IReadOnlyList<HolidayImportRow> rows, bool updateExisting)
    {
        await AuthorizeAsync();
        // Validate size and shape before issuing a potentially large query.
        HolidayRules.Preview(rows, [], updateExisting);
        var existing = await repository.GetHolidaysForDatesAsync(rows.Where(r => r.Values.Date.HasValue).Select(r => r.Values.Date!.Value));
        return HolidayRules.Preview(rows, existing, updateExisting);
    }
    public async Task<HolidayImportResult> ImportAsync(HolidayImportPreview preview)
    { await AuthorizeAsync(); return await repository.ImportHolidaysAsync(preview); }
}
