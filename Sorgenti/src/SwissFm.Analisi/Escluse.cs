namespace SwissFm.Analisi;

/// <summary>The basis written next to a result on excluded readings.</summary>
public sealed record BaseEscluse(DateTime DaUtc,DateTime AUtc,long LettureTotali,long LettureValide,long LettureEscluse,string Metodo,ConteggioOra Ora=default);

/// <summary>Excluded readings of one Swiss local day («Giorno» = aaaa-mm-gg).</summary>
public sealed record GiornoEscluse(string Giorno,long Escluse,long DaVerificare,long Rifiutate);

/// <summary>The longest run of consecutive excluded readings (no valid reading between them): how many, first and last instant.</summary>
public sealed record SerieEscluse(int Numero,DateTime InizioUtc,DateTime FineUtc);

public sealed record RisultatoEscluse(
    BaseEscluse Base,
    bool Calcolabile,
    string? Motivo,
    string Metodo,
    long LettureTotali,
    long LettureValide,
    long DaVerificare,
    long Rifiutate,
    decimal? QuotaEscluse,
    IReadOnlyList<(string Motivo,long Letture)> PerMotivo,
    IReadOnlyList<GiornoEscluse> PerGiorno,
    IReadOnlyList<long> PerOra,
    SerieEscluse? SeriePiuLunga,
    long? MinimoMilli,
    long? MassimoMilli,
    long? MedianoMilli)
{
    public long Escluse => DaVerificare + Rifiutate;
}

public sealed record GiornoScarti(string Giorno,long Totale,IReadOnlyList<(string Motivo,long Scarti)> PerMotivo);
public sealed record RisultatoScarti(DateTime DaUtc,DateTime AUtc,string Metodo,long Totale,IReadOnlyList<(string Motivo,long Scarti)> PerMotivo,IReadOnlyList<GiornoScarti> PerGiorno);

/// <summary>
/// v0.4.33 · «escluse v1» (design, section 11): statistics on the readings that are NOT valid, family «ESCLUSE». Pure: same input, same result.
/// Always computable (zero excluded readings is a certain result) as soon as the period has begun. Days and hours are Swiss local time.
/// The median is the 50th percentile by the nearest-rank method (the lower middle value when the count is even): always a value that was read.
/// </summary>
public static class Escluse
{
    /// <param name="tutte">Readings of any quality of ONE sensor (any order; those outside the period are ignored).</param>
    /// <param name="fuso">The Swiss time zone, given by the caller (the library never looks at the system for it).</param>
    public static RisultatoEscluse Calcola(IReadOnlyList<Lettura> tutte,DateTime da,DateTime a,DateTime adesso,TimeZoneInfo fuso)
    {
        da = Regole.Utc(da);
        var end = Regole.Utc(a < adesso ? a : adesso);
        string metodo = Regole.MetodoEscluse;
        var perMotivo0 = MotiviEsclusione.Tutti.Select(m => (m, 0L)).ToList();
        if (end <= da)
        {
            var b0 = new BaseEscluse(da, end > da ? end : da, 0, 0, 0, metodo);
            return new RisultatoEscluse(b0, false, "Il periodo scelto non è ancora cominciato.", metodo, 0, 0, 0, 0, null, perMotivo0, Array.Empty<GiornoEscluse>(),
                new long[24], null, null, null, null);
        }
        var all = Utilita.Prepara(tutte).Where(r => r.Utc >= da && r.Utc < end).ToArray();
        var oraCount = Utilita.ContaOra(all, da, end);   // v0.4.34 · readings of the period that have the instant of arrival (design 15.1)
        long valid = 0, suspect = 0, rejected = 0;
        var byReason = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (string m in MotiviEsclusione.Tutti) byReason[m] = 0;
        var perHour = new long[24];
        var days = new SortedDictionary<string, long[]>(StringComparer.Ordinal);   // day -> [excluded, suspect, rejected]
        // every local day touched by the period appears, also with zeros (a zero is certain here)
        for (var d = Utilita.DaLocale(da, fuso).Date; d <= Utilita.DaLocale(end.AddTicks(-1), fuso).Date; d = d.AddDays(1)) days[Utilita.NomeGiorno(d)] = new long[3];
        var values = new List<long>();
        int run = 0, bestRun = 0; DateTime runStart = default, runEnd = default, bestStart = default, bestEnd = default;
        foreach (var r in all)
        {
            if (r.Qualita == QualitaLettura.Valida) { valid++; run = 0; continue; }
            var local = Utilita.DaLocale(r.Utc, fuso);
            if (r.Qualita == QualitaLettura.DaVerificare) suspect++; else rejected++;
            string reason = string.IsNullOrEmpty(r.Motivo) ? MotiviEsclusione.NonRegistrato : r.Motivo!;
            byReason[reason] = byReason.TryGetValue(reason, out long c) ? c + 1 : 1;
            perHour[local.Hour]++;
            var day = days[Utilita.NomeGiorno(local.Date)];
            day[0]++; day[r.Qualita == QualitaLettura.DaVerificare ? 1 : 2]++;
            values.Add(r.Milli);
            if (run == 0) runStart = r.Utc;
            run++; runEnd = r.Utc;
            if (run > bestRun) { bestRun = run; bestStart = runStart; bestEnd = runEnd; }   // the earliest of equally long runs wins
        }
        long excluded = suspect + rejected, total = valid + excluded;
        decimal? share = total > 0 ? Math.Round(100m * excluded / total, 1, MidpointRounding.AwayFromZero) : null;
        var reasons = MotiviEsclusione.Tutti.Select(m => (m, byReason[m])).ToList();
        foreach (var extra in byReason.Keys.Where(k => !MotiviEsclusione.Tutti.Contains(k)).OrderBy(k => k, StringComparer.Ordinal)) reasons.Add((extra, byReason[extra]));
        long? min = null, max = null, median = null;
        if (values.Count > 0)
        {
            var sorted = values.OrderBy(x => x).ToArray();
            min = sorted[0]; max = sorted[^1]; median = Utilita.PercentileRangoPiuVicino(sorted, 50);
        }
        var bas = new BaseEscluse(da, end, total, valid, excluded, metodo, oraCount);
        return new RisultatoEscluse(bas, true, null, metodo, total, valid, suspect, rejected, share, reasons,
            days.Select(kv => new GiornoEscluse(kv.Key, kv.Value[0], kv.Value[1], kv.Value[2])).ToList(), perHour,
            bestRun > 0 ? new SerieEscluse(bestRun, Regole.Utc(bestStart), Regole.Utc(bestEnd)) : null, min, max, median);
    }

    /// <summary>Discarded messages (not readings) in [da, a) by the instant of arrival: count per reason and per Swiss day. Always computable.</summary>
    public static RisultatoScarti CalcolaScarti(IReadOnlyList<(DateTime RicevutoUtc,string Motivo)> scarti,DateTime da,DateTime a,DateTime adesso,TimeZoneInfo fuso)
    {
        da = Regole.Utc(da);
        var end = Regole.Utc(a < adesso ? a : adesso);
        var grouped = new List<(DateTime OraUtc, string Motivo, long Numero)>();
        foreach (var s in scarti)
            if (s.RicevutoUtc >= da && s.RicevutoUtc < end) grouped.Add((s.RicevutoUtc, s.Motivo, 1));
        return CalcolaScartiPerOra(grouped, da, a, adesso, fuso);
    }

    /// <summary>
    /// v0.4.34 (minacce M2) · The same result from discards ALREADY counted per hour of arrival and reason (the archive groups them in SQL, so the register is never
    /// loaded row by row). The rows must all belong to [da, min(a, adesso)); an hour of the Swiss zone never straddles two Swiss days (offsets are whole hours).
    /// </summary>
    public static RisultatoScarti CalcolaScartiPerOra(IReadOnlyList<(DateTime OraUtc,string Motivo,long Numero)> perOra,DateTime da,DateTime a,DateTime adesso,TimeZoneInfo fuso)
    {
        da = Regole.Utc(da);
        var end = Regole.Utc(a < adesso ? a : adesso);
        var total = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (string m in MotiviScarto.Tutti) total[m] = 0;
        var days = new SortedDictionary<string, Dictionary<string, long>>(StringComparer.Ordinal);
        if (end > da)
            for (var d = Utilita.DaLocale(da, fuso).Date; d <= Utilita.DaLocale(end.AddTicks(-1), fuso).Date; d = d.AddDays(1))
            {
                var z = new Dictionary<string, long>(StringComparer.Ordinal);
                foreach (string m in MotiviScarto.Tutti) z[m] = 0;
                days[Utilita.NomeGiorno(d)] = z;
            }
        long n = 0;
        foreach (var s in perOra)
        {
            n += s.Numero;
            total[s.Motivo] = total.TryGetValue(s.Motivo, out long c) ? c + s.Numero : s.Numero;
            string key = Utilita.NomeGiorno(Utilita.DaLocale(s.OraUtc, fuso).Date);
            if (!days.TryGetValue(key, out var z)) { z = new Dictionary<string, long>(StringComparer.Ordinal); foreach (string m in MotiviScarto.Tutti) z[m] = 0; days[key] = z; }
            z[s.Motivo] = z.TryGetValue(s.Motivo, out long k) ? k + s.Numero : s.Numero;
        }
        List<(string, long)> Ordered(Dictionary<string, long> dict)
        {
            var list = MotiviScarto.Tutti.Select(m => (m, dict[m])).ToList();
            foreach (var extra in dict.Keys.Where(k => !MotiviScarto.Tutti.Contains(k)).OrderBy(k => k, StringComparer.Ordinal)) list.Add((extra, dict[extra]));
            return list;
        }
        return new RisultatoScarti(da, end > da ? end : da, Regole.MetodoEscluse, n, Ordered(total),
            days.Select(kv => new GiornoScarti(kv.Key, kv.Value.Values.Sum(), Ordered(kv.Value))).ToList());
    }
}
