namespace SwissFm.Analisi;

/// <summary>The energy measured in one hour (kWh), or «non calcolabile» with the reason. «OraUtc» is the start of the hour.</summary>
public sealed record MisuraOraria(DateTime OraUtc,decimal? Kwh,string? Motivo);

/// <summary>
/// v0.4.33 · Measured energy of one hour (design, section 13), no interpolation. The hour is [oraUtc, oraUtc + 1 h); T is the expected interval of the sensor.
/// Cumulative meter (kWh): last reading at or before the end of the hour minus last reading at or before its start, each not older than 2·T
/// (measured from the end, respectively the start, of the hour); a missing reading or a negative difference: not computable. Prudent reading:
/// if both ends find the SAME reading (nothing was read inside the hour) the hour is not computable either, never a zero.
/// Instantaneous power (kW, or W converted to kW): mean of the readings inside the hour times one hour, only if the coverage of the hour by
/// «copertura v1» (whole hour as the period) is at least 50 %; otherwise not computable. Only the readings handed in are used (the caller passes the valid ones for «solo valide»).
/// </summary>
public static class EnergiaOraria
{
    private static void ControllaOra(DateTime ora)
    {
        if (ora.Minute != 0 || ora.Second != 0 || ora.Millisecond != 0 || ora.Ticks % TimeSpan.TicksPerSecond != 0)
            throw new ArgumentException("The start of an hour must be a whole hour.", nameof(ora));
    }

    public static MisuraOraria DaContatore(IReadOnlyList<(DateTime Utc,long Milli)> letture,DateTime oraUtc,int intervalloSecondi)
    {
        var sorted = Copertura.Ordinate(letture);
        return Contatore(sorted, Regole.Utc(oraUtc), intervalloSecondi);
    }

    public static MisuraOraria DaPotenza(IReadOnlyList<(DateTime Utc,long Milli)> letture,DateTime oraUtc,int intervalloSecondi,bool inWatt)
    {
        var sorted = Copertura.Ordinate(letture);
        return Potenza(sorted, Regole.Utc(oraUtc), intervalloSecondi, inWatt);
    }

    /// <summary>The measure of every hour in «ore» (sorted once).</summary>
    public static IReadOnlyList<MisuraOraria> Serie(IReadOnlyList<(DateTime Utc,long Milli)> letture,bool contatore,bool inWatt,int intervalloSecondi,IEnumerable<DateTime> ore)
    {
        Regole.ControllaIntervallo(intervalloSecondi);
        var sorted = Copertura.Ordinate(letture);
        var list = new List<MisuraOraria>();
        foreach (var h in ore) list.Add(contatore ? Contatore(sorted, Regole.Utc(h), intervalloSecondi) : Potenza(sorted, Regole.Utc(h), intervalloSecondi, inWatt));
        return list;
    }

    private static int UltimoFino(IReadOnlyList<(DateTime Utc,long Milli)> sorted, DateTime limit)
    {
        int lo = 0, hi = sorted.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (sorted[mid].Utc <= limit) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found;
    }

    private static MisuraOraria Contatore(IReadOnlyList<(DateTime Utc,long Milli)> sorted, DateTime hour, int t)
    {
        Regole.ControllaIntervallo(t);
        ControllaOra(hour);
        var end = hour.AddHours(1);
        long window = (long)t * Regole.FattoreTolleranza;
        int ie = UltimoFino(sorted, end), isx = UltimoFino(sorted, hour);
        if (ie < 0 || isx < 0) return new MisuraOraria(hour, null, "Manca una lettura del contatore all'inizio o alla fine dell'ora.");
        if (Regole.Secondi(sorted[ie].Utc, end) > window) return new MisuraOraria(hour, null, "L'ultima lettura prima della fine dell'ora è troppo vecchia.");
        if (Regole.Secondi(sorted[isx].Utc, hour) > window) return new MisuraOraria(hour, null, "L'ultima lettura prima dell'inizio dell'ora è troppo vecchia.");
        if (ie == isx) return new MisuraOraria(hour, null, "Nessuna lettura del contatore dentro l'ora.");
        long diff = sorted[ie].Milli - sorted[isx].Milli;
        if (diff < 0) return new MisuraOraria(hour, null, "Il contatore è tornato indietro nell'ora.");
        return new MisuraOraria(hour, diff / 1000m, null);
    }

    private static MisuraOraria Potenza(IReadOnlyList<(DateTime Utc,long Milli)> sorted, DateTime hour, int t, bool inWatt)
    {
        Regole.ControllaIntervallo(t);
        ControllaOra(hour);
        var end = hour.AddHours(1);
        int before = UltimoFino(sorted, hour.AddTicks(-1));
        var slice = new List<(DateTime Utc, long Milli)>();
        if (before >= 0) slice.Add(sorted[before]);
        int firstIn = before + 1;
        long sum = 0; int n = 0;
        for (int i = firstIn; i < sorted.Count && sorted[i].Utc < end; i++) { slice.Add(sorted[i]); sum += sorted[i].Milli; n++; }
        // the whole hour is the period: the first reading ever and the date of service are not allowed to shorten it
        var cov = Copertura.Calcola(slice, default, hour, end, end, t, null, hour, null);
        if (!cov.Calcolabile || cov.CoperturaPct is not decimal pct || pct < Regole.CoperturaMinimaPct)
            return new MisuraOraria(hour, null, "Le letture coprono meno del " + Regole.CoperturaMinimaPct.ToString(System.Globalization.CultureInfo.InvariantCulture) + " % dell'ora.");
        if (n == 0) return new MisuraOraria(hour, null, "Nessuna lettura dentro l'ora.");
        decimal meanUnit = sum / (decimal)n / 1000m;                 // kW or W
        return new MisuraOraria(hour, inWatt ? meanUnit / 1000m : meanUnit, null);
    }
}
