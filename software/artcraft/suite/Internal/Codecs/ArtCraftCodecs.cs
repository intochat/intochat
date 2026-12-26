using System.Globalization;
using System.Text;
using IntoChat.Capabilities.Storage;
using IntoChat.Sdk.Storage;

namespace ArtCraft.Suite.Internal.Codecs;

internal interface IArtCraftCodecRegistry
{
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
    public Task<byte[]> ExecuteAsync(
        string studioId,
        string tool,
        StorageRef documentRef,
        ReadOnlyMemory<byte> inputBytes,
        string paramsJson,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var normalizedStudio = studioId.Trim().ToLowerInvariant();
        var bytes = normalizedStudio switch
        {
            "sculta" or "solidcraft" or "cadcraft" => Mesh3dCodec.GenerateBoxGlb(normalizedStudio),
            "gridcraft" => GridCraftCodec.EvaluateCsv(inputBytes),
            "vectorcraft" or "figcraft" => VectorAndDesignCodec.GenerateSvg(normalizedStudio, tool),
            "photocraft" or "lightcraft" or "texturecraft" or "materialcraft" => RasterAndMediaCodec.GenerateMinimalPng(),
            "soundcraft" => RasterAndMediaCodec.GenerateSilentWav(),
            "pdfcraft" or "wordcraft" or "designcraft" or "deckcraft" => DocumentAndDeckCodec.GenerateMinimalPdf(normalizedStudio, tool),
            _ => inputBytes.IsEmpty
                ? Encoding.UTF8.GetBytes($"{{\"studio\":\"{normalizedStudio}\",\"tool\":\"{tool}\",\"uri\":\"{documentRef.Uri.Value}\"}}")
                : inputBytes.ToArray(),
        };

        return Task.FromResult(bytes);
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

internal static class VectorAndDesignCodec
{
    public static byte[] GenerateSvg(string studioId, string tool)
        => Encoding.UTF8.GetBytes(
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"64\" height=\"64\" data-studio=\"{studioId}\" data-tool=\"{tool}\"><rect width=\"64\" height=\"64\" fill=\"#6366F1\"/></svg>");
}

internal static class RasterAndMediaCodec
{
    // Minimal valid 1x1 transparent PNG
    private static readonly byte[] MinimalPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82,
    ];

    public static byte[] GenerateMinimalPng() => [.. MinimalPng];

    public static byte[] GenerateSilentWav()
    {
        using var ms = new MemoryStream(44);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write("RIFF"u8);
        bw.Write(36u);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16u);
        bw.Write((ushort)1);
        bw.Write((ushort)1);
        bw.Write(44100u);
        bw.Write(88200u);
        bw.Write((ushort)2);
        bw.Write((ushort)16);
        bw.Write("data"u8);
        bw.Write(0u);
        return ms.ToArray();
    }
}

internal static class DocumentAndDeckCodec
{
    public static byte[] GenerateMinimalPdf(string studioId, string tool)
        => Encoding.ASCII.GetBytes($"%PDF-2.0\n% ArtCraft {studioId} {tool}\n%%EOF\n");
}
