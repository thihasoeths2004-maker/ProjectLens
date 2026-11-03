using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace ProjectLens.Services;

public static class StaffImportTemplateBuilder
{
    private const string ImportSheetName = "Staff Import";
    private const string LookupSheetName = "_Lookup Lists";

    public static byte[] Build(
        Stream template,
        IReadOnlyList<string> positions,
        IReadOnlyList<string> departments,
        IReadOnlyList<string> teams)
    {
        using var output = new MemoryStream();
        template.CopyTo(output);
        output.Position = 0;

        using (var document = SpreadsheetDocument.Open(output, true))
        {
            var workbookPart = document.WorkbookPart
                ?? throw new InvalidDataException("The staff import template has no workbook.");
            var workbook = workbookPart.Workbook
                ?? throw new InvalidDataException("The staff import template has no workbook content.");
            var sheets = workbook.Sheets
                ?? throw new InvalidDataException("The staff import template has no worksheets.");

            RemoveExistingLookupSheet(workbookPart, sheets);

            var lookupPart = workbookPart.AddNewPart<WorksheetPart>();
            lookupPart.Worksheet = CreateLookupWorksheet(positions, departments, teams);

            var lookupSheet = new Sheet
            {
                Id = workbookPart.GetIdOfPart(lookupPart),
                SheetId = sheets.Elements<Sheet>().Select(x => x.SheetId?.Value ?? 0).DefaultIfEmpty().Max() + 1,
                Name = LookupSheetName,
                State = SheetStateValues.VeryHidden
            };
            sheets.Append(lookupSheet);

            ReplaceDefinedNames(workbook, positions.Count, departments.Count, teams.Count);
            ReplaceDataValidations(workbookPart, sheets);

            lookupPart.Worksheet.Save();
            workbook.Save();
        }

        return output.ToArray();
    }

    private static Worksheet CreateLookupWorksheet(
        IReadOnlyList<string> positions,
        IReadOnlyList<string> departments,
        IReadOnlyList<string> teams)
    {
        var sheetData = new SheetData();
        var rowCount = Math.Max(Math.Max(positions.Count, departments.Count), teams.Count) + 1;

        for (var rowNumber = 1; rowNumber <= rowCount; rowNumber++)
        {
            var row = new Row { RowIndex = (uint)rowNumber };
            row.Append(
                CreateTextCell($"A{rowNumber}", rowNumber == 1 ? "Positions" : ValueAt(positions, rowNumber - 2)),
                CreateTextCell($"B{rowNumber}", rowNumber == 1 ? "Departments" : ValueAt(departments, rowNumber - 2)),
                CreateTextCell($"C{rowNumber}", rowNumber == 1 ? "Teams" : ValueAt(teams, rowNumber - 2)));
            sheetData.Append(row);
        }

        return new Worksheet(sheetData);
    }

    private static Cell CreateTextCell(string reference, string? value) => new()
    {
        CellReference = reference,
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(value ?? string.Empty))
    };

    private static string? ValueAt(IReadOnlyList<string> values, int index) =>
        index >= 0 && index < values.Count ? values[index] : null;

    private static void ReplaceDefinedNames(
        Workbook workbook,
        int positionCount,
        int departmentCount,
        int teamCount)
    {
        var definedNames = workbook.DefinedNames;
        if (definedNames is null)
        {
            definedNames = new DefinedNames();
            var calculationProperties = workbook.Elements<CalculationProperties>().FirstOrDefault();
            if (calculationProperties is null)
            {
                workbook.Append(definedNames);
            }
            else
            {
                workbook.InsertBefore(definedNames, calculationProperties);
            }
        }
        foreach (var name in new[] { "PositionList", "DepartmentList", "TeamList" })
        {
            definedNames.Elements<DefinedName>()
                .Where(x => string.Equals(x.Name?.Value, name, StringComparison.Ordinal))
                .ToList()
                .ForEach(x => x.Remove());
        }

        definedNames.Append(
            CreateDefinedName("PositionList", "A", positionCount),
            CreateDefinedName("DepartmentList", "B", departmentCount),
            CreateDefinedName("TeamList", "C", teamCount));
    }

    private static DefinedName CreateDefinedName(string name, string column, int valueCount)
    {
        var lastRow = Math.Max(2, valueCount + 1);
        return new DefinedName
        {
            Name = name,
            Text = $"'{LookupSheetName}'!${column}$2:${column}${lastRow}"
        };
    }

    private static void ReplaceDataValidations(WorkbookPart workbookPart, Sheets sheets)
    {
        var importSheet = sheets.Elements<Sheet>()
            .FirstOrDefault(x => string.Equals(x.Name?.Value, ImportSheetName, StringComparison.Ordinal))
            ?? throw new InvalidDataException($"The template does not contain the '{ImportSheetName}' worksheet.");
        var importPart = (WorksheetPart)workbookPart.GetPartById(importSheet.Id!.Value!);
        var worksheet = importPart.Worksheet
            ?? throw new InvalidDataException($"The '{ImportSheetName}' worksheet has no content.");

        EnsureCompanyEmailColumn(importPart, worksheet);
        worksheet.Elements<DataValidations>().ToList().ForEach(x => x.Remove());

        var validations = new DataValidations { Count = 3 };
        validations.Append(
            CreateListValidation("C2:C200", "PositionList"),
            CreateListValidation("F2:F200", "DepartmentList"),
            CreateListValidation("G2:G200", "TeamList"));

        var pageMargins = worksheet.Elements<PageMargins>().FirstOrDefault();
        if (pageMargins is null)
        {
            worksheet.Append(validations);
        }
        else
        {
            worksheet.InsertBefore(validations, pageMargins);
        }

        worksheet.Save();
    }

    private static void EnsureCompanyEmailColumn(WorksheetPart importPart, Worksheet worksheet)
    {
        var dimension = worksheet.GetFirstChild<SheetDimension>();
        if (dimension is not null) dimension.Reference = "A1:I200";

        var columns = worksheet.GetFirstChild<Columns>();
        if (columns is null)
        {
            columns = new Columns();
            worksheet.InsertAt(columns, 0);
        }

        if (!columns.Elements<Column>().Any(column => column.Min?.Value == 9 && column.Max?.Value == 9))
            columns.Append(new Column { Min = 9, Max = 9, Width = 30, CustomWidth = true });

        var sheetData = worksheet.GetFirstChild<SheetData>();
        var header = sheetData?.Elements<Row>().FirstOrDefault(row => row.RowIndex?.Value == 1);
        if (header is not null && !header.Elements<Cell>().Any(cell => cell.CellReference?.Value == "I1"))
        {
            var style = header.Elements<Cell>().FirstOrDefault(cell => cell.CellReference?.Value == "H1")?.StyleIndex;
            var emailCell = CreateTextCell("I1", "CompanyEmail");
            if (style is not null) emailCell.StyleIndex = style;
            header.Append(emailCell);
        }

        foreach (var tablePart in importPart.TableDefinitionParts)
        {
            if (tablePart.Table is { } table)
            {
                table.Reference = "A1:I200";
                table.Save();
            }
        }
    }

    private static DataValidation CreateListValidation(string range, string definedName) => new()
    {
        Type = DataValidationValues.List,
        AllowBlank = true,
        ShowInputMessage = true,
        ShowErrorMessage = true,
        SequenceOfReferences = new ListValue<StringValue> { InnerText = range },
        Formula1 = new Formula1(definedName)
    };

    private static void RemoveExistingLookupSheet(WorkbookPart workbookPart, Sheets sheets)
    {
        var existing = sheets.Elements<Sheet>()
            .FirstOrDefault(x => string.Equals(x.Name?.Value, LookupSheetName, StringComparison.Ordinal));
        if (existing is null) return;

        var part = workbookPart.GetPartById(existing.Id!.Value!);
        existing.Remove();
        workbookPart.DeletePart(part);
    }
}
