using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace IntoChat.OS.Modules.ArtCraft;

internal static class GridCraftXlsxCodec
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static void Load(GridWorkbook wb, string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var sharedStrings = ReadSharedStrings(zip);
        var wbEntry = zip.GetEntry("xl/workbook.xml");
        if (wbEntry is null) { return; }
        using var wbStream = wbEntry.Open();
        var wbDoc = XDocument.Load(wbStream);
        var idx = 1;
        foreach (var sheetEl in wbDoc.Descendants(MainNs + "sheet"))
        {
            var name = sheetEl.Attribute("name")?.Value ?? $"Sheet{idx}";
            var sheet = new GridSheet(name);
            var wsEntry = zip.GetEntry($"xl/worksheets/sheet{idx}.xml");
            if (wsEntry is not null) { ReadWorksheet(wsEntry, sheet, sharedStrings); }
            wb.Sheets.Add(sheet);
            idx++;
        }
    }

    public static void Save(GridWorkbook wb, string outputPath)
    {
        if (File.Exists(outputPath)) { File.Delete(outputPath); }
        using var zip = ZipFile.Open(outputPath, ZipArchiveMode.Create);
        WriteXml(zip, "[Content_Types].xml", BuildContentTypes(wb));
        WriteXml(zip, "_rels/.rels", new XDocument(new XElement(PkgRelNs + "Relationships",
            new XElement(PkgRelNs + "Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"), new XAttribute("Target", "xl/workbook.xml")))));
        WriteXml(zip, "xl/workbook.xml", BuildWorkbookXml(wb));
        WriteXml(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(wb));
        for (var i = 0; i < wb.Sheets.Count; i++) { WriteXml(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildWorksheetXml(wb.Sheets[i])); }
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null) { return list; }
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        foreach (var si in doc.Descendants(MainNs + "si"))
        {
            list.Add(string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value)));
        }
        return list;
    }

    private static void ReadWorksheet(ZipArchiveEntry entry, GridSheet sheet, List<string> sharedStrings)
    {
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        foreach (var cEl in doc.Descendants(MainNs + "c"))
        {
            var cellRef = cEl.Attribute("r")?.Value;
            if (string.IsNullOrWhiteSpace(cellRef)) { continue; }
            var type = cEl.Attribute("t")?.Value;
            var formula = cEl.Element(MainNs + "f")?.Value;
            var rawVal = cEl.Element(MainNs + "v")?.Value ?? cEl.Element(MainNs + "is")?.Element(MainNs + "t")?.Value;
            if (string.Equals(type, "s", StringComparison.Ordinal) && int.TryParse(rawVal, out var idx) && idx >= 0 && idx < sharedStrings.Count)
            {
                rawVal = sharedStrings[idx];
            }
            var isNum = string.IsNullOrEmpty(type) && double.TryParse(rawVal, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
            sheet.Cells[GridSheet.NormalizeRef(cellRef)] = new GridCell { RawValue = rawVal, Formula = formula, IsNumber = isNum };
        }
    }

    private static XDocument BuildContentTypes(GridWorkbook wb)
    {
        var root = new XElement(CtNs + "Types",
            new XElement(CtNs + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(CtNs + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            new XElement(CtNs + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")));
        for (var i = 0; i < wb.Sheets.Count; i++)
        {
            root.Add(new XElement(CtNs + "Override", new XAttribute("PartName", $"/xl/worksheets/sheet{i + 1}.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
        }
        return new XDocument(root);
    }

    private static XDocument BuildWorkbookXml(GridWorkbook wb)
    {
        var sheetsEl = new XElement(MainNs + "sheets");
        for (var i = 0; i < wb.Sheets.Count; i++)
        {
            sheetsEl.Add(new XElement(MainNs + "sheet", new XAttribute("name", wb.Sheets[i].Name), new XAttribute("sheetId", i + 1), new XAttribute(RelNs + "id", $"rId{i + 1}")));
        }
        return new XDocument(new XElement(MainNs + "workbook", new XAttribute(XNamespace.Xmlns + "r", RelNs), sheetsEl));
    }

    private static XDocument BuildWorkbookRelsXml(GridWorkbook wb)
    {
        var rels = new XElement(PkgRelNs + "Relationships");
        for (var i = 0; i < wb.Sheets.Count; i++)
        {
            rels.Add(new XElement(PkgRelNs + "Relationship", new XAttribute("Id", $"rId{i + 1}"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"), new XAttribute("Target", $"worksheets/sheet{i + 1}.xml")));
        }
        return new XDocument(rels);
    }

    private static XDocument BuildWorksheetXml(GridSheet sheet)
    {
        var sheetData = new XElement(MainNs + "sheetData");
        var byRow = new SortedDictionary<int, List<(int Col, string Ref, GridCell Cell)>>();
        foreach (var (cellRef, cell) in sheet.Cells)
        {
            if (!GridSheet.TryParseRef(cellRef, out var col, out var row)) { continue; }
            if (!byRow.TryGetValue(row, out var list)) { list = []; byRow[row] = list; }
            list.Add((col, cellRef, cell));
        }
        foreach (var (rowIdx, cells) in byRow)
        {
            var rowEl = new XElement(MainNs + "row", new XAttribute("r", rowIdx));
            foreach (var (_, cellRef, cell) in cells.OrderBy(static x => x.Col))
            {
                var evaluated = GridCraftFormulaEvaluator.EvaluateCell(sheet, cellRef);
                var isNum = double.TryParse(evaluated, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
                var cEl = new XElement(MainNs + "c", new XAttribute("r", cellRef));
                if (!string.IsNullOrWhiteSpace(cell.Formula))
                {
                    cEl.Add(new XElement(MainNs + "f", cell.Formula.TrimStart('=')));
                    if (!string.IsNullOrEmpty(evaluated)) { cEl.Add(new XElement(MainNs + "v", evaluated)); }
                }
                else if (isNum)
                {
                    cEl.Add(new XElement(MainNs + "v", evaluated));
                }
                else
                {
                    cEl.Add(new XAttribute("t", "inlineStr"), new XElement(MainNs + "is", new XElement(MainNs + "t", cell.RawValue ?? string.Empty)));
                }
                rowEl.Add(cEl);
            }
            sheetData.Add(rowEl);
        }
        return new XDocument(new XElement(MainNs + "worksheet", sheetData));
    }

    private static void WriteXml(ZipArchive zip, string entryName, XDocument doc)
    {
        var entry = zip.CreateEntry(entryName);
        using var stream = entry.Open();
        doc.Save(stream);
    }
}
