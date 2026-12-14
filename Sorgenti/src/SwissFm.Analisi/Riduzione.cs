namespace SwissFm.Analisi;

/// <summary>
/// What is left of a series after the reduction: the positions (in the series given) of the points kept, in order; the positions that START a stretch
/// (the line is not drawn from the point before them: a hole stays a hole); whether anything was removed.
/// </summary>
public sealed record RisultatoRiduzione(string Metodo, IReadOnlyList<int> Indici, IReadOnlyList<int> InizioTratto, int Tratti, int PuntiTotali, bool Ridotto);

/// <summary>
/// v0.4.39 · «riduzione v1» (design 21.6): fewer points for a chart, keeping the peaks. The method is «Largest-Triangle-Three-Buckets» (S. Steinarsson, 2013),
/// written here from its published description: the first and the last point are kept; the others are split in n − 2 groups of equal width; from each group the point
/// is kept that makes the largest triangle with the point chosen before it and the mean of the next group (for the last group: the last point).
/// Only points that were read are returned, never a mean. Pure. Used for charts only: exports and the reading interface are never reduced.
/// </summary>
public static class Riduzione
{
    /// <summary>The positions kept of a series in time order, at most «n» (n ≥ 2). A series with at most n points is returned whole.</summary>
    public static int[] Lttb(IReadOnlyList<(long X, long Y)> punti, int n) => Lttb(punti, 0, punti.Count, n);

    private static int[] Lttb(IReadOnlyList<(long X, long Y)> p, int start, int count, int n)
    {
        if (n < 2) throw new ArgumentOutOfRangeException(nameof(n), "At least two points.");
        if (count <= n) { var all = new int[count]; for (int i = 0; i < count; i++) all[i] = start + i; return all; }
        if (n == 2) return new[] { start, start + count - 1 };
        var kept = new int[n];
        kept[0] = start;
        double every = (double)(count - 2) / (n - 2);
        long x0 = p[start].X;
        int a = 0;   // position (relative to «start») of the point chosen last
        for (int i = 0; i < n - 2; i++)
        {
            // the mean of the NEXT group (for the last group it is the last point alone)
            int nextFrom = (int)Math.Floor((i + 1) * every) + 1, nextTo = Math.Min((int)Math.Floor((i + 2) * every) + 1, count);
            double meanX = 0, meanY = 0; int m = nextTo - nextFrom;
            for (int j = nextFrom; j < nextTo; j++) { meanX += p[start + j].X - x0; meanY += p[start + j].Y; }
            meanX /= m; meanY /= m;
            // this group
            int from = (int)Math.Floor(i * every) + 1, to = (int)Math.Floor((i + 1) * every) + 1;
            double ax = p[start + a].X - x0, ay = p[start + a].Y;
            double best = -1; int chosen = from;
            for (int j = from; j < to; j++)
            {
                double area = Math.Abs((ax - meanX) * (p[start + j].Y - ay) - (ax - (p[start + j].X - x0)) * (meanY - ay));   // twice the area: the factor does not change the choice
                if (area > best) { best = area; chosen = j; }   // of equal areas the earliest point wins
            }
            kept[i + 1] = start + chosen;
            a = chosen;
        }
        kept[n - 1] = start + count - 1;
        return kept;
    }

    /// <summary>
    /// The series is cut in stretches where two consecutive points are more than «distanzaMassima» apart (X in any unit, for example ticks); each stretch is reduced
    /// alone. The n points are shared among the stretches: each gets its first and last point (a stretch of one point: that point), the rest in proportion to the
    /// points left. With more than n/2 stretches the first and last of each are kept and the result has MORE than n points (the real number is in the result).
    /// </summary>
    public static RisultatoRiduzione PerTratti(IReadOnlyList<(long X, long Y)> punti, int n, long distanzaMassima)
    {
        if (n < 2) throw new ArgumentOutOfRangeException(nameof(n), "At least two points.");
        int count = punti.Count;
        var starts = new List<int>();
        for (int i = 0; i < count; i++) if (i == 0 || punti[i].X - punti[i - 1].X > distanzaMassima) starts.Add(i);
        var kept = new List<int>(Math.Min(count, n));
        var first = new List<int>(starts.Count);
        if (count <= n)
        {
            for (int i = 0; i < count; i++) kept.Add(i);
            return new RisultatoRiduzione(Regole.MetodoRiduzione, kept, starts, starts.Count, count, false);
        }
        int segments = starts.Count;
        var length = new int[segments]; var least = new int[segments];
        long sumLeast = 0, spare = 0;
        for (int s = 0; s < segments; s++)
        {
            length[s] = (s + 1 < segments ? starts[s + 1] : count) - starts[s];
            least[s] = Math.Min(length[s], 2);
            sumLeast += least[s]; spare += length[s] - least[s];
        }
        long extra = Math.Max(0, n - sumLeast);
        for (int s = 0; s < segments; s++)
        {
            int quota = least[s] + (spare > 0 ? (int)(extra * (length[s] - least[s]) / spare) : 0);
            first.Add(kept.Count);
            kept.AddRange(Lttb(punti, starts[s], length[s], Math.Max(quota, 2)));
        }
        // «first» holds positions in «kept»: turned into positions of the series
        var firstIndex = first.Select(i => kept[i]).ToList();
        return new RisultatoRiduzione(Regole.MetodoRiduzione, kept, firstIndex, segments, count, kept.Count < count);
    }
}
