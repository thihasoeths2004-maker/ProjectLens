using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace ProjectLens.Services.WbsImport;

internal sealed record WorkbookFormulaCache(bool Date1904, HashSet<(string Sheet, string Cell)> Missing)
{
    internal static WorkbookFormulaCache Read(ZipArchive zip)
    {
        XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace package = "http://schemas.openxmlformats.org/package/2006/relationships";
        XDocument Load(ZipArchiveEntry entry)
        {
            using var input = entry.Open();
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader);
        }
        var book = Load(zip.GetEntry("xl/workbook.xml") ?? throw new ArgumentException("Workbook metadata is missing."));
        var links = Load(zip.GetEntry("xl/_rels/workbook.xml.rels") ?? throw new ArgumentException("Workbook relationships are missing."));
        var paths = links.Descendants(package + "Relationship").Where(r => (string?)r.Attribute("TargetMode") != "External")
            .ToDictionary(r => (string)r.Attribute("Id")!, r => new Uri(new Uri("https://workbook.local/xl/"), (string)r.Attribute("Target")!).AbsolutePath.TrimStart('/'));
        var missing = new HashSet<(string, string)>();
        foreach (var sheet in book.Descendants(main + "sheet"))
        {
            if (!paths.TryGetValue((string?)sheet.Attribute(rel + "id") ?? "", out var path) || zip.GetEntry(path) is not { } entry) continue;
            foreach (var cell in Load(entry).Descendants(main + "c").Where(c => c.Element(main + "f") is not null && c.Element(main + "v") is null))
                missing.Add(((string)sheet.Attribute("name")!, (string)cell.Attribute("r")!));
        }
        var epoch = (string?)book.Root?.Element(main + "workbookPr")?.Attribute("date1904");
        return new(epoch is "1" or "true", missing);
    }
}
