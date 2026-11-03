using System.Text.RegularExpressions;
using ProjectLens.Application.Models;
using ProjectLens.Shared.Constants;

namespace ProjectLens.Application.Validators;

public sealed partial class StaffRegistrationValidator
{
    public RegistrationValidationResult Validate(StaffRegistrationRequest request, IReadOnlySet<int> validTeamIds, IReadOnlySet<int> validRoleIds)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length < 2) errors.Add("Full name must contain at least 2 characters.");
        if (string.IsNullOrWhiteSpace(request.EmployeeId)) errors.Add("Employee ID is required.");
        else if (!EmployeeIdPattern().IsMatch(request.EmployeeId.Trim())) errors.Add("Employee ID may contain only letters, numbers, hyphens and underscores.");
        if (string.IsNullOrWhiteSpace(request.Nrc)) errors.Add("NRC / National ID is required.");
        if (!string.IsNullOrWhiteSpace(request.CompanyEmail))
        {
            try { CompanyEmailRules.Normalize(request.CompanyEmail); }
            catch (ArgumentException) { errors.Add(CompanyEmailRules.ValidationMessage); }
        }
        if (request.DateOfBirth is null) errors.Add("Date of birth is required.");
        else if (request.DateOfBirth.Value.Date >= DateTime.Today) errors.Add("Date of birth must be in the past.");
        else if (request.DateOfBirth.Value.Date > DateTime.Today.AddYears(-16)) errors.Add("Employee must be at least 16 years old.");
        if (request.JoinDate is null) errors.Add("Join date is required.");
        else if (request.DateOfBirth is not null && request.JoinDate.Value.Date <= request.DateOfBirth.Value.Date) errors.Add("Join date must be after date of birth.");
        if (!validTeamIds.Contains(request.TeamId)) errors.Add("Select a valid team.");
        if (!validRoleIds.Contains(request.RoleId)) errors.Add("Select a valid role.");
        return errors.Count == 0 ? RegistrationValidationResult.Success : new(false, errors);
    }

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex EmployeeIdPattern();
}
