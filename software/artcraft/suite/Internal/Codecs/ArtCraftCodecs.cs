using System.Globalization;
using System.Text;
using IntoChat.Sdk.Storage;

namespace ArtCraft.Software.Suite.Internal.Codecs;

internal interface IArtCraftCodecRegistry
{
    bool Supports(string studioId, string tool);

    Task<byte[]> ExecuteAsync(
        string studioId,
        string tool,
        StorageRef documentRef,
        ReadOnlyMemory<byte> inputBytes,
        string paramsJson,
        CancellationToken ct = default);
}

internal sealed class ArtCraftCodecRegistry : IArtCraftCodecRegistry
{
    private const string RecalculateTool = "sheet.recalculate";
    private const string GenerateGlbTool = "sculta.generateGlb";

    public bool Supports(string studioId, string tool)
        => (studioId, tool) is ("gridcraft", RecalculateTool) or ("sculta", GenerateGlbTool);

    public Task<byte[]> ExecuteAsync(
        string studioId,
        string tool,
        StorageRef documentRef,
        ReadOnlyMemory<byte> inputBytes,
        string paramsJson,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult((studioId, tool) switch
        {
            ("gridcraft", RecalculateTool) => GridCraftCodec.EvaluateCsv(inputBytes),
            ("sculta", GenerateGlbTool) => Mesh3dCodec.GenerateBoxGlb(studioId),
            _ => throw new NotSupportedException($"No embedded codec runs '{tool}' for '{studioId}'."),
        });
    }
}

internal static class Mesh3dCodec
{
    public static byte[] GenerateBoxGlb(string studioId)
    {
        var jsonBytes = Encoding.UTF8.GetBytes(
            $$"""{"asset":{"version":"2.0","generator":"ArtCraft.{{studioId}}"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"Box"}]}""");
        var paddedJsonLen = (jsonBytes.Length + 3) & ~3;
        var totalLen = 12 + 8 + paddedJsonLen;
        using var ms = new MemoryStream(totalLen);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(0x46546C67u); // "glTF" magic
        bw.Write(2u);          // glTF 2.0
        bw.Write((uint)totalLen);
        bw.Write((uint)paddedJsonLen);
        bw.Write(0x4E4F534Au); // "JSON" chunk
        bw.Write(jsonBytes);
        for (var i = jsonBytes.Length; i < paddedJsonLen; i++)
        {
            bw.Write((byte)0x20);
        }

        return ms.ToArray();
    }
}

internal static class GridCraftCodec
{
    public static byte[] EvaluateCsv(ReadOnlyMemory<byte> inputBytes)
    {
        var text = inputBytes.IsEmpty ? "Item,Amount\nA,10\nB,20\nTotal,=SUM(10,20)" : Encoding.UTF8.GetString(inputBytes.Span);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            var cells = SplitCsvRow(lines[i]);
            for (var c = 0; c < cells.Count; c++)
            {
                if (c > 0)
                {
                    sb.Append(',');
                }

                var cell = cells[c].Trim();
                sb.Append(EvaluateFormula(cell));
            }
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static List<string> SplitCsvRow(string line)
    {
        var cells = new List<string>();
        var start = 0;
        var parenDepth = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '(') { parenDepth++; }
            else if (line[i] == ')' && parenDepth > 0) { parenDepth--; }
            else if (line[i] == ',' && parenDepth == 0)
            {
                cells.Add(line[start..i]);
                start = i + 1;
            }
        }

        cells.Add(line[start..]);
        return cells;
    }

    private static string EvaluateFormula(string cell)
    {
        if (!cell.StartsWith("=SUM(", StringComparison.OrdinalIgnoreCase) || !cell.EndsWith(')'))
        {
            return cell;
        }

        var inner = cell[5..^1];
        var parts = inner.Split([',', ';', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        decimal sum = 0;
        foreach (var part in parts)
        {
            if (decimal.TryParse(part, NumberStyles.Number, CultureInfo.InvariantCulture, out var num))
            {
                sum += num;
            }
        }

        return sum.ToString(CultureInfo.InvariantCulture);
    }
}
