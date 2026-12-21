using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Modules.AI.Attachments;

internal static class AttachmentMagicBytes
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    internal static bool HasDangerousMagicBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2 && ((bytes[0] == (byte)'M' && bytes[1] == (byte)'Z') || (bytes[0] == (byte)'#' && bytes[1] == (byte)'!')))
        {
            return true;
        }

        if (bytes.Length >= 4 && bytes[0] == 0x7F && bytes[1] == (byte)'E' && bytes[2] == (byte)'L' && bytes[3] == (byte)'F')
        {
            return true;
        }

        return bytes.Length >= 4 && IsMachO(bytes);
    }

    private static bool IsMachO(ReadOnlySpan<byte> b)
        => (b[0] == 0xCF && b[1] == 0xFA && b[2] == 0xED && b[3] == 0xFE)
            || (b[0] == 0xFE && b[1] == 0xED && b[2] == 0xFA && b[3] == 0xCF)
            || (b[0] == 0xFE && b[1] == 0xED && b[2] == 0xFA && b[3] == 0xCE)
            || (b[0] == 0xCE && b[1] == 0xFA && b[2] == 0xED && b[3] == 0xFE)
            || (b[0] == 0xCA && b[1] == 0xFE && b[2] == 0xBA && b[3] == 0xBE)
            || (b[0] == 0xBE && b[1] == 0xBA && b[2] == 0xFE && b[3] == 0xCA);

    internal static bool Matches(string mediaType, ReadOnlySpan<byte> bytes) => mediaType switch
    {
        "image/png" => bytes.Length >= 8 && bytes[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
        "image/jpeg" => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
        "image/gif" => bytes.Length >= 6 && bytes[..3].SequenceEqual("GIF"u8) && bytes[3] == (byte)'8' && (bytes[4] == (byte)'7' || bytes[4] == (byte)'9') && bytes[5] == (byte)'a',
        "image/webp" => bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8),
        "audio/wav" => bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WAVE"u8),
        "audio/ogg" or "audio/opus" => bytes.Length >= 4 && bytes[..4].SequenceEqual("OggS"u8),
        "audio/mpeg" => (bytes.Length >= 3 && bytes[..3].SequenceEqual("ID3"u8)) || (bytes.Length >= 2 && bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0),
        "audio/webm" => bytes.Length >= 4 && bytes[0] == 0x1A && bytes[1] == 0x45 && bytes[2] == 0xDF && bytes[3] == 0xA3,
        "audio/mp4" => bytes.Length >= 8 && bytes[4..8].SequenceEqual("ftyp"u8),
        "application/pdf" => bytes.Length >= 5 && bytes[..5].SequenceEqual("%PDF-"u8),
        "text/plain" or "text/markdown" or "text/csv" or "application/x-yaml" or "text/yaml" => IsSafeUtf8Text(bytes, requireJson: false),
        "application/json" => IsSafeUtf8Text(bytes, requireJson: true),
        AttachmentValidator.SqliteMediaType => bytes.Length >= 16 && bytes[..16].SequenceEqual("SQLite format 3\0"u8),
        _ => false,
    };

    private static bool IsSafeUtf8Text(ReadOnlySpan<byte> bytes, bool requireJson)
    {
        if (bytes.IndexOf((byte)0) >= 0) { return false; }

        string text;
        try { text = StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return false; }

        var trimmed = text.AsSpan().TrimStart('\uFEFF').TrimStart();
        if (trimmed.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<svg", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<script", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !requireJson || (trimmed.Length > 0 && (trimmed[0] == '{' || trimmed[0] == '['));
    }

    internal static string ComputeSha256Hex(ReadOnlySpan<byte> bytes)
        => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
