namespace SwissFm.Analisi;

/// <summary>v0.4.40 (design 22.1) · One step of a counter: from the first reading of a certain increment to the second, as high as the consumption per hour (thousandths of the unit per hour).</summary>
public readonly record struct Gradino(DateTime DaUtc, DateTime AUtc, long MilliAllOra, long AumentoMilli)
{
    public long Secondi => Regole.Secondi(DaUtc, AUtc);
}

/// <summary>The steps of a window, how many there were before the reduction, and what was NOT drawn (counted, never hidden).</summary>
public sealed record RisultatoGradini(string Metodo, IReadOnlyList<Gradino> Gradini, int GradiniTotali, bool Ridotto, int SuBuco, int Cali, int FuoriLimite, int DopoCalo);

/// <summary>Minimum, mean and maximum of the valid readings of a window (thousandths; the mean in the unit, three decimals); all null without readings.</summary>
public readonly record struct StatisticheFinestra(long Letture, long? MinMilli, decimal? Media, long? MaxMilli);

/// <summary>
/// v0.4.40 (design 22.1, 22.2) · The pure calculations of a tile of the view «Grafici»: «tessera v1» (statistics of the window), «gradini v1» (a counter drawn as consumption
/// per hour from the certain increments of «contatore v1») and «curva del modello v1» (the hourly steps of the model that touch a window). Nothing here changes a reading.
/// </summary>
public static class Tessera
{
    public const string Metodo = "tessera v1";
    public const string MetodoGradini = "gradini v1";
    public const string MetodoCurva = "curva del modello v1";
    public const string EtichettaModello = "Previsto dal modello (anno tipo)";
    /// <summary>The periods of the view: code, seconds, words.</summary>
    public static readonly (string Codice, int Secondi, string Nome)[] Periodi =
    {
        ("15m", 900, "15 minuti"), ("1h", 3600, "1 ora"), ("6h", 21600, "6 ore"), ("24h", 86400, "24 ore"), ("7g", 604800, "7 giorni")
    };
    public const string PeriodoPredefinito = "1h";
    public const int PuntiPredefiniti = 240, PuntiMinimi = 20, PuntiMassimi = 500, OgniSecondi = 5;

    /// <summary>The hourly rate of an increment: thousandths per hour, rounded away from zero (increment × 3600 / seconds).</summary>
    public static long AllOra(long aumentoMilli, long secondi)
        => secondi <= 0 ? 0 : (long)Math.Round((decimal)aumentoMilli * 3600m / secondi, 0, MidpointRounding.AwayFromZero);

    /// <summary>
    /// «gradini v1» · The steps of a counter in the window (da, a]: one for every CERTAIN increment of «contatore v1» (valid readings, hourly limits included) whose two readings
    /// are at most 2·T apart and that touches the window. Increments on a hole, decreases, increments outside the limit or after a decrease are not drawn: they are counted
    /// (those whose second reading falls in the window). More steps than «massimo»: consecutive steps are joined (<see cref="Unisci"/>).
    /// </summary>
    public static RisultatoGradini Gradini(IReadOnlyList<Lettura> tutte, int intervalloSecondi, LimitiOrari limiti, DateTime da, DateTime a, int massimo)
    {
        da = Regole.Utc(da); a = Regole.Utc(a);
        var steps = new List<Gradino>();
        int hole = 0, drops = 0, outside = 0, after = 0;
        foreach (var x in Contatore.Aumenti(tutte, true, intervalloSecondi, limiti))
        {
            if (x.AUtc <= da || x.DaUtc >= a) continue;
            bool counted = x.AUtc <= a;   // what is not drawn is counted once, where its second reading falls
            switch (x.Classe)
            {
                case ClasseAumento.Calo: if (counted) drops++; break;
                case ClasseAumento.FuoriLimite: if (counted) outside++; break;
                case ClasseAumento.DopoCalo: if (counted) after++; break;
                default:
                    if (x.SuBuco) { if (counted) hole++; }
                    else if (x.Secondi > 0) steps.Add(new Gradino(x.DaUtc, x.AUtc, AllOra(x.Milli, x.Secondi), x.Milli));
                    break;
            }
        }
        var shown = Unisci(steps, massimo);
        return new RisultatoGradini(MetodoGradini, shown, steps.Count, shown.Count < steps.Count, hole, drops, outside, after);
    }

    /// <summary>
    /// Joins consecutive steps so that about «massimo» are left: groups of k = ceil(n / massimo) steps, never across an empty space (a step joins the previous one only if it
    /// starts exactly where that one ends). A joined step is the sum of the increments over the sum of the times: the true mean consumption of that stretch.
    /// </summary>
    public static IReadOnlyList<Gradino> Unisci(IReadOnlyList<Gradino> gradini, int massimo)
    {
        if (massimo < 1) throw new ArgumentOutOfRangeException(nameof(massimo));
        if (gradini.Count <= massimo) return gradini;
        int k = (gradini.Count + massimo - 1) / massimo;
        var list = new List<Gradino>();
        int i = 0;
        while (i < gradini.Count)
        {
            var first = gradini[i]; var last = first; long sum = first.AumentoMilli; int n = 1;
            while (n < k && i + n < gradini.Count && gradini[i + n].DaUtc == last.AUtc) { last = gradini[i + n]; sum += last.AumentoMilli; n++; }
            list.Add(n == 1 ? first : new Gradino(first.DaUtc, last.AUtc, AllOra(sum, Regole.Secondi(first.DaUtc, last.AUtc)), sum));
            i += n;
        }
        return list;
    }

    /// <summary>Minimum, mean (arithmetic, three decimals, as «min-media-max v1») and maximum of the valid readings inside [da, a].</summary>
    public static StatisticheFinestra Statistiche(IEnumerable<(DateTime Utc, long Milli)> valide, DateTime da, DateTime a)
    {
        long n = 0, min = long.MaxValue, max = long.MinValue; decimal sum = 0;
        foreach (var (t, v) in valide)
        {
            if (t < da || t > a) continue;
            n++; sum += v; if (v < min) min = v; if (v > max) max = v;
        }
        return n == 0 ? new StatisticheFinestra(0, null, null, null) : new StatisticheFinestra(n, min, Math.Round(sum / n / 1000m, 3, MidpointRounding.AwayFromZero), max);
    }

    /// <summary>
    /// «curva del modello v1» · For every whole UTC hour that touches the window [da, a): the start of the hour and the value of the model for it times «fattore»
    /// (1 for kWh per hour and for kW, 1000 for W). Where the model has no value the value is null: nothing is drawn there, nothing is interpolated.
    /// </summary>
    public static IReadOnlyList<(DateTime OraUtc, decimal? Valore)> CurvaModello(Func<DateTime, decimal?> modello, DateTime da, DateTime a, decimal fattore)
    {
        da = Regole.Utc(da); a = Regole.Utc(a);
        var list = new List<(DateTime, decimal?)>();
        if (a <= da) return list;
        long h = TimeSpan.TicksPerHour;
        for (long t = da.Ticks / h * h; t < a.Ticks; t += h)
        {
            var hour = new DateTime(t, DateTimeKind.Utc);
            list.Add((hour, modello(hour) is decimal v ? v * fattore : null));
        }
        return list;
    }
}
