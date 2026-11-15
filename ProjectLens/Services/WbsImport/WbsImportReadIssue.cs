namespace ProjectLens.Services.WbsImport;

// Source-reading notes are informational; they never block confirmation or saving.
public sealed record ImportReadIssue(WbsImportRow? Row, string Field, string Message, string? Address = null)
{
    public string Location => Row is null ? "Workbook" : Row.SourceSheet is { } sheet
        ? $"{sheet.File} / {sheet.Sheet}!{(string.IsNullOrWhiteSpace(Address) ? Row.SourceAddress : Address)}"
        : Row.Source;
    public string Description => $"{Location}{(Row is null ? "" : $" · {Row.Name} · {Row.Phase}")} · {Field}: {Message}";
}
