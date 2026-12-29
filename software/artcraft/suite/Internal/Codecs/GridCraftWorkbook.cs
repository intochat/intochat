using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace ArtCraft.Software.Suite.Internal.Codecs;

internal sealed class GridCraftWorkbook
{
    private readonly Dictionary<string, string> _rawCells = new(StringComparer.OrdinalIgnoreCase);
    private byte[]? _stylesXmlBytes;

    public int RowCount { get; private set; }
    public int ColumnCount { get; private set; }

    public static GridCraftWorkbook LoadXlsx(byte[] xlsxBytes)
    {
        ArgumentNullException.ThrowIfNull(xlsxBytes);
        var wb = new GridCraftWorkbook();
        using var ms = new MemoryStream(xlsxBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);

        var stylesEntry = zip.GetEntry("xl/styles.xml");
        if (stylesEntry is not null)
        {
            using var stylesStream = stylesEntry.Open();
            using var stylesMs = new MemoryStream();
            stylesStream.CopyTo(stylesMs);
            wb._stylesXmlBytes = stylesMs.ToArray();
        }

        var sharedStrings = new List<string>();
        var ssEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (ssEntry is not null)
        {
            using var ssStream = ssEntry.Open();
            var ssDoc = XDocument.Load(ssStream);
            foreach (var si in ssDoc.Descendants().Where(static e => e.Name.LocalName == "si"))
            {
                sharedStrings.Add(string.Concat(si.Descendants().Where(static e => e.Name.LocalName == "t").Select(static t => t.Value)));
            }
        }

        var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml")
            ?? zip.Entries.FirstOrDefault(static e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        if (sheetEntry is null)
        {
            return wb;
        }

        using var sheetStream = sheetEntry.Open();
        var sheetDoc = XDocument.Load(sheetStream);
        foreach (var c in sheetDoc.Descendants().Where(static e => e.Name.LocalName == "c"))
        {
            var addr = c.Attribute("r")?.Value;
            if (string.IsNullOrWhiteSpace(addr))
            {
                continue;
            }

            var fEl = c.Elements().FirstOrDefault(static e => e.Name.LocalName == "f");
            if (fEl is not null && !string.IsNullOrWhiteSpace(fEl.Value))
            {
                var formula = fEl.Value.Trim();
                wb.SetCell(addr, formula.StartsWith('=') ? formula : "=" + formula);
                continue;
            }

            var cellType = c.Attribute("t")?.Value;
            if (string.Equals(cellType, "inlineStr", StringComparison.Ordinal))
            {
                var tVal = string.Concat(c.Descendants().Where(static e => e.Name.LocalName == "t").Select(static t => t.Value));
                wb.SetCell(addr, tVal);
                continue;
            }

            var vEl = c.Elements().FirstOrDefault(static e => e.Name.LocalName == "v");
            if (vEl is null)
            {
                continue;
            }

            if (string.Equals(cellType, "s", StringComparison.Ordinal)
                && int.TryParse(vEl.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx)
                && idx >= 0 && idx < sharedStrings.Count)
            {
                wb.SetCell(addr, sharedStrings[idx]);
            }
            else
            {
                wb.SetCell(addr, vEl.Value);
            }
        }

        return wb;
    }

    public static GridCraftWorkbook LoadCsv(string csvText)
    {
        var wb = new GridCraftWorkbook();
        var lines = (csvText ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var row = 0;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            row++;
            var cols = ParseCsvLine(line);
            for (var c = 0; c < cols.Count; c++)
            {
                wb.SetCell(CellAddress(c, row), cols[c]);
            }
        }

        return wb;
    }

    public void SetCell(string address, string rawValue)
    {
        var norm = address.Trim().ToUpperInvariant();
        _rawCells[norm] = rawValue;
        var (col, row) = ParseAddress(norm);
        if (row > RowCount)
        {
            RowCount = row;
        }

        if (col + 1 > ColumnCount)
        {
            ColumnCount = col + 1;
        }
    }

    public string GetRaw(string address)
        => _rawCells.TryGetValue(address.Trim().ToUpperInvariant(), out var v) ? v : string.Empty;

    public string EvaluateDisplay(string address)
    {
        var raw = GetRaw(address);
        if (!raw.StartsWith('='))
        {
            return raw;
        }

        var value = EvaluateNumeric(address, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return value.ToString("G", CultureInfo.InvariantCulture);
    }

    public double EvaluateNumeric(string address)
        => EvaluateNumeric(address, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    private double EvaluateNumeric(string address, HashSet<string> visiting)
    {
        var norm = address.Trim().ToUpperInvariant();
        if (!visiting.Add(norm))
        {
            throw new InvalidOperationException($"Circular formula reference at {norm}.");
        }

        try
        {
            var raw = GetRaw(norm).Trim();
            if (raw.Length == 0)
            {
                return 0d;
            }

            if (raw.StartsWith('='))
            {
                return EvaluateExpression(raw[1..].Trim(), visiting);
            }

            return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var num) ? num : 0d;
        }
        finally
        {
            visiting.Remove(norm);
        }
    }

    private double EvaluateExpression(string expr, HashSet<string> visiting)
    {
        var upper = expr.Trim().ToUpperInvariant();

        if (TryEvalAggregate(upper, "SUM", visiting, out var sumVal, static vals => vals.Sum()))
        {
            return sumVal;
        }

        if (TryEvalAggregate(upper, "AVERAGE", visiting, out var avgVal, static vals => vals.Count == 0 ? 0d : vals.Average()))
        {
            return avgVal;
        }

        if (TryEvalAggregate(upper, "MIN", visiting, out var minVal, static vals => vals.Count == 0 ? 0d : vals.Min()))
        {
            return minVal;
        }

        if (TryEvalAggregate(upper, "MAX", visiting, out var maxVal, static vals => vals.Count == 0 ? 0d : vals.Max()))
        {
            return maxVal;
        }

        if (TryEvalAggregate(upper, "COUNT", visiting, out var cntVal, static vals => vals.Count))
        {
            return cntVal;
        }

        var pos = 0;
        return ParseAddSub(upper, ref pos, visiting);
    }

    private bool TryEvalAggregate(
        string expr,
        string fn,
        HashSet<string> visiting,
        out double result,
        Func<List<double>, double> reducer)
    {
        result = 0d;
        if (!expr.StartsWith(fn + "(", StringComparison.Ordinal) || !expr.EndsWith(')'))
        {
            return false;
        }

        var inner = expr[(fn.Length + 1)..^1];
        var values = new List<double>();
        foreach (var part in inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Contains(':', StringComparison.Ordinal))
            {
                var bounds = part.Split(':', 2);
                var (c1, r1) = ParseAddress(bounds[0]);
                var (c2, r2) = ParseAddress(bounds[1]);
                for (var r = Math.Min(r1, r2); r <= Math.Max(r1, r2); r++)
                {
                    for (var c = Math.Min(c1, c2); c <= Math.Max(c1, c2); c++)
                    {
                        values.Add(EvaluateNumeric(CellAddress(c, r), visiting));
                    }
                }
            }
            else if (char.IsLetter(part[0]))
            {
                values.Add(EvaluateNumeric(part, visiting));
            }
            else if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var literal))
            {
                values.Add(literal);
            }
        }

        result = reducer(values);
        return true;
    }

    private double ParseAddSub(string s, ref int pos, HashSet<string> visiting)
    {
        var left = ParseMulDiv(s, ref pos, visiting);
        while (pos < s.Length)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length)
            {
                break;
            }

            var op = s[pos];
            if (op is not ('+' or '-'))
            {
                break;
            }

            pos++;
            var right = ParseMulDiv(s, ref pos, visiting);
            left = op == '+' ? left + right : left - right;
        }

        return left;
    }

    private double ParseMulDiv(string s, ref int pos, HashSet<string> visiting)
    {
        var left = ParsePrimary(s, ref pos, visiting);
        while (pos < s.Length)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length)
            {
                break;
            }

            var op = s[pos];
            if (op is not ('*' or '/'))
            {
                break;
            }

            pos++;
            var right = ParsePrimary(s, ref pos, visiting);
            left = op == '*' ? left * right : (right == 0d ? 0d : left / right);
        }

        return left;
    }

    private double ParsePrimary(string s, ref int pos, HashSet<string> visiting)
    {
        SkipWs(s, ref pos);
        if (pos < s.Length && s[pos] == '(')
        {
            pos++;
            var val = ParseAddSub(s, ref pos, visiting);
            SkipWs(s, ref pos);
            if (pos < s.Length && s[pos] == ')')
            {
                pos++;
            }

            return val;
        }

        var start = pos;
        if (pos < s.Length && char.IsLetter(s[pos]))
        {
            while (pos < s.Length && char.IsLetterOrDigit(s[pos]))
            {
                pos++;
            }

            return EvaluateNumeric(s[start..pos], visiting);
        }

        if (pos < s.Length && s[pos] == '-')
        {
            pos++;
        }

        while (pos < s.Length && (char.IsDigit(s[pos]) || s[pos] == '.'))
        {
            pos++;
        }

        return double.TryParse(s[start..pos], NumberStyles.Float, CultureInfo.InvariantCulture, out var num) ? num : 0d;
    }

    private static void SkipWs(string s, ref int pos)
    {
        while (pos < s.Length && char.IsWhiteSpace(s[pos]))
        {
            pos++;
        }
    }

    public byte[] ExportXlsxBytes()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteXmlEntry(zip, "[Content_Types].xml",
                new XElement(XName.Get("Types", "http://schemas.openxmlformats.org/package/2006/content-types"),
                    new XElement(XName.Get("Default", "http://schemas.openxmlformats.org/package/2006/content-types"),
                        new XAttribute("Extension", "rels"),
                        new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                    new XElement(XName.Get("Default", "http://schemas.openxmlformats.org/package/2006/content-types"),
                        new XAttribute("Extension", "xml"),
                        new XAttribute("ContentType", "application/xml")),
                    new XElement(XName.Get("Override", "http://schemas.openxmlformats.org/package/2006/content-types"),
                        new XAttribute("PartName", "/xl/workbook.xml"),
                        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                    new XElement(XName.Get("Override", "http://schemas.openxmlformats.org/package/2006/content-types"),
                        new XAttribute("PartName", "/xl/worksheets/sheet1.xml"),
                        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")),
                    new XElement(XName.Get("Override", "http://schemas.openxmlformats.org/package/2006/content-types"),
                        new XAttribute("PartName", "/xl/styles.xml"),
                        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"))));

            WriteXmlEntry(zip, "_rels/.rels",
                new XElement(XName.Get("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships"),
                    new XElement(XName.Get("Relationship", "http://schemas.openxmlformats.org/package/2006/relationships"),
                        new XAttribute("Id", "rId1"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                        new XAttribute("Target", "xl/workbook.xml"))));

            XNamespace mainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

            WriteXmlEntry(zip, "xl/workbook.xml",
                new XElement(mainNs + "workbook",
                    new XAttribute(XNamespace.Xmlns + "r", relNs.NamespaceName),
                    new XElement(mainNs + "sheets",
                        new XElement(mainNs + "sheet",
                            new XAttribute("name", "Sheet1"),
                            new XAttribute("sheetId", "1"),
                            new XAttribute(relNs + "id", "rId1")))));

            WriteXmlEntry(zip, "xl/_rels/workbook.xml.rels",
                new XElement(XName.Get("Relationships", "http://schemas.openxmlformats.org/package/2006/relationships"),
                    new XElement(XName.Get("Relationship", "http://schemas.openxmlformats.org/package/2006/relationships"),
                        new XAttribute("Id", "rId1"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                        new XAttribute("Target", "worksheets/sheet1.xml")),
                    new XElement(XName.Get("Relationship", "http://schemas.openxmlformats.org/package/2006/relationships"),
                        new XAttribute("Id", "rId2"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"),
                        new XAttribute("Target", "styles.xml"))));

            WriteStylesEntry(zip, mainNs, _stylesXmlBytes);

            var sheetData = new XElement(mainNs + "sheetData");
            for (var r = 1; r <= RowCount; r++)
            {
                var rowEl = new XElement(mainNs + "row", new XAttribute("r", r));
                for (var c = 0; c < ColumnCount; c++)
                {
                    var addr = CellAddress(c, r);
                    var raw = GetRaw(addr);
                    if (raw.Length == 0)
                    {
                        continue;
                    }

                    if (raw.StartsWith('='))
                    {
                        var computed = EvaluateNumeric(addr).ToString("G", CultureInfo.InvariantCulture);
                        rowEl.Add(new XElement(mainNs + "c",
                            new XAttribute("r", addr),
                            new XElement(mainNs + "f", raw[1..]),
                            new XElement(mainNs + "v", computed)));
                    }
                    else if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
                    {
                        rowEl.Add(new XElement(mainNs + "c",
                            new XAttribute("r", addr),
                            new XElement(mainNs + "v", num.ToString("G", CultureInfo.InvariantCulture))));
                    }
                    else
                    {
                        rowEl.Add(new XElement(mainNs + "c",
                            new XAttribute("r", addr),
                            new XAttribute("t", "inlineStr"),
                            new XElement(mainNs + "is", new XElement(mainNs + "t", raw))));
                    }
                }

                if (rowEl.HasElements)
                {
                    sheetData.Add(rowEl);
                }
            }

            WriteXmlEntry(zip, "xl/worksheets/sheet1.xml", new XElement(mainNs + "worksheet", sheetData));
        }

        return ms.ToArray();
    }

    private static void WriteXmlEntry(ZipArchive zip, string path, XElement root)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var stream = entry.Open();
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
        doc.Save(stream);
    }

    private static void WriteStylesEntry(ZipArchive zip, XNamespace mainNs, byte[]? preservedStylesBytes)
    {
        if (preservedStylesBytes is { Length: > 0 })
        {
            var entry = zip.CreateEntry("xl/styles.xml", CompressionLevel.Optimal);
            using var stream = entry.Open();
            stream.Write(preservedStylesBytes, 0, preservedStylesBytes.Length);
            return;
        }

        WriteXmlEntry(zip, "xl/styles.xml",
            new XElement(mainNs + "styleSheet",
                new XElement(mainNs + "fonts",
                    new XAttribute("count", "1"),
                    new XElement(mainNs + "font",
                        new XElement(mainNs + "sz", new XAttribute("val", "11")),
                        new XElement(mainNs + "name", new XAttribute("val", "Calibri")))),
                new XElement(mainNs + "fills",
                    new XAttribute("count", "2"),
                    new XElement(mainNs + "fill",
                        new XElement(mainNs + "patternFill", new XAttribute("patternType", "none"))),
                    new XElement(mainNs + "fill",
                        new XElement(mainNs + "patternFill", new XAttribute("patternType", "gray125")))),
                new XElement(mainNs + "borders",
                    new XAttribute("count", "1"),
                    new XElement(mainNs + "border",
                        new XElement(mainNs + "left"),
                        new XElement(mainNs + "right"),
                        new XElement(mainNs + "top"),
                        new XElement(mainNs + "bottom"),
                        new XElement(mainNs + "diagonal"))),
                new XElement(mainNs + "cellStyleXfs",
                    new XAttribute("count", "1"),
                    new XElement(mainNs + "xf",
                        new XAttribute("numFmtId", "0"),
                        new XAttribute("fontId", "0"),
                        new XAttribute("fillId", "0"),
                        new XAttribute("borderId", "0"))),
                new XElement(mainNs + "cellXfs",
                    new XAttribute("count", "1"),
                    new XElement(mainNs + "xf",
                        new XAttribute("numFmtId", "0"),
                        new XAttribute("fontId", "0"),
                        new XAttribute("fillId", "0"),
                        new XAttribute("borderId", "0"),
                        new XAttribute("xfId", "0"))),
                new XElement(mainNs + "cellStyles",
                    new XAttribute("count", "1"),
                    new XElement(mainNs + "cellStyle",
                        new XAttribute("name", "Normal"),
                        new XAttribute("xfId", "0"),
                        new XAttribute("builtinId", "0")))));
    }

    private static string CellAddress(int colIndex, int rowNumber)
    {
        var sb = new StringBuilder();
        var n = colIndex;
        while (n >= 0)
        {
            sb.Insert(0, (char)('A' + (n % 26)));
            n = (n / 26) - 1;
        }

        sb.Append(rowNumber.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    private static (int Col, int Row) ParseAddress(string addr)
    {
        var i = 0;
        var col = 0;
        while (i < addr.Length && char.IsAsciiLetter(addr[i]))
        {
            col = col * 26 + char.ToUpperInvariant(addr[i]) - 'A' + 1;
            i++;
        }

        var row = int.Parse(addr[i..], CultureInfo.InvariantCulture);
        return (col - 1, row);
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == ',' && !inQuotes)
            {
                result.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        result.Add(current.ToString().Trim());
        return result;
    }
}
