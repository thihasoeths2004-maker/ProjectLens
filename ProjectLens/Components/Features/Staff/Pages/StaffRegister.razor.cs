using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using ProjectLens.Application.Interfaces;
using ProjectLens.Application.Models;
using ProjectLens.Components.Features.Staff.Models;
using ProjectLens.Domain.Entities;
using ProjectLens.Application.Interfaces.Services;
using ProjectLens.Shared.Constants;
using Radzen;
using Radzen.Blazor;

namespace ProjectLens.Components.Features.Staff.Pages;

public partial class StaffRegister
{
    [Inject] protected NavigationManager NavigationManager { get; set; } = default!;
    [Inject] protected NotificationService NotificationService { get; set; } = default!;
    [Inject] protected DialogService DialogService { get; set; } = default!;
    [Inject] protected IStaffRegistrationService RegistrationService { get; set; } = default!;
    [Inject] protected IStaffManagementAuthorization StaffAuthorization { get; set; } = default!;

    private const long MaxFileSize = 10 * 1024 * 1024;
    private static readonly string[] RequiredImportHeaders =
        ["Name", "EmployeeId", "Position", "Department", "Team", "JoinDate"];
    StaffViewModel model = NewModel();
    RadzenTemplateForm<StaffViewModel>? registrationForm;
    bool joinDateCalendarOpen;
    string joinDateText = FormatJoinDate(DateTime.Today);
    bool joinDateTouched;
    private static readonly string[] JoinDateFormats = ["d MMM yyyy", "dd MMM yyyy", "d/M/yyyy", "dd/MM/yyyy", "yyyy-MM-dd"];
    List<StaffViewModel> importPreview = [];
    List<Team> teams = [];
    List<Role> roles = [];
    List<Department> departments = [];
    string registerMode = "manual";
    bool isSaving;
    bool canManageStaff;
    bool isLoadingFile;
    bool showTemplateHelp;
    string? uploadedFileName;
    string? uploadError;
    int uploadInputVersion;
    bool PersonalDetailsComplete =>
        !string.IsNullOrEmpty(model.Name) &&
        !string.IsNullOrEmpty(model.EmployeeId) &&
        model.JoinDate.HasValue;
    bool WorkInformationComplete =>
        PersonalDetailsComplete &&
        model.RoleId.HasValue &&
        model.DepartmentId.HasValue &&
        model.TeamId.HasValue;
    int ActiveStep => !PersonalDetailsComplete ? 1 : !WorkInformationComplete ? 2 : 3;
    IReadOnlySet<int> TeamIds => teams.Select(x => x.Id).ToHashSet();
    IReadOnlySet<int> RoleIds => roles.Select(x => x.Id).ToHashSet();
    IEnumerable<Team> AvailableTeams => model.DepartmentId is int departmentId
        ? teams.Where(x => x.DepartmentId == departmentId)
        : [];
    int ReadyCount => importPreview.Count(x => x.ImportStatus == "Ready");
    int UpdateCount => importPreview.Count(x => x.ImportStatus == "Update");
    int SkippedCount => importPreview.Count(x => x.ImportStatus == "Skipped");
    int InvalidCount => importPreview.Count(x => x.ImportStatus == "Invalid");

    string StepState(int step) =>
        step == ActiveStep ? "active" :
        step < ActiveStep ? "complete" : "upcoming";

    void RefreshProgress() => StateHasChanged();

    void CommitJoinDate()
    {
        // Keep incomplete or invalid text for correction; never fall back to the previous date.
        model.JoinDate = ParseJoinDate(joinDateText);
        if (model.JoinDate.HasValue) joinDateText = FormatJoinDate(model.JoinDate.Value);
        joinDateTouched = true;
        registrationForm?.EditContext?.NotifyFieldChanged(FieldIdentifier.Create(() => joinDateText));
    }

    bool IsJoinDateFormatValid() => string.IsNullOrWhiteSpace(joinDateText) || ParseJoinDate(joinDateText).HasValue;

    static DateTime? ParseJoinDate(string? text) => DateTime.TryParseExact(text?.Trim(), JoinDateFormats,
        CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date) ? date.Date : null;

    static string FormatJoinDate(DateTime date) => date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

    async Task OnJoinDateKeyDown(KeyboardEventArgs args)
    {
        if (args.AltKey && args.Key == "ArrowDown") await ToggleJoinDateCalendar();
        else if (args.Key == "Escape") CloseJoinDateCalendar();
    }

    Task ToggleJoinDateCalendar() { joinDateCalendarOpen = !joinDateCalendarOpen; return Task.CompletedTask; }

    void CloseJoinDateCalendar() => joinDateCalendarOpen = false;

    async Task OnJoinDateSelected(DateTime? date)
    {
        joinDateText = date.HasValue ? FormatJoinDate(date.Value) : string.Empty;
        CommitJoinDate();
        CloseJoinDateCalendar();
        await Task.CompletedTask;
    }

    void OnJoinDateCalendarKeyDown(KeyboardEventArgs args)
    {
        if (args.Key == "Escape") CloseJoinDateCalendar();
    }

    bool IsCompanyEmailValid()
    {
        if (string.IsNullOrWhiteSpace(model.CompanyEmail)) return true;
        try { CompanyEmailRules.Normalize(model.CompanyEmail); return true; }
        catch (ArgumentException) { return false; }
    }

    void DepartmentChanged()
    {
        if (model.TeamId is int teamId && !AvailableTeams.Any(team => team.Id == teamId))
            model.TeamId = null;
        RefreshProgress();
    }

    protected override async Task OnInitializedAsync()
    {
        try
        {
            if (!await CheckManagePermissionAsync()) return;
            var allTeams = await RegistrationService.GetTeamsAsync();
            foreach (var team in allTeams)
                if (await StaffAuthorization.CanManageAsync(teamId: team.Id)) teams.Add(team);
            roles = await RegistrationService.GetRolesAsync();
            departments = await RegistrationService.GetDepartmentsAsync();
        }
        catch (Exception ex)
        {
            Notify(NotificationSeverity.Error, "Could not load registration data", ex.Message);
        }
    }

    void GoBack()
    {
        if (!isLoadingFile) NavigationManager.NavigateTo("/staff");
    }

    void ChangeRegistrationMode(string mode)
    {
        if (!isLoadingFile && !isSaving) registerMode = mode;
    }
    void ResetForm()
    {
        model = NewModel();
        joinDateText = FormatJoinDate(model.JoinDate!.Value);
        joinDateTouched = false;
        joinDateCalendarOpen = false;
    }

    async Task<bool> CheckManagePermissionAsync()
    {
        // Keep the current page (and InputFile's JS element/file map) mounted
        // while permission is checked. Only hide it after an actual denial.
        canManageStaff = await StaffAuthorization.CanManageAsync();
        if (!canManageStaff) NavigationManager.NavigateTo("/access-denied");
        return canManageStaff;
    }

    async Task OnSubmit(StaffViewModel item)
    {
        CommitJoinDate();
        if (!model.JoinDate.HasValue) return;
        if (isSaving || !await CheckManagePermissionAsync()) return;
        isSaving = true;
        try
        {
            var result = await RegistrationService.RegisterAsync(ToRequest(item), TeamIds, RoleIds);
            if (result.Created)
            {
                Notify(NotificationSeverity.Success, "Employee registered", $"{item.Name} ({item.EmployeeId}) was saved successfully.");
                ResetForm();
            }
            else
            {
                Notify(result.Duplicate ? NotificationSeverity.Warning : NotificationSeverity.Error,
                    result.Duplicate ? "Employee already exists" : "Check the employee details", result.Error ?? "Registration failed.");
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            await CheckManagePermissionAsync();
            Notify(NotificationSeverity.Warning, "Access denied", ex.Message);
        }
        catch (Exception ex)
        {
            Notify(NotificationSeverity.Error, "Registration failed", ex.Message);
        }
        finally { isSaving = false; }
    }

    async Task OnFileSelected(InputFileChangeEventArgs args)
    {
        // Set the guard before the first await so another selection cannot
        // replace the browser file map while this handler is using it.
        if (isLoadingFile || isSaving) return;
        isLoadingFile = true;
        importPreview = [];
        uploadedFileName = null;
        uploadError = null;
        showTemplateHelp = false;
        try
        {
            if (!await CheckManagePermissionAsync()) return;
            var file = args.File;
            if (file.Size > MaxFileSize)
                throw new InvalidDataException("The file is too large. Choose a CSV or XLSX file up to 10 MB.");
            var extension = Path.GetExtension(file.Name).ToLowerInvariant();
            if (extension is not ".csv" and not ".xlsx")
                throw new InvalidDataException("Choose a CSV or XLSX file.");

            await using var uploadStream = file.OpenReadStream(MaxFileSize);
            List<StaffViewModel> rows;
            if (extension == ".csv")
            {
                rows = await ReadCsvAsync(uploadStream);
            }
            else
            {
                // BrowserFileStream is not seekable. Open XML/System.IO.Packaging
                // requires a seekable stream when reading an XLSX package.
                await using var excelStream = new MemoryStream();
                await uploadStream.CopyToAsync(excelStream);
                excelStream.Position = 0;
                rows = ReadXlsx(excelStream);
            }
            await ClassifyRowsAsync(rows);
            importPreview = rows;
            uploadedFileName = file.Name;
            showTemplateHelp = false;
            Notify(NotificationSeverity.Info, "File checked", $"{ReadyCount} ready, {SkippedCount} duplicate, {InvalidCount} invalid row(s).");
        }
        catch (ImportTemplateFormatException ex)
        {
            uploadError = ex.Message;
            showTemplateHelp = true;
            Notify(NotificationSeverity.Warning, "Template format required", ex.Message);
            var download = await DialogService.Confirm(
                $"{ex.Message}\n\nWould you like to download the official Excel template now?",
                "This file does not match the import template",
                new ConfirmOptions
                {
                    OkButtonText = "Download template",
                    CancelButtonText = "Not now"
                });
            if (download == true) DownloadTemplate();
        }
        catch (Exception ex)
        {
            uploadError = ex is InvalidDataException ? ex.Message :
                "The file could not be processed. Choose a valid CSV or XLSX file using the staff import template and try again.";
            Console.Error.WriteLine(ex);
            Notify(NotificationSeverity.Error, "Could not read file", uploadError);
        }
        finally
        {
            isLoadingFile = false;
            // Reading and stream disposal have finished. Reset the picker now,
            // allowing the same corrected file to trigger OnChange again.
            uploadInputVersion++;
        }
    }

    void DownloadTemplate() =>
        NavigationManager.NavigateTo("/downloads/staff-import-template", forceLoad: true);

    async Task ClassifyRowsAsync(List<StaffViewModel> rows)
    {
        var existing = await RegistrationService.GetExistingStaffAsync(rows.Select(x => x.EmployeeId));
        var seenEmployees = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var referenceErrors = new List<string>();
            if (FindEntityId(roles.Select(x => (x.Id, x.Name)), row.Position) is null)
                referenceErrors.Add($"Position '{row.Position}' does not exist in the Roles table.");
            if (FindEntityId(teams.Select(x => (x.Id, x.Name)), row.TeamName) is null)
                referenceErrors.Add($"Team '{row.TeamName}' does not exist in the Teams table.");
            if (FindEntityId(departments.Select(x => (x.Id, x.Name)), row.Department) is null)
                referenceErrors.Add($"Department '{row.Department}' does not exist in the Departments table.");
            ResolveReferences(row);
            if (row.TeamId is int teamId && row.DepartmentId is int departmentId)
            {
                var team = teams.FirstOrDefault(x => x.Id == teamId);
                if (team is not null && team.DepartmentId != departmentId)
                    referenceErrors.Add($"Team '{team.Name}' belongs to a different department.");
            }
            var request = ToRequest(row);
            var validation = RegistrationService.Validate(request, TeamIds, RoleIds);
            if (!validation.IsValid || referenceErrors.Count > 0)
            {
                row.ImportStatus = "Invalid";
                row.ImportMessage = string.Join(" ", referenceErrors.Concat(validation.Errors.Where(error =>
                    !error.Equals("Select a valid role.", StringComparison.Ordinal) &&
                    !error.Equals("Select a valid team.", StringComparison.Ordinal) &&
                    !error.Equals("Select a valid department.", StringComparison.Ordinal))));
                continue;
            }

            var employeeKey = Normalize(row.EmployeeId);
            if (!seenEmployees.Add(employeeKey))
            {
                row.ImportStatus = "Invalid";
                row.ImportMessage = "Employee ID appears more than once in this file.";
            }
            else if (existing.TryGetValue(employeeKey, out var staff))
            {
                var changed = !staff.IsInactive && HasChanges(staff, request);
                row.ImportStatus = changed ? "Update" : "Skipped";
                row.ImportMessage = staff.IsInactive ? "Employee is inactive. Use Reactivate in the Staff directory." :
                    changed ? "Employee exists and changed values will update Staffs." : "Employee exists with no changes; this row will be skipped.";
            }
            else
            {
                row.ImportStatus = "Ready";
                row.ImportMessage = "Validated and ready to create.";
            }
        }
    }

    void ResolveReferences(StaffViewModel row)
    {
        row.TeamId = FindEntityId(teams.Select(x => (x.Id, x.Name)), row.TeamName);
        row.DepartmentId = FindEntityId(departments.Select(x => (x.Id, x.Name)), row.Department);
        var roleId = FindEntityId(roles.Select(x => (x.Id, x.Name)), row.Position);
        var role = roles.FirstOrDefault(x => x.Id == roleId);
        row.RoleId = role?.Id;
        var team = teams.FirstOrDefault(x => x.Id == row.TeamId);
        if (team is not null) row.TeamName = team.Name;
        if (team is not null && row.DepartmentId is null)
            row.DepartmentId = team.DepartmentId;
        if (role is not null) row.Position = role.Name;
        var department = departments.FirstOrDefault(x => x.Id == row.DepartmentId);
        if (department is not null) row.Department = department.Name;
    }

    static bool HasChanges(ExistingStaffRegistration staff, StaffRegistrationRequest row) =>
        !string.Equals(staff.Name.Trim(), row.Name.Trim(), StringComparison.OrdinalIgnoreCase) ||
        (!string.IsNullOrWhiteSpace(row.Nrc) &&
         !string.Equals(staff.Nrc?.Trim(), row.Nrc.Trim(), StringComparison.OrdinalIgnoreCase)) ||
        (row.DateOfBirth.HasValue && staff.DateOfBirth?.Date != row.DateOfBirth.Value.Date) ||
        (!string.IsNullOrWhiteSpace(row.CompanyEmail) &&
         !string.Equals(staff.CompanyEmail, CompanyEmailRules.Normalize(row.CompanyEmail), StringComparison.OrdinalIgnoreCase)) ||
        staff.JoinDate.Date != row.JoinDate!.Value.Date ||
        staff.TeamId != row.TeamId || staff.RoleId != row.RoleId;

    static int? FindEntityId(IEnumerable<(int Id, string Name)> entities, string value)
    {
        if (int.TryParse(value.Trim(), out var id) && entities.Any(x => x.Id == id)) return id;
        var normalized = NormalizeEntityName(value);
        return entities.FirstOrDefault(x => NormalizeEntityName(x.Name) == normalized) is var match && match.Id > 0 ? match.Id : null;
    }

    static string NormalizeEntityName(string? value) =>
        new((value ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    void ClearImport()
    {
        if (isLoadingFile || isSaving) return;
        importPreview = [];
        uploadedFileName = null;
        uploadError = null;
        showTemplateHelp = false;
    }

    async Task ImportAll()
    {
        if (isLoadingFile || isSaving || !await CheckManagePermissionAsync()) return;
        var readyRows = importPreview.Where(x => x.ImportStatus is "Ready" or "Update").ToList();
        if (readyRows.Count == 0)
        {
            Notify(NotificationSeverity.Warning, "Nothing to import", "There are no valid, non-duplicate rows.");
            return;
        }

        isSaving = true;
        try
        {
            var result = await RegistrationService.ImportAsync(readyRows.Select(ToRequest), TeamIds, RoleIds);
            Notify(NotificationSeverity.Success, "Import complete", $"{result.Created} created, {result.Updated} updated, {result.Skipped + SkippedCount} skipped, {result.Invalid + InvalidCount} invalid.");
            importPreview = [];
        }
        catch (UnauthorizedAccessException ex)
        {
            await CheckManagePermissionAsync();
            Notify(NotificationSeverity.Warning, "Access denied", ex.Message);
        }
        catch (Exception ex) { Notify(NotificationSeverity.Error, "Import failed", ex.Message); }
        finally { isSaving = false; }
    }

    StaffRegistrationRequest ToRequest(StaffViewModel item) => new(
        item.Name, item.EmployeeId, item.Nrc, item.CompanyEmail, item.DateOfBirth, item.JoinDate, item.TeamId ?? 0, item.RoleId ?? 0);

    static StaffViewModel NewModel() => new() { JoinDate = DateTime.Today };
    static string Normalize(string? value) => value?.Trim().ToUpperInvariant() ?? string.Empty;
    void Notify(NotificationSeverity severity, string summary, string detail) => NotificationService.Notify(new()
    { Severity = severity, Summary = summary, Detail = detail, Duration = 5000, Style = "--pl-smoky-message: 1" });

    static async Task<List<StaffViewModel>> ReadCsvAsync(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, true, leaveOpen: true);
        var records = new List<string[]>();
        while (await reader.ReadLineAsync() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line)) records.Add(ParseCsvLine(line).ToArray());
        }
        return MapRows(records);
    }

    static IEnumerable<string> ParseCsvLine(string line)
    {
        var value = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"' && quoted && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; }
            else if (ch == '"') quoted = !quoted;
            else if (ch == ',' && !quoted) { yield return value.ToString().Trim(); value.Clear(); }
            else value.Append(ch);
        }
        yield return value.ToString().Trim();
    }

    static List<StaffViewModel> ReadXlsx(Stream stream)
    {
        using var document = SpreadsheetDocument.Open(stream, false);
        var workbook = document.WorkbookPart ?? throw new InvalidDataException("The workbook is empty.");
        var sharedTable = workbook.SharedStringTablePart?.SharedStringTable;
        var shared = sharedTable?.Elements<SharedStringItem>().Select(x => x.InnerText).ToList() ?? [];
        var workbookDefinition = workbook.Workbook ?? throw new InvalidDataException("The workbook is empty.");
        var sheet = workbookDefinition.Sheets?.Elements<Sheet>().FirstOrDefault() ?? throw new InvalidDataException("The workbook has no worksheet.");
        var worksheet = workbook.GetPartById(sheet.Id!) as WorksheetPart ?? throw new InvalidDataException("The worksheet could not be read.");
        var records = worksheet.Worksheet.Descendants<Row>().Select(row => RowValues(row, shared)).ToList();
        return MapRows(records);
    }

    static string[] RowValues(Row row, IReadOnlyList<string> shared)
    {
        var values = new List<string>();
        foreach (var cell in row.Elements<Cell>())
        {
            var index = ColumnIndex(cell.CellReference?.Value);
            while (values.Count <= index) values.Add(string.Empty);
            values[index] = CellText(cell, shared);
        }
        return values.ToArray();
    }

    static int ColumnIndex(string? reference)
    {
        var index = 0;
        foreach (var ch in reference ?? string.Empty)
        {
            if (!char.IsLetter(ch)) break;
            index = index * 26 + char.ToUpperInvariant(ch) - 'A' + 1;
        }
        return Math.Max(0, index - 1);
    }

    static string CellText(Cell cell, IReadOnlyList<string> shared)
    {
        var raw = cell.CellValue?.InnerText ?? cell.InlineString?.InnerText ?? string.Empty;
        return cell.DataType?.Value == CellValues.SharedString && int.TryParse(raw, out var index) && index < shared.Count ? shared[index] : raw;
    }

    static List<StaffViewModel> MapRows(IReadOnlyList<string[]> records)
    {
        if (records.Count == 0)
            throw new ImportTemplateFormatException("The file is empty and does not contain the required header row.");

        var normalizedHeaders = records[0].Select(NormalizeHeader).ToList();
        var duplicateHeaders = normalizedHeaders.Where(x => x.Length > 0)
            .GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
        if (duplicateHeaders.Count > 0)
            throw new ImportTemplateFormatException("The header row contains duplicate columns. Use a fresh copy of the official template.");

        var missingHeaders = RequiredImportHeaders
            .Where(required => !normalizedHeaders.Contains(NormalizeHeader(required)))
            .ToList();
        if (missingHeaders.Count > 0)
            throw new ImportTemplateFormatException(
                $"Missing required column{(missingHeaders.Count == 1 ? "" : "s")}: {string.Join(", ", missingHeaders)}.");

        if (records.Count < 2 || !records.Skip(1).Any(row => row.Any(value => !string.IsNullOrWhiteSpace(value))))
            throw new InvalidDataException("The file uses the correct template but does not contain any employee rows.");

        var headers = normalizedHeaders.Select((name, index) => (name, index))
            .Where(x => x.name.Length > 0).ToDictionary(x => x.name, x => x.index);
        string Get(string[] row, params string[] names)
        {
            var match = names.FirstOrDefault(headers.ContainsKey);
            return match is not null && headers[match] < row.Length ? row[headers[match]].Trim() : string.Empty;
        }
        DateTime? Date(string value)
        {
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var date)) return date;
            return double.TryParse(value, CultureInfo.InvariantCulture, out var serial) ? DateTime.FromOADate(serial) : null;
        }

        return records.Skip(1).Where(x => x.Any(v => !string.IsNullOrWhiteSpace(v))).Select(row => new StaffViewModel
        {
            Name = Get(row, "name", "fullname"), EmployeeId = Get(row, "employeeid", "staffid"), CompanyEmail = Get(row, "companyemail", "email", "companymail"),
            Position = Get(row, "position", "role", "jobtitle"), Nrc = Get(row, "nrc", "nationalid"),
            DateOfBirth = Date(Get(row, "dob", "dateofbirth", "birthday")), Department = Get(row, "department"),
            TeamName = Get(row, "team", "teamname"), JoinDate = Date(Get(row, "joindate", "startdate"))
        }).ToList();
    }

    static string NormalizeHeader(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    sealed class ImportTemplateFormatException(string message) : Exception(message);
}
