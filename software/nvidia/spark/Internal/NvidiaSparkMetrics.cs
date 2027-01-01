using System.Collections.Concurrent;

namespace Nvidia.Software.Spark.Internal;

internal sealed class NvidiaSparkMetrics
{
    private const int MaxEntries = 2000;
    private readonly ConcurrentQueue<SparkMetricEntryWire> _entries = new();
    private int _count;

    public void Record(SparkMetricEntryWire entry)
    {
        _entries.Enqueue(entry);
        var count = Interlocked.Increment(ref _count);
        while (count > MaxEntries && _entries.TryDequeue(out _))
        {
            count = Interlocked.Decrement(ref _count);
        }
    }

    public SparkResetResponseWire Reset()
    {
        while (_entries.TryDequeue(out _))
        {
            Interlocked.Decrement(ref _count);
        }

        return new SparkResetResponseWire(true, 0);
    }

    public SparkMetricsResponseWire Snapshot(int limit = 2000)
    {
        var clamped = Math.Clamp(limit, 1, MaxEntries);
        var all = _entries.ToArray();
        var items = all.Length <= clamped ? all : all[^clamped..];

        var byModelAccum = new Dictionary<string, (int Req, int Err, int Prompt, int Comp, int Total, int Tools, List<double> Tps, List<double> Ttft)>(StringComparer.OrdinalIgnoreCase);
        var totPrompt = 0;
        var totComp = 0;
        var totTokens = 0;
        var totTools = 0;

        foreach (var item in items)
        {
            totPrompt += item.PromptTokens;
            totComp += item.CompletionTokens;
            totTokens += item.TotalTokens;
            totTools += item.ToolCallsCount;

            if (!byModelAccum.TryGetValue(item.Model, out var cur))
            {
                cur = (0, 0, 0, 0, 0, 0, [], []);
            }

            cur.Req++;
            if (item.Status >= 400) { cur.Err++; }
            cur.Prompt += item.PromptTokens;
            cur.Comp += item.CompletionTokens;
            cur.Total += item.TotalTokens;
            cur.Tools += item.ToolCallsCount;
            if (item.TokPerSec is { } tps) { cur.Tps.Add(tps); }
            if (item.TtftMs is { } ttft) { cur.Ttft.Add(ttft); }
            byModelAccum[item.Model] = cur;
        }

        var byModel = new Dictionary<string, SparkModelMetricAggregateWire>(byModelAccum.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, v) in byModelAccum)
        {
            byModel[key] = new SparkModelMetricAggregateWire(
                v.Req,
                v.Err,
                v.Prompt,
                v.Comp,
                v.Total,
                v.Tools,
                v.Tps.Count > 0 ? Math.Round(v.Tps.Average(), 2) : null,
                v.Ttft.Count > 0 ? Math.Round(v.Ttft.Average(), 2) : null);
        }

        return new SparkMetricsResponseWire(items.Length, totPrompt, totComp, totTokens, totTools, byModel, items);
    }
}
