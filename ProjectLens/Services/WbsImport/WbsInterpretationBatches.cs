namespace ProjectLens.Services.WbsImport;

public static class WbsInterpretationBatches
{
    // Keep repeated headings with small data bands for layouts that need model interpretation.
    public static IEnumerable<List<WorkbookSheet>> Create(IEnumerable<WorkbookSheet> sheets)
    {
        foreach (var sheet in sheets)
        {
            var headingRows = sheet.Cells.Where(c => WbsStandardColumns.FieldForHeader(c.Text) is not null)
                .Select(c => WbsStructuredReader.Row(c.Address)).ToHashSet();
            var mergedAnchors = sheet.MergedRanges.Select(r => r.Replace("$", "").Split(':')[0]).ToHashSet();
            var headings = sheet.Cells.Where(c => headingRows.Contains(WbsStructuredReader.Row(c.Address)) || mergedAnchors.Contains(c.Address)).ToList();
            if (headings.Count > 4000) throw new ArgumentException($"{sheet.Sheet}: too many heading cells to interpret safely. Split this sheet into separate tables.");
            foreach (var band in sheet.Cells.Where(c => !headingRows.Contains(WbsStructuredReader.Row(c.Address)))
                .GroupBy(c => WbsStructuredReader.Row(c.Address)).OrderBy(g => g.Key).Chunk(10))
            {
                var data = band.SelectMany(g => g).ToList();
                if (data.Count > 4000) throw new ArgumentException($"{sheet.Sheet}: this table is too wide to interpret safely. Split it into separate tables.");
                yield return [sheet with { Cells = headings.Concat(data).DistinctBy(c => c.Address).OrderBy(c => WbsStructuredReader.Row(c.Address)).ToList(),
                    DataRows = band.Select(g => g.Key).ToList() }];
            }
        }
    }
}
