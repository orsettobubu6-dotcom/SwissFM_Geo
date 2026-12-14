namespace SwissFm.Analisi;

/// <summary>DEV: conservative totals. No interpolation or attribution across period boundaries.
/// The original readings and historical totals v1 are not modified.</summary>
public sealed record IndiceQualificato(IndiceSegmentato Indice, QualitaLettura Qualita);
public sealed record TotaleSegmentato(string Metodo, DateTime DaUtc, DateTime AUtc,
    decimal ConsumoNotoMilli, long CoperturaTicks, long DurataTicks, int IntervalliContati,
    int IntervalliEsclusi, bool Completo, decimal? TotaleMilli);
public static class TotaliSegmentati
{
    public const string Metodo = "totali segmentati dev v1";
    public static TotaleSegmentato Calcola(IEnumerable<IndiceQualificato> indici, DateTime da, DateTime a,
        TimeSpan massimoIntervallo, long? moduloMilli = null, LimitiOrari limiti = default)
    {
        if (da.Kind != DateTimeKind.Utc || a.Kind != DateTimeKind.Utc || a <= da || massimoIntervallo <= TimeSpan.Zero)
            throw new ArgumentException("Intervallo UTC e durata massima positivi obbligatori.");
        if (limiti.MinMilli is < 0 || limiti.MaxMilli is < 0 || (limiti.MinMilli is long min && limiti.MaxMilli is long max && min > max))
            throw new ArgumentException("Limiti orari non validi.");
        var serie = indici.OrderBy(x => x.Indice.Utc).ToArray();
        var delta = SegmentiContatore.Calcola(serie.Select(x => x.Indice), moduloMilli);
        decimal sum = 0; long ticks = 0; int counted = 0, excluded = 0;
        for (int i = 0; i < delta.Count; i++)
        {
            var d = delta[i];
            if (d.A.Utc <= da || d.Da.Utc >= a) continue;
            long elapsed = (d.A.Utc - d.Da.Utc).Ticks;
            if (d.Da.Utc < da || d.A.Utc > a || elapsed > massimoIntervallo.Ticks ||
                serie[i].Qualita != QualitaLettura.Valida || serie[i+1].Qualita != QualitaLettura.Valida ||
                d.Milli is not long v ||
                (limiti.MinMilli is long lo && (Int128)v * TimeSpan.TicksPerHour < (Int128)lo * elapsed) ||
                (limiti.MaxMilli is long hi && (Int128)v * TimeSpan.TicksPerHour > (Int128)hi * elapsed))
            { excluded++; continue; }
            sum += v; ticks += elapsed; counted++;
        }
        long durata = (a-da).Ticks;
        bool complete = ticks == durata && excluded == 0;
        return new(Metodo,da,a,sum,ticks,durata,counted,excluded,complete,complete ? sum : null);
    }
}
