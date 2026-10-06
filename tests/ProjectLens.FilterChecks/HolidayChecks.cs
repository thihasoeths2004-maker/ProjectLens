using System.Globalization;
using System.IO.Compression;
using System.Security.Claims;
using System.Xml.Linq;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using ProjectLens.Application.Interfaces.Repositories;
using ProjectLens.Services;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

internal static class HolidayChecks
{
    public static void WriteBrowserFixtures()
    {
        var destination = Path.GetFullPath("artifacts/holiday-ui-fixtures");
        Directory.CreateDirectory(destination);
        File.WriteAllBytes(Path.Combine(destination, "Valid_Holidays.xlsx"), Workbook(sheet =>
        {
            sheet.Cell(2, 1).Value = "2026-01-01"; sheet.Cell(2, 2).Value = "New Year Holiday (updated)"; sheet.Cell(2, 3).Value = 1;
            sheet.Cell(2, 4).Value = "Myanmar public holiday; reviewed import";
            sheet.Cell(5, 1).Value = "2026-10-20"; sheet.Cell(5, 2).Value = "Test calendar exclusion"; sheet.Cell(5, 3).Value = 1;
        }));
        File.WriteAllBytes(Path.Combine(destination, "Invalid_Holidays.xlsx"), Workbook(sheet =>
        {
            sheet.Cell(3, 1).Value = "20/10/2026"; sheet.Cell(3, 2).Value = "Ambiguous date"; sheet.Cell(3, 3).Value = "yes";
        }));
        File.WriteAllBytes(Path.Combine(destination, "Holiday_Import_Template.xlsx"), HolidayExcel.Template());
        Console.WriteLine("Holiday browser fixtures written under artifacts/holiday-ui-fixtures.");
    }
    public static async Task RunAsync(Action<bool, string> check)
    {
        var exportEntries = new List<HolidayEntry>
        {
            new(2, new(2026, 12, 25), "=Holiday Unicode မြန်မာ", false, "+Safe text"),
            new(1, new(2026, 1, 1), "New Year", true, null)
        };
        var exportBytes = HolidayExcel.Export(exportEntries);
        using (var exported = new XLWorkbook(new MemoryStream(exportBytes)))
        {
            var sheet = exported.Worksheet("Holidays");
            check(sheet.LastRowUsed()!.RowNumber() == 3 && sheet.Cell(2, 1).GetDateTime() == exportEntries[0].Date &&
                sheet.Cell(3, 1).GetDateTime() == exportEntries[1].Date && sheet.Cell(2, 3).GetValue<int>() == 0 && sheet.Cell(3, 3).GetValue<int>() == 1,
                "Holiday Excel export preserves supplied sorting, native dates and numeric working-day flags");
            check(sheet.Cell(2, 2).GetString() == exportEntries[0].Name && !sheet.Cell(2, 2).HasFormula && !sheet.Cell(2, 4).HasFormula &&
                sheet.Cell(1, 1).GetString() == "Date" && sheet.Cell(1, 4).GetString() == "Description",
                "Holiday Excel export preserves Unicode and formula-like text with import-compatible headers");
        }
        check(HolidayExcel.Read(new MemoryStream(exportBytes)).Count == 2, "Exported holidays can be read by the existing Excel importer");
        var date = new DateTime(2026, 1, 1);
        HolidayImportRow Row(int number, DateTime? day = null, string name = "New Year") => new(number,
            (day ?? date).ToString("yyyy-MM-dd"), new(day ?? date, name, true, "Myanmar public holiday"), []);
        var normalized = HolidayRules.Normalize(new(date.AddHours(15), "  နှစ်သစ်ကူး  ", false, "   "));
        check(normalized.Date == date && normalized.Name == "နှစ်သစ်ကူး" && normalized.Description == null && normalized.IsNonWorkingDay == false, "Holiday normalization preserves Unicode and flag 0; trims and saves a whole date");
        check(HolidayRules.Validate(new(null, " ", null, null)).Count == 3, "Holiday date, name and flag are required");
        check(HolidayRules.Validate(new(date, new string('a', 201), true, new string('x', 1001))).Count == 2, "Holiday text limits apply to editor and import");
        var existing = new HolidayEntry(8, date.AddHours(11), "Original", true, null);
        var preview = HolidayRules.Preview([Row(2)], [existing], false);
        check(preview.Skipped == 1 && !preview.CanImport && preview.Rows[0].Original == existing, "Holiday import defaults to skipping an existing whole date, including legacy timestamps");
        var updates = HolidayRules.Preview([Row(2), Row(5, date.AddDays(1))], [existing], true);
        check(updates.Updated == 1 && updates.Created == 1 && updates.CanImport && updates.Rows[0].Original == existing, "Explicit holiday updates preserve the original snapshot for preview");
        var unchanged = HolidayRules.Preview([Row(2)], [existing with { Name = "New Year", Description = "Myanmar public holiday" }], true);
        check(unchanged.Skipped == 1 && !unchanged.CanImport, "Unchanged holiday values are skipped even in update mode");
        check(HolidayRules.Preview([Row(2), Row(9, date.AddHours(2))], [], false).Invalid == 2, "Every duplicate date in an Excel file is invalid");
        check(HolidayRules.Preview([Row(2)], [existing, existing with { Id = 9, Date = date }], true).Invalid == 1, "Legacy duplicate database dates block import");
        var invalid = HolidayRules.Preview([Row(2), new(3, "bad", new(null, "Bad date", true, null), ["Date error"])], [], false);
        check(invalid.Created == 1 && invalid.Invalid == 1 && !invalid.CanImport, "One invalid row blocks the entire holiday import");
        Expect<InvalidOperationException>(() => HolidayRules.Preview([], [], false), check, "Empty holiday batches are rejected");
        Expect<InvalidOperationException>(() => HolidayRules.Preview(Enumerable.Range(2, 5001).Select(n => Row(n, date.AddDays(n))).ToArray(), [], false), check, "Holiday batches above 5000 rows are rejected");
        Expect<InvalidOperationException>(() => HolidayRules.Preview([Row(2), Row(2, date.AddDays(1))], [], false), check, "Duplicate Excel row identifiers are rejected");
        Expect<InvalidOperationException>(() => HolidayRules.EnsurePreviewUnchanged(updates, HolidayRules.Preview([Row(2), Row(5, date.AddDays(1))], [existing with { Name = "Other editor" }], true)), check, "A changed holiday snapshot invalidates an import preview");
        Expect<InvalidOperationException>(() => HolidayRules.EnsurePreviewUnchanged(updates, HolidayRules.Preview([Row(2), Row(5, date.AddDays(1))], [existing, existing with { Id = 10, Date = date.AddDays(1) }], true)), check, "A newly inserted conflicting date invalidates an import preview");
        HolidayRules.EnsurePreviewUnchanged(updates, updates);
        check(true, "An unchanged validated import preview remains importable");

        var template = HolidayExcel.Template();
        using (var stream = new MemoryStream(template))
        using (var book = new XLWorkbook(stream))
        {
            var sheet = book.Worksheet("Holidays");
            check(sheet.Row(1).Cells(1, 4).Select(c => c.GetString()).SequenceEqual(["Date", "Name", "IsNonWorkingDay", "Description"]) &&
                sheet.LastRowUsed()!.RowNumber() == 1 && book.Worksheets.Count == 3, "Runtime holiday template has exact headers, an empty import sheet and separate guidance/example sheets");
            check(sheet.Cell(2, 3).GetDataValidation().MinValue == "\"1,0\"" && sheet.Cell(2, 1).Style.DateFormat.Format == "yyyy-mm-dd", "Holiday template supplies 1/0 dropdown and native date formatting");
        }
        Expect<InvalidDataException>(() => Read(template), check, "An untouched holiday template cannot accidentally import the sample");
        var workbook = Workbook(sheet =>
        {
            sheet.Cell(2, 1).Value = date; sheet.Cell(2, 2).Value = "  နှစ်သစ်ကူး  "; sheet.Cell(2, 3).Value = 1;
            sheet.Cell(7, 1).Value = "2026-04-13"; sheet.Cell(7, 2).Value = "Thingyan"; sheet.Cell(7, 3).Value = "0";
        });
        var parsed = Read(workbook);
        var parsedPreview = HolidayRules.Preview(parsed, [], false);
        check(parsed.Count == 2 && parsed[0].Values.Date == date && parsed[1].SheetRow == 7 && parsed[1].Values.IsNonWorkingDay == false && parsedPreview.CanImport, "Excel native/ISO dates, Unicode, text 0, and original row numbers are parsed correctly");
        foreach (var culture in new[] { "en-US", "en-GB", "my-MM" })
        {
            var old = CultureInfo.CurrentCulture;
            try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture); check(Read(workbook)[1].Values.Date == new DateTime(2026, 4, 13), "Holiday ISO dates are culture independent: " + culture); }
            finally { CultureInfo.CurrentCulture = old; }
        }
        check(Read(Workbook(s => { s.Cell(2, 1).Value = "01/02/2026"; s.Cell(2, 2).Value = "Ambiguous"; s.Cell(2, 3).Value = 1; }))[0].Values.Date == null, "Ambiguous date strings are rejected");
        check(Read(Workbook(s => { s.Cell(2, 1).Value = 60; s.Cell(2, 2).Value = "Fictitious date"; s.Cell(2, 3).Value = 1; }))[0].Values.Date == null, "Excel serial 60 (1900-02-29) is rejected");
        foreach (var (serial, expected) in new[] { (59, new DateTime(1900, 2, 28)), (61, new DateTime(1900, 3, 1)) })
            check(Read(Workbook(s => { s.Cell(2, 1).Value = serial; s.Cell(2, 2).Value = "Historic"; s.Cell(2, 3).Value = 1; }))[0].Values.Date == expected, "Excel 1900 date system maps serial " + serial);
        var date1904 = Workbook(s => { s.Cell(2, 1).Value = 0; s.Cell(2, 2).Value = "1904"; s.Cell(2, 3).Value = 1; });
        date1904 = EditPart(date1904, "xl/workbook.xml", xml =>
        {
            var ns = xml.Root!.Name.Namespace;
            var props = xml.Root.Element(ns + "workbookPr");
            if (props == null) { props = new XElement(ns + "workbookPr"); xml.Root.AddFirst(props); }
            props.SetAttributeValue("date1904", "1");
        });
        check(Read(date1904)[0].Values.Date == new DateTime(1904, 1, 1), "Excel 1904 date system is respected");
        foreach (var flag in new[] { "true", "yes", "2", "", "1.0" })
            check(Read(Workbook(s => { s.Cell(2, 1).Value = "2026-01-01"; s.Cell(2, 2).Value = "Flag"; s.Cell(2, 3).Value = flag; }))[0].Values.IsNonWorkingDay == null, "Unsupported text flag is invalid: '" + flag + "'");
        check(Read(Workbook(s => { s.Cell(2, 1).Value = date; s.Cell(2, 2).Value = "Flag"; s.Cell(2, 3).Value = true; }))[0].Values.IsNonWorkingDay == null, "Excel Boolean cells are not silently accepted as numeric flags");
        var formulas = Read(Workbook(s => { s.Cell(2, 1).FormulaA1 = "DATE(2026,1,1)"; s.Cell(2, 2).Value = "Formula"; s.Cell(2, 3).FormulaA1 = "1"; }));
        check(formulas[0].Errors.Count(e => e.Contains("formulas")) == 2 && !HolidayRules.Preview(formulas, [], false).CanImport, "Date and flag formulas are rejected without evaluation");
        Expect<InvalidDataException>(() => Read(Workbook(s => { s.Cell(1, 1).Value = "Wrong"; })), check, "Incorrect Excel headers are rejected");
        Expect<InvalidDataException>(() => Read(Workbook(s => { s.Cell(2, 5).Value = "Extra"; })), check, "Nonblank unsupported columns are rejected");
        Expect<InvalidDataException>(() => Read([1, 2, 3]), check, "Corrupt/non-XLSX files are rejected");
        Expect<InvalidDataException>(() => Read(new byte[HolidayRules.MaxFileSize + 1]), check, "Oversized holiday files are rejected before decompression");
        var macro = AddPart(workbook, "xl/vbaProject.bin", [1]);
        Expect<InvalidDataException>(() => Read(macro), check, "Workbook macros are rejected");
        var external = AddPart(workbook, "xl/externalLinks/externalLink1.xml", [1]);
        Expect<InvalidDataException>(() => Read(external), check, "Workbook external links are rejected");
        var reportPreview = HolidayRules.Preview([new(12, "bad", new(null, "=1+1", null, "=NOW()"), ["Date error"])], [], false);
        using (var report = new XLWorkbook(new MemoryStream(HolidayExcel.ErrorReport(reportPreview))))
            check(report.Worksheet(1).Cell(2, 1).GetValue<int>() == 12 && report.Worksheet(1).Cell(2, 3).GetString() == "=1+1" && !report.Worksheet(1).Cell(2, 3).HasFormula, "Holiday error report retains row numbers and user text without creating formulas");

        using var provider = new ServiceCollection().AddLogging().AddAuthorization(o => o.AddPolicy("AdminOnly", p => p.RequireRole("Administrator"))).BuildServiceProvider();
        foreach (var role in new[] { "Developer", "Administrator" })
        {
            var repository = new CountingRepository();
            var service = new HolidayConfigurationService(repository, new TestAuthentication(role), provider.GetRequiredService<IAuthorizationService>());
            Func<Task>[] calls = [async () => await service.GetAllAsync(), async () => await service.SaveAsync(new(date, "Test", true, null), null),
                () => service.DeleteAsync(existing), async () => await service.PreviewAsync([Row(2)], false), async () => await service.ImportAsync(updates)];
            var rejected = 0;
            foreach (var call in calls) { try { await call(); } catch (UnauthorizedAccessException) { rejected++; } }
            check(role == "Administrator" ? repository.Calls == 5 && rejected == 0 : repository.Calls == 0 && rejected == 5,
                "Holiday operation authorization covers list, save, delete, preview and import: " + role);
        }
        await HolidayRenderChecks.RunAsync(check);
    }

    internal static byte[] Workbook(Action<IXLWorksheet> fill)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Holidays");
        var headers = new[] { "Date", "Name", "IsNonWorkingDay", "Description" };
        for (var i = 0; i < 4; i++) sheet.Cell(1, i + 1).Value = headers[i];
        fill(sheet);
        using var output = new MemoryStream(); book.SaveAs(output); return output.ToArray();
    }
    private static IReadOnlyList<HolidayImportRow> Read(byte[] data) { using var stream = new MemoryStream(data); return HolidayExcel.Read(stream); }
    private static void Expect<T>(Action action, Action<bool, string> check, string message) where T : Exception
    { try { action(); check(false, message); } catch (T) { check(true, message); } }
    private static byte[] EditPart(byte[] data, string name, Action<XDocument> edit)
    {
        using var output = new MemoryStream(); output.Write(data);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        {
            var part = zip.GetEntry(name)!;
            XDocument xml; using (var input = part.Open()) xml = XDocument.Load(input);
            edit(xml); part.Delete(); using var target = zip.CreateEntry(name).Open(); xml.Save(target);
        }
        return output.ToArray();
    }
    private static byte[] AddPart(byte[] data, string name, byte[] contents)
    {
        using var output = new MemoryStream(); output.Write(data);
        using (var zip = new ZipArchive(output, ZipArchiveMode.Update, true))
        { using var part = zip.CreateEntry(name).Open(); part.Write(contents); }
        return output.ToArray();
    }
    private sealed class TestAuthentication(string role) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(
            new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Role, role)], "Test"))));
    }
    private sealed class CountingRepository : IHolidayRepository
    {
        public int Calls;
        public Task<List<HolidayEntry>> GetHolidaysAsync() { Calls++; return Task.FromResult(new List<HolidayEntry>()); }
        public Task<List<HolidayEntry>> GetHolidaysForDatesAsync(IEnumerable<DateTime> dates) { Calls++; return Task.FromResult(new List<HolidayEntry>()); }
        public Task<HolidayEntry> SaveHolidayAsync(HolidayValues values, HolidayEntry? original) { Calls++; return Task.FromResult(new HolidayEntry(1, values.Date!.Value, values.Name!, values.IsNonWorkingDay!.Value, values.Description)); }
        public Task DeleteHolidayAsync(HolidayEntry original) { Calls++; return Task.CompletedTask; }
        public Task<HolidayImportResult> ImportHolidaysAsync(HolidayImportPreview preview) { Calls++; return Task.FromResult(new HolidayImportResult(preview.Created, preview.Updated, preview.Skipped)); }
    }
}
