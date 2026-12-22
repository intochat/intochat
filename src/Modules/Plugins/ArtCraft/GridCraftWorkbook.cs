using System.Globalization;
using System.Text;

namespace IntoChat.OS.Modules.ArtCraft;

internal sealed class GridCell
{
    public string? RawValue { get; set; }
    public string? Formula { get; set; }
    public bool IsNumber { get; set; }
}

internal sealed class GridSheet(string name)
{
    public string Name { get; } = name;
    public Dictionary<string, GridCell> Cells { get; } = new(StringComparer.OrdinalIgnoreCase);

    public GridCell GetOrCreate(string reference)
    {
        var key = NormalizeRef(reference);
        if (!Cells.TryGetValue(key, out var cell))
        {
            cell = new GridCell();
            Cells[key] = cell;
        }
        return cell;
    }

    public static string NormalizeRef(string reference) => reference.Trim().ToUpperInvariant();

    public static bool TryParseRef(string reference, out int col, out int row)
    {
        col = 0;
        row = 0;
        var s = NormalizeRef(reference);
        var i = 0;
        while (i < s.Length && s[i] is >= 'A' and <= 'Z')
        {
            col = col * 26 + s[i] - 'A' + 1;
            i++;
        }
        return col > 0 && i < s.Length && int.TryParse(s[i..], NumberStyles.Integer, CultureInfo.InvariantCulture, out row) && row > 0;
    }

    public static string FormatRef(int col, int row)
    {
        var sb = new StringBuilder();
        var c = col;
        while (c > 0)
        {
            c--;
            sb.Insert(0, (char)('A' + (c % 26)));
            c /= 26;
        }
        sb.Append(row.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}

internal sealed class GridWorkbook
{
    public string Path { get; set; } = string.Empty;
    public List<GridSheet> Sheets { get; } = [];

    public GridSheet GetOrAddSheet(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            if (Sheets.Count == 0) { Sheets.Add(new GridSheet("Sheet1")); }
            return Sheets[0];
        }
        var trimmed = name.Trim();
        var existing = Sheets.FirstOrDefault(s => string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) { return existing; }
        var created = new GridSheet(trimmed);
        Sheets.Add(created);
        return created;
    }

    public static GridWorkbook LoadOrCreate(string path)
    {
        var wb = new GridWorkbook { Path = path };
        if (!File.Exists(path))
        {
            wb.Sheets.Add(new GridSheet("Sheet1"));
            return wb;
        }
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            LoadCsv(wb, path);
            return wb;
        }
        GridCraftXlsxCodec.Load(wb, path);
        if (wb.Sheets.Count == 0) { wb.Sheets.Add(new GridSheet("Sheet1")); }
        return wb;
    }

    public void Save(string outputPath)
    {
        var dir = System.IO.Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(dir)) { Directory.CreateDirectory(dir); }
        if (outputPath.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            SaveCsv(outputPath);
            return;
        }
        GridCraftXlsxCodec.Save(this, outputPath);
    }

    private static void LoadCsv(GridWorkbook wb, string path)
    {
        var sheet = new GridSheet("Sheet1");
        var rowIdx = 1;
        foreach (var line in File.ReadLines(path))
        {
            var cols = line.Split(',');
            for (var c = 0; c < cols.Length; c++)
            {
                var raw = cols[c].Trim().Trim('"');
                if (raw.Length == 0) { continue; }
                var isNum = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
                sheet.Cells[GridSheet.FormatRef(c + 1, rowIdx)] = new GridCell { RawValue = raw, IsNumber = isNum };
            }
            rowIdx++;
        }
        wb.Sheets.Add(sheet);
    }

    private void SaveCsv(string outputPath)
    {
        var sheet = GetOrAddSheet(null);
        var maxRow = 0;
        var maxCol = 0;
        foreach (var key in sheet.Cells.Keys)
        {
            if (GridSheet.TryParseRef(key, out var c, out var r))
            {
                if (c > maxCol) { maxCol = c; }
                if (r > maxRow) { maxRow = r; }
            }
        }
        var sb = new StringBuilder();
        for (var r = 1; r <= maxRow; r++)
        {
            for (var c = 1; c <= maxCol; c++)
            {
                if (c > 1) { sb.Append(','); }
                var val = GridCraftFormulaEvaluator.EvaluateCell(sheet, GridSheet.FormatRef(c, r));
                sb.Append(val.Contains(',', StringComparison.Ordinal) ? $"\"{val.Replace("\"", "\"\"")}\"" : val);
            }
            sb.AppendLine();
        }
        File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
    }
}
