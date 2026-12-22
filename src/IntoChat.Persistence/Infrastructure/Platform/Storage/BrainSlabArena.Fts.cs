using System.Numerics.Tensors;
using IntoChat.Host.Strategies;

namespace IntoChat.Host.Storage;

internal sealed partial class BrainSlabArena
{
    private readonly Dictionary<string, (string Collection, string EntryId, Dictionary<string, int> TermFreqs, int Length)> _ftsDocs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _ftsInverted = new(StringComparer.OrdinalIgnoreCase);

    private WarmQuantSlot AppendQuantizedVector(float[] vec)
    {
        var maxAbs = Math.Max(1e-8f, TensorPrimitives.MaxMagnitude(vec));
        var scale = maxAbs / 127.0f;
        var invScale = 127.0f / maxAbs;
        if (_warmQuantUsed + vec.Length > _warmQuantSlab.Length)
        {
            Array.Resize(ref _warmQuantSlab, Math.Max(Math.Max(1024, _warmQuantSlab.Length * 2), _warmQuantUsed + vec.Length));
        }

        var offset = _warmQuantUsed;
        for (var i = 0; i < vec.Length; i++)
        {
            _warmQuantSlab[offset + i] = (sbyte)Math.Clamp((int)MathF.Round(vec[i] * invScale), -127, 127);
        }

        _warmQuantUsed += vec.Length;
        return new WarmQuantSlot(true, offset, vec.Length, scale);
    }

    private static double QuantizedCosineSimilarity(ReadOnlySpan<float> query, ReadOnlySpan<sbyte> quantized, float scale)
    {
        if (query.IsEmpty || query.Length != quantized.Length || scale <= 0f) { return 0.0; }
        double dot = 0, qNorm = 0, cNorm = 0;
        for (var i = 0; i < query.Length; i++)
        {
            var q = query[i];
            var c = quantized[i] * scale;
            dot += q * c;
            qNorm += q * q;
            cNorm += c * c;
        }

        var denom = Math.Sqrt(qNorm) * Math.Sqrt(cNorm);
        if (denom <= 1e-12) { return 0.0; }
        var sim = dot / denom;
        return !double.IsNaN(sim) && sim > 0.0 ? sim : 0.0;
    }

    private void EnsureFtsTable(SovereignHome home)
    {
        _ = home;
        _ftsAvailable = true;
    }

    private void SyncFtsUpsert(SovereignHome home, IReadOnlyList<PersistedVectorWalDelta> deltas)
    {
        _ = home;
        _ftsAvailable = true;
        foreach (var d in deltas)
        {
            ApplyFtsDelta(d);
        }
    }

    private void ApplyFtsDelta(PersistedVectorWalDelta d)
    {
        if (d.IsInhibition)
        {
            var keysToRemove = _ftsDocs.Where(kv => string.Equals(kv.Value.EntryId, d.EntryId, StringComparison.Ordinal)).Select(static kv => kv.Key).ToArray();
            foreach (var k in keysToRemove) { RemoveFtsDoc(k); }
            return;
        }

        var key = ComposeKey(d.Collection, d.EntryId);
        IndexFtsDocument(d.Collection, d.EntryId, d.Title, d.Text);
    }

    private void IndexFtsDocument(string collection, string entryId, string title, string text)
    {
        _ftsAvailable = true;
        var key = ComposeKey(collection, entryId);
        RemoveFtsDoc(key);
        var freqs = TokenizeFrequencies($"{title} {text}");
        var length = freqs.Values.Sum();
        _ftsDocs[key] = (collection, entryId, freqs, Math.Max(1, length));
        foreach (var term in freqs.Keys)
        {
            if (!_ftsInverted.TryGetValue(term, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                _ftsInverted[term] = set;
            }
            _ = set.Add(key);
        }
    }

    private void RemoveFtsDoc(string key)
    {
        if (!_ftsDocs.Remove(key, out var existing)) { return; }
        foreach (var term in existing.TermFreqs.Keys)
        {
            if (_ftsInverted.TryGetValue(term, out var set))
            {
                _ = set.Remove(key);
                if (set.Count == 0) { _ = _ftsInverted.Remove(term); }
            }
        }
    }

    private Dictionary<string, double>? QueryFtsScores(SovereignHome home, string? collection, HashSet<string> queryTokens)
    {
        _ = home;
        if (!_ftsAvailable || queryTokens.Count == 0 || _ftsDocs.Count == 0) { return null; }
        var totalDocs = _ftsDocs.Count;
        var avgLen = Math.Max(1.0, _ftsDocs.Values.Average(static d => d.Length));
        var rawScores = ScoreCandidatesBm25(collection, queryTokens, totalDocs, avgLen);
        if (rawScores.Count == 0) { return null; }
        var results = new Dictionary<string, double>(rawScores.Count, StringComparer.Ordinal);
        foreach (var (key, mag) in rawScores.OrderByDescending(static kv => kv.Value).Take(256))
        {
            results[key] = 0.05 + (0.95 * (mag / (1.0 + mag)));
        }
        return results;
    }

    private Dictionary<string, double> ScoreCandidatesBm25(string? collection, HashSet<string> queryTokens, int totalDocs, double avgLen)
    {
        const double k1 = 1.5;
        const double b = 0.75;
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var token in queryTokens)
        {
            if (!_ftsInverted.TryGetValue(token, out var postings) || postings.Count == 0) { continue; }
            var idf = Math.Log(1.0 + ((totalDocs - postings.Count + 0.5) / (postings.Count + 0.5)));
            foreach (var docKey in postings)
            {
                if (!_ftsDocs.TryGetValue(docKey, out var doc)) { continue; }
                if (!string.IsNullOrWhiteSpace(collection) && !string.Equals(doc.Collection, collection, StringComparison.Ordinal)) { continue; }
                if (!doc.TermFreqs.TryGetValue(token, out var tf)) { continue; }
                var norm = tf + (k1 * (1.0 - b + (b * (doc.Length / avgLen))));
                var contrib = idf * (tf * (k1 + 1.0) / norm);
                scores[docKey] = scores.GetValueOrDefault(docKey) + contrib;
            }
        }
        return scores;
    }

    private static Dictionary<string, int> TokenizeFrequencies(string text)
    {
        var freqs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text)) { return freqs; }
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (isWord && start < 0) { start = i; }
            else if (!isWord && start >= 0)
            {
                var token = text[start..i].ToLowerInvariant();
                freqs[token] = freqs.GetValueOrDefault(token) + 1;
                start = -1;
            }
        }
        return freqs;
    }
}
