using System.Globalization;
using ClosedXML.Excel;
using ProjectLens.Domain.Enums;
using ProjectLens.Shared.Constants;
using ProjectLens.Shared.DTOs;

namespace ProjectLens.Services;

// Callers choose the rows and phase definitions; workbook formatting is shared.
public static class WBSExcelExporter
{
    private sealed record ExportColumn(GridColumn Column, string? CustomDataType);
    private sealed record ExportPhase(int Id, string Name, List<ExportColumn> Columns, int FirstColumn);

    public static MemoryStream CreateWorkbook(WBSGridDataDTO data, string projectName, bool preserveRowOrder = false)
    {
        var phases = new List<ExportPhase>();
        var nextColumn = 3; // No. and the task name are shared across phases.
        foreach (var phase in data.Phases)
        {
            if (phase.ProjectPhaseId is not int id || id <= 0 || phases.Any(p => p.Id == id))
                throw new InvalidOperationException("The project phase definitions are invalid. Refresh and try exporting again.");
            var columns = WBSDefaults.WBSColumns
                .Where(c => c.Visible && c.Col_Mode == GridColumnMode.Default && c.Col_Type != GridColumnType.Image &&
                    c.Property != nameof(WBSTaskDetailDTO.TaskName))
                .Select(c => c.Clone()).ToList();
            var fields = phase.CustomColumns.Where(f => f.ShowInGrid)
                .OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id).ToList();
            var fieldTypes = fields.ToDictionary(f => f.Id, f => f.DataType);
            WBSDefaults.AddCustomColumns(fields, columns);
            var exportColumns = columns.Where(c => c.Visible)
                .Select(c => new ExportColumn(c, c.CustomFieldId is int fieldId ? fieldTypes[fieldId] : null)).ToList();
            phases.Add(new(id, string.IsNullOrWhiteSpace(phase.Name) ? $"Phase {id}" : phase.Name, exportColumns, nextColumn));
            nextColumn += exportColumns.Count;
        }

        var lastColumn = nextColumn - 1;
        if (lastColumn > 16_384 || data.Rows.Count > 1_048_574)
            throw new InvalidOperationException("The project is too large for a single Excel worksheet.");

        using var workbook = new XLWorkbook();
        workbook.Properties.Title = projectName + " - WBS";
        var sheet = workbook.Worksheets.Add("Tasks");
        sheet.Style.Font.FontName = "Calibri";
        sheet.Style.Font.FontSize = 11;
        sheet.ShowGridLines = false;
        sheet.Range(1, 1, 2, 1).Merge().Value = "No.";
        sheet.Range(1, 2, 2, 2).Merge().Value = "Task name";
        sheet.Column(1).Width = 7;
        sheet.Column(2).Width = 32;

        foreach (var phase in phases)
        {
            if (phase.Columns.Count == 0) continue;
            sheet.Range(1, phase.FirstColumn, 1, phase.FirstColumn + phase.Columns.Count - 1).Merge().Value = phase.Name;
            for (var i = 0; i < phase.Columns.Count; i++)
            {
                var exportColumn = phase.Columns[i];
                var column = exportColumn.Column;
                sheet.Cell(2, phase.FirstColumn + i).Value = column.Title;
                sheet.Column(phase.FirstColumn + i).Width = column.Property switch
                {
                    nameof(WBSTaskDetailDTO.Remark) => 40,
                    nameof(WBSTaskDetailDTO.AssigneeName) or nameof(WBSTaskDetailDTO.InternalReviewerName) => 24,
                    _ => column.IsDate || exportColumn.CustomDataType?.Equals("DateTime", StringComparison.OrdinalIgnoreCase) == true ? 20 : 18
                };
            }
        }

        var header = sheet.Range(1, 1, 2, lastColumn);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.FromHtml("#28333B");
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        header.Style.Alignment.WrapText = true;
        sheet.Range(1, 1, 1, lastColumn).Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F1ED");
        sheet.Range(2, 1, 2, lastColumn).Style.Fill.BackgroundColor = XLColor.FromHtml("#F4F8F6");
        sheet.Row(1).Height = 28;
        sheet.Row(2).Height = 32;

        var rowNumber = 3;
        // Full exports retain their stable task-ID order; filtered exports keep the grid order.
        IEnumerable<WBSGridRowDTO> orderedRows = preserveRowOrder ? data.Rows : data.Rows.OrderBy(row => row.TaskId);
        foreach (var task in orderedRows)
        {
            var taskPhases = task.Phases.Where(p => p.ProjectPhaseId.HasValue)
                .ToDictionary(p => p.ProjectPhaseId!.Value);
            sheet.Cell(rowNumber, 1).Value = rowNumber - 2;
            WriteValue(sheet.Cell(rowNumber, 2), task.Phases.FirstOrDefault(p => p.HasTaskDetail && !string.IsNullOrEmpty(p.TaskName))?.TaskName);
            foreach (var phase in phases)
            {
                if (!taskPhases.TryGetValue(phase.Id, out var detail) || !detail.HasTaskDetail) continue;
                var customValues = (detail.CustomColumns ?? []).ToDictionary(f => f.Id, f => f.Value);
                for (var i = 0; i < phase.Columns.Count; i++)
                {
                    var column = phase.Columns[i];
                    var cell = sheet.Cell(rowNumber, phase.FirstColumn + i);
                    if (column.Column.CustomFieldId is int fieldId)
                        WriteCustomValue(cell, column.CustomDataType!, customValues.GetValueOrDefault(fieldId));
                    else if (column.Column.Property == nameof(WBSTaskDetailDTO.TaskStatus))
                        WriteValue(cell, StatusName(detail.TaskStatus));
                    else
                        WriteValue(cell, column.Column.Selector(detail));
                }
            }
            rowNumber++;
        }

        var used = sheet.Range(1, 1, Math.Max(2, rowNumber - 1), lastColumn);
        used.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        used.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        used.Style.Border.InsideBorderColor = XLColor.FromHtml("#D5DEE3");
        used.Style.Border.OutsideBorderColor = XLColor.FromHtml("#D5DEE3");
        sheet.SheetView.Freeze(2, 2);

        var stream = new MemoryStream();
        try
        {
            workbook.SaveAs(stream);
            stream.Position = 0;
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    public static string FileName(string projectName, int projectId, DateTime timestamp, bool filtered = false)
    {
        var name = string.Concat(projectName.Select(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(name)) name = $"Project_{projectId}";
        if (name.Length > 80) name = name[..80];
        return $"{name}_WBS_{(filtered ? "Filtered_" : "")}{timestamp:yyyyMMdd_HHmmss}.xlsx";
    }

    private static string? StatusName(byte? status) => status switch
    {
        null => null,
        WBSDefaults.TASK_STATUS_NOT_STARTED => "Not started",
        WBSDefaults.TASK_STATUS_IN_PROGRESS => "In progress",
        WBSDefaults.TASK_STATUS_COMPLETED => "Completed",
        WBSDefaults.TASK_STATUS_ON_HOLD => "On hold",
        WBSDefaults.TASK_STATUS_CANCELLED => "Cancelled",
        _ => $"Unknown ({status})"
    };

    private static void WriteCustomValue(IXLCell cell, string dataType, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        switch (dataType.Trim().ToLowerInvariant())
        {
            case "integer": case "int":
                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
                { WriteValue(cell, integer); return; }
                break;
            case "decimal":
                if (decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    // Excel numbers have 15 significant digits. Keep greater
                    // precision as text so a saved custom value is not lost.
                    if (decimal.TryParse(((double)number).ToString("G15", CultureInfo.InvariantCulture),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out var rounded) && rounded == number)
                        WriteValue(cell, number);
                    else WriteValue(cell, value);
                    return;
                }
                break;
            case "double": case "float":
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) && double.IsFinite(real))
                { WriteValue(cell, real); return; }
                break;
            case "datetime":
                if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
                { WriteValue(cell, date); cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm"; return; }
                break;
        }
        // Preserve invalid legacy values as text rather than dropping them.
        WriteValue(cell, value);
    }

    private static void WriteValue(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null: return;
            case DateTime date:
                // Excel cannot represent dates before 1900 as ordinary dates.
                if (date.Year < 1900) { cell.Value = date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); return; }
                cell.Value = date;
                cell.Style.DateFormat.Format = "yyyy-mm-dd";
                break;
            case int integer: cell.Value = integer; break;
            case decimal number: cell.Value = number; cell.Style.NumberFormat.Format = "0.###############"; break;
            case double number: cell.Value = number; cell.Style.NumberFormat.Format = "0.###############"; break;
            // Value writes text literally, including strings beginning with '='.
            default: cell.Value = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty; break;
        }
    }
}
