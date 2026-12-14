namespace DigitalBrain.Graph;

/// <summary>
/// Pure topological &amp; fractal metrics over a <see cref="ResonanceArena"/> (<c>doc2 §2.3</c>):
/// greedy box-counting fractal dimension (<c>D_B = -slope(ln N(l_B) vs ln l_B)</c>) separated cleanly from hot CSR storage.
/// </summary>
internal static class FractalTopologyMetrics
{
    public static double ComputeBoxCountingDimension(
        int nodeCount,
        CsrKnotSlot[] nodes,
        SynapticEdge[] csrEdges,
        List<SynapticEdge>?[] deltaEdges,
        int sampleCap)
    {
        if (nodeCount < 3)
        {
            return 0.0;
        }

        var limit = sampleCap <= 0 ? nodeCount : Math.Min(nodeCount, Math.Max(64, sampleCap));
        Span<int> scales = [1, 2, 3, 4];
        Span<double> logL = stackalloc double[scales.Length];
        Span<double> logN = stackalloc double[scales.Length];
        var validPoints = 0;

        for (var s = 0; s < scales.Length; s++)
        {
            var boxes = CountGreedyBoxes(scales[s] - 1, limit, nodes, csrEdges, deltaEdges);
            if (boxes <= 0)
            {
                continue;
            }

            logL[validPoints] = Math.Log(scales[s]);
            logN[validPoints] = Math.Log(boxes);
            validPoints++;
        }

        return FitNegativeSlope(logL[..validPoints], logN[..validPoints]);
    }

    private static int CountGreedyBoxes(
        int radius,
        int count,
        CsrKnotSlot[] nodes,
        SynapticEdge[] csrEdges,
        List<SynapticEdge>?[] deltaEdges)
    {
        if (radius <= 0)
        {
            return count;
        }

        var uncovered = new bool[count];
        Array.Fill(uncovered, true);
        var remaining = count;
        var boxes = 0;
        var bfsQueue = new Queue<(int Node, int Dist)>();
        var seen = new bool[count];

        for (var start = 0; start < count && remaining > 0; start++)
        {
            if (!uncovered[start])
            {
                continue;
            }

            boxes++;
            Array.Clear(seen, 0, count);
            bfsQueue.Clear();
            bfsQueue.Enqueue((start, 0));
            seen[start] = true;

            while (bfsQueue.Count > 0)
            {
                var (u, d) = bfsQueue.Dequeue();
                if (uncovered[u])
                {
                    uncovered[u] = false;
                    remaining--;
                }

                if (d >= radius)
                {
                    continue;
                }

                var eStart = nodes[u].StaticEdgeStart;
                var eEnd = eStart + nodes[u].StaticEdgeCount;
                for (var e = eStart; e < eEnd; e++)
                {
                    var v = csrEdges[e].TargetIndex;
                    if (v < count && csrEdges[e].Weight > 0.05f && !seen[v])
                    {
                        seen[v] = true;
                        bfsQueue.Enqueue((v, d + 1));
                    }
                }

                var dList = deltaEdges[u];
                if (dList is not null)
                {
                    for (var idx = 0; idx < dList.Count; idx++)
                    {
                        var v = dList[idx].TargetIndex;
                        if (v < count && dList[idx].Weight > 0.05f && !seen[v])
                        {
                            seen[v] = true;
                            bfsQueue.Enqueue((v, d + 1));
                        }
                    }
                }
            }
        }

        return boxes;
    }

    private static double FitNegativeSlope(ReadOnlySpan<double> logL, ReadOnlySpan<double> logN)
    {
        if (logL.Length < 2)
        {
            return 0.0;
        }

        double meanX = 0, meanY = 0;
        for (var i = 0; i < logL.Length; i++)
        {
            meanX += logL[i];
            meanY += logN[i];
        }

        meanX /= logL.Length;
        meanY /= logL.Length;

        double num = 0, den = 0;
        for (var i = 0; i < logL.Length; i++)
        {
            var dx = logL[i] - meanX;
            num += dx * (logN[i] - meanY);
            den += dx * dx;
        }

        return den <= 1e-9 ? 0.0 : Math.Max(0.0, -num / den);
    }
}
