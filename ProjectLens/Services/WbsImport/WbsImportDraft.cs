namespace ProjectLens.Services.WbsImport;

public sealed class WbsImportDraft
{
    public string ProjectName { get; set; } = "";
    public int TeamId { get; set; }
    public List<WbsImportRow> Rows { get; set; } = [];
    public Dictionary<string, int> Phases { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int?> Members { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, ImportColumn> Columns { get; set; } = new(StringComparer.Ordinal);
    public List<string> Warnings { get; set; } = [];
    public List<ImportReadIssue> ReadIssues { get; set; } = [];
    public List<string> SkippedItems { get; set; } = [];
    public List<ImportExclusion> Exclusions { get; set; } = [];
    public bool PhasesConfirmed { get; set; }
    public bool MembersConfirmed { get; set; }
    public bool StandardColumnsConfirmed { get; set; }
    public List<ImportStandardLayout> StandardLayouts { get; set; } = [];
    public int? CreatedProjectId { get; set; }
}

public sealed class WbsImportFile
{
    public required string Name { get; init; }
    public required byte[] Bytes { get; init; }
    public string Description { get; set; } = "";
}

public sealed class ImportColumn
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "Text";
    public bool Include { get; set; } = true;
}

public sealed class WbsImportRow
{
    public string Source { get; set; } = "";
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Phase { get; set; } = "";
    public string Assignee { get; set; } = "";
    public string Reviewer { get; set; } = "";
    public DateTime? PlannedStart { get; set; }
    public DateTime? PlannedEnd { get; set; }
    public DateTime? ActualStart { get; set; }
    public DateTime? ActualEnd { get; set; }
    public decimal? Hours { get; set; }
    public decimal? ActualHours { get; set; }
    public string? HourRoundingNote { get; set; }
    public string? HourUnitsNote { get; set; }
    public byte Status { get; set; }
    public bool StatusSuggestedFromDates { get; set; }
    public string Remark { get; set; } = "";
    public bool Include { get; set; } = true;
    public Dictionary<string, string> Custom { get; set; } = [];
    public Dictionary<string, string> CustomCells { get; set; } = [];
    public Dictionary<string, string> StandardCells { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public WorkbookSheet? SourceSheet { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string SourceAddress { get; set; } = "";
}

public sealed record ImportChoice(int Id, string Name);
public sealed record ImportStandardLayout(WbsImportRow Sample, List<WbsImportRow> Rows);
public sealed record ImportExclusion(string File, string Sheet, string Scope, string? Phase, string Name, string Reason);
public sealed record WorkbookCell(string Address, string Text, string? Date, string Formula, string Color, int Indent,
    string? Number = null, bool Date1904 = false, string? Issue = null);
public sealed record WorkbookSheet(string File, string Sheet, List<string> MergedRanges, List<WorkbookCell> Cells,
    List<int>? DataRows = null, bool HasHiddenColumns = false)
{
    public List<string> SkippedItems { get; } = [];
    public List<ImportExclusion> Exclusions { get; } = [];
}
