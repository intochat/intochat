namespace IntoChat.Sdk.AI.Embeddings;

/// <summary>
/// Pure-C# CPU Matryoshka semantic projection (32..768-D, default 256-D, L2-normalized) with zero
/// external dependencies. Used as the Day-0 pre-hydration fallback for <c>ArcticEmbedOnnxProvider</c>
/// and standalone tool-belt tests when ONNX weight files have not yet been hydrated on disk.
/// </summary>
public static class MatryoshkaSemanticProjection
{
    private const int BaseDimensions = 768;

    private static readonly (int ConceptSlot, string[] Terms)[] DomainConcepts =
    [
        (0, ["xlsx", "xls", "csv", "workbook", "spreadsheet", "sheet", "cell", "cells", "column", "row", "sum", "formula", "formulas", "gridcraft", "artcraft", "studio", "execute", "save", "book1", "table", "range", "live"]),
        (1, ["figcraft", "canvas", "frame", "layer", "vector", "rectangle", "align", "svg", "png", "design", "warmpaper", "warmink", "artcraft", "screenshot"]),
        (2, ["window", "open", "launch", "app", "screen", "settings", "notes", "tasks", "calculator", "gallery", "data-studio"]),
        (3, ["workspace", "search", "find", "lookup", "file", "files", "folder", "directory", "path", "doc", "document", "invoice", "rfc"]),
        (4, ["git", "github", "commit", "branch", "pull", "pr", "merge", "repo", "repository"]),
        (5, ["linear", "issue", "ticket", "sprint", "backlog", "milestone", "cycle"]),
        (6, ["gmail", "email", "mail", "inbox", "drive", "upload", "share"]),
        (7, ["vault", "vaultwarden", "1password", "secret", "password", "credential", "key"]),
        (8, ["postgres", "sqlite", "clickhouse", "sql", "query", "schema", "database", "pgvector"]),
        (9, ["voice", "audio", "call", "speak", "transcribe", "meeting", "vad", "tts", "stt"]),
        (10, ["memory", "zettel", "recall", "remember", "forget", "note", "notes"]),
        (11, ["crm", "salesforce", "lead", "account", "opportunity", "deal"]),
    ];

    public static float[] Project(string? text, int dimensions = 256)
    {
        var targetDims = Math.Clamp(dimensions, 32, BaseDimensions);
        var full = new float[BaseDimensions];
        if (string.IsNullOrWhiteSpace(text))
        {
            return new float[targetDims];
        }

        var lower = text.ToLowerInvariant();
        var tokens = lower.Split(
            [' ', '\t', '\r', '\n', '.', ',', ':', ';', '!', '?', '"', '\'', '(', ')', '[', ']', '{', '}', '/', '\\', '_', '-', '='],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var token in tokens)
        {
            var tokenHash = Fnv1a(token);
            var idx = (int)(tokenHash % (uint)targetDims);
            full[idx] += 1.0f;

            // Character 3-grams for morphological similarity
            if (token.Length >= 3)
            {
                for (var i = 0; i <= token.Length - 3; i++)
                {
                    var gramHash = Fnv1a(token.AsSpan(i, 3));
                    var gramIdx = (int)(gramHash % (uint)targetDims);
                    full[gramIdx] += 0.35f;
                }
            }

            // Semantic domain concept anchors (placed in low-index Matryoshka slots 0..31)
            foreach (var (slot, terms) in DomainConcepts)
            {
                foreach (var term in terms)
                {
                    if (string.Equals(token, term, StringComparison.Ordinal))
                    {
                        full[slot] += 2.25f;
                        full[(slot + 12) % targetDims] += 1.25f;
                        break;
                    }
                }
            }
        }

        var truncated = new float[targetDims];
        Array.Copy(full, truncated, targetDims);
        NormalizeInPlace(truncated);
        return truncated;
    }

    public static void NormalizeInPlace(Span<float> vector)
    {
        var sumSq = 0.0;
        for (var i = 0; i < vector.Length; i++)
        {
            sumSq += (double)vector[i] * vector[i];
        }

        if (sumSq <= 1e-12)
        {
            return;
        }

        var invNorm = (float)(1.0 / Math.Sqrt(sumSq));
        for (var i = 0; i < vector.Length; i++)
        {
            vector[i] *= invNorm;
        }
    }

    private static uint Fnv1a(ReadOnlySpan<char> chars)
    {
        var hash = 2166136261u;
        for (var i = 0; i < chars.Length; i++)
        {
            hash ^= chars[i];
            hash *= 16777619u;
        }

        return hash;
    }
}
