namespace SwissFm.Analisi;

/// <summary>The readings of one sensor of a model: its kind (cumulative meter in kWh, or instantaneous power in kW or W), its expected interval and ALL its readings of any quality.</summary>
public sealed record DatiMisura(bool Contatore,bool InWatt,int IntervalloSecondi,IReadOnlyList<Lettura> Letture);

public sealed record BaseConfronto(DateTime DaUtc,DateTime AUtc,int OreDelPeriodo,int OreUsate,decimal? QuotaOrePct,bool OraLegale,string Metodo,ConteggioOra Ora=default);

/// <summary>Measured energy, model energy on the SAME hours, difference in kWh and in percent of the model (null if the model is zero).</summary>
public sealed record TotaliConfronto(decimal MisuratoKwh,decimal ModelloKwh,decimal ScartoKwh,decimal? ScartoPct);

/// <summary>Statistics of the hourly difference (measured − model). Nearest-rank percentiles; mean rounded to three decimals.</summary>
public sealed record StatisticheScarto(int Ore,decimal? Media,decimal? Mediana,decimal? P10,decimal? P90,int OreSopra,int OreSotto,int OreUguali);

/// <summary>The statistics for all the hours used, for those without any excluded reading and for those that contain at least one.</summary>
public sealed record ScartoOrario(StatisticheScarto OreUsate,StatisticheScarto OreSenzaEscluse,StatisticheScarto OreConEscluse);

public sealed record GiornoConfronto(string Giorno,int OreDelGiorno,int OreUsate,bool Calcolabile,string? Motivo,TotaliConfronto? Totale,TotaliConfronto? Parziale,int OreConEscluse);

/// <summary>One of the two calculations. «Totale» is null below 50 % of the hours; «TotaleParziale» then holds what was found (null if nothing was).</summary>
public sealed record SerieConfronto(string Etichetta,int OreDelPeriodo,int OreUsate,bool Calcolabile,bool Parziale,string? Motivo,TotaliConfronto? Totale,TotaliConfronto? TotaleParziale,
    IReadOnlyList<GiornoConfronto> PerGiorno,ScartoOrario Scarto);

/// <summary>Effect of the excluded readings: «tutte le letture» − «solo valide». The two calculations may use different hours: said in the sentence.</summary>
public sealed record EffettoConfronto(bool Calcolabile,string? Motivo,int? OreUsate,decimal? ScartoKwh,decimal? ScartoPctPunti);

public sealed record RisultatoConfronto(string Metodo,BaseConfronto Base,SerieConfronto SoloValide,SerieConfronto Tutte,EffettoConfronto Effetto,int OreConEscluse,IReadOnlyList<string> Limiti)
{
    /// <summary>
    /// v0.4.42 (design 24.2) · The hourly pairs «solo valide» this result was built from: every whole hour of the period, the model value and the measured energy (null where it is not
    /// computable). Exposed so that «verdetto v1» reuses the hour rules of «confronto v1» instead of repeating them; no number of this result depends on it.
    /// </summary>
    public IReadOnlyList<CoppiaOraria> OreSoloValide { get; init; } = Array.Empty<CoppiaOraria>();
    /// <summary>v0.4.43.2 (phase H.1) · For each sensor of the model, in the order of the model, the hours of the period with a computable energy «solo valide» of THAT sensor alone (coverage of a single pair sensor ↔ model). No number of the result depends on it.</summary>
    public IReadOnlyList<int> OreMisuratePerSerie { get; init; } = Array.Empty<int>();
}

/// <summary>v0.4.42 (design 24.2) · One whole UTC hour of «confronto v1»: the model (kWh, typical year) and the measured energy «solo valide» (kWh), null when not computable.</summary>
public sealed record CoppiaOraria(DateTime OraUtc, decimal ModelloKwh, decimal? MisuratoKwh);

/// <summary>
/// v0.4.33 · «confronto v1» (design, section 13), family «RAFFRONTO». Measured energy of the sensors of a model against the model on the SAME hours.
/// (The static class is called ConfrontoModello because <see cref="Confronto"/> is already the enum of the thresholds.)
/// Hours: the whole UTC hours inside [da, min(a, adesso)). An hour is measured only if EVERY sensor of the model has a computable energy for it
/// (the energy is their sum); otherwise it is not used, in that calculation. Two calculations: «solo valide» (valid readings only) and «tutte le letture».
/// Below 50 % of the hours used the total is «non calcolabile» and what was found is «parziale»; the same rule holds for each Swiss local day, on the hours of that day.
/// Percentages of the difference are rounded to one decimal (away from zero), kWh statistics to three; the totals are exact sums.
/// </summary>
public static class ConfrontoModello
{
    public const string EtichettaValide = "solo valide";
    public const string EtichettaTutte = "tutte le letture";

    /// <summary>The start of every whole UTC hour inside [da, min(a, adesso)).</summary>
    public static IReadOnlyList<DateTime> Ore(DateTime da, DateTime a, DateTime adesso)
    {
        var cut = Regole.Utc(a < adesso ? a : adesso);
        da = Regole.Utc(da);
        long h = TimeSpan.TicksPerHour;
        long first = (da.Ticks + h - 1) / h * h;
        var list = new List<DateTime>();
        for (long t = first; t + h <= cut.Ticks; t += h) list.Add(new DateTime(t, DateTimeKind.Utc));
        return list;
    }

    private sealed record Hour(DateTime Utc, decimal Model, decimal? Valid, decimal? All, bool WithExcluded);

    public static RisultatoConfronto Calcola(ModelloOrario modello, IReadOnlyList<DatiMisura> sensori, DateTime da, DateTime a, DateTime adesso, TimeZoneInfo fuso)
    {
        da = Regole.Utc(da);
        var cut = Regole.Utc(a < adesso ? a : adesso);
        var hours = Ore(da, a, adesso);
        var hourly = new List<Hour>(hours.Count);
        var validSeries = new List<IReadOnlyList<MisuraOraria>>();
        var allSeries = new List<IReadOnlyList<MisuraOraria>>();
        var excludedHours = new HashSet<DateTime>();
        long oraArrival = 0, oraUnknown = 0;   // v0.4.34 · readings (any quality) of the period with the instant of arrival / an unrecorded source (design 15.1)
        foreach (var s in sensori)
        {
            var sorted = Utilita.Prepara(s.Letture);
            var oc = Utilita.ContaOra(sorted, da, cut);oraArrival += oc.Arrivo;oraUnknown += oc.NonRegistrata;
            validSeries.Add(EnergiaOraria.Serie(Utilita.SoloValide(sorted), s.Contatore, s.InWatt, s.IntervalloSecondi, hours));
            allSeries.Add(EnergiaOraria.Serie(Utilita.Tutte(sorted), s.Contatore, s.InWatt, s.IntervalloSecondi, hours));
            foreach (var r in sorted)
                if (r.Qualita != QualitaLettura.Valida && r.Utc >= da && r.Utc < cut)
                    excludedHours.Add(new DateTime(r.Utc.Ticks - r.Utc.Ticks % TimeSpan.TicksPerHour, DateTimeKind.Utc));
        }
        decimal? Sum(List<IReadOnlyList<MisuraOraria>> series, int i)
        {
            if (series.Count == 0) return null;
            decimal total = 0;
            foreach (var one in series) { if (one[i].Kwh is not decimal k) return null; total += k; }
            return total;
        }
        for (int i = 0; i < hours.Count; i++)
            hourly.Add(new Hour(hours[i], modello.Valore(hours[i], fuso), Sum(validSeries, i), Sum(allSeries, i), excludedHours.Contains(hours[i])));

        var valid = Serie(EtichettaValide, hourly, h => h.Valid, fuso);
        var all = Serie(EtichettaTutte, hourly, h => h.All, fuso);
        int excludedCount = hourly.Count(h => h.WithExcluded);
        var bas = new BaseConfronto(da, cut > da ? cut : da, hours.Count, valid.OreUsate, hours.Count > 0 ? Math.Round(100m * valid.OreUsate / hours.Count, 1, MidpointRounding.AwayFromZero) : null,
            modello.Legale, Regole.MetodoConfronto, new ConteggioOra(oraArrival, oraUnknown));
        EffettoConfronto effect;
        if (valid.Calcolabile && all.Calcolabile && valid.Totale is { } tv && all.Totale is { } ta)
            effect = new EffettoConfronto(true, "Le due colonne possono usare ore diverse: la differenza è fra i due risultati, non ora per ora.",
                all.OreUsate - valid.OreUsate, ta.ScartoKwh - tv.ScartoKwh, ta.ScartoPct is decimal pa && tv.ScartoPct is decimal pv ? pa - pv : null);
        else effect = new EffettoConfronto(false, Raffronto.FrasePrudenza, null, null, null);
        return new RisultatoConfronto(Regole.MetodoConfronto, bas, valid, all, effect, excludedCount, Regole.LimitiConfronto)
        { OreSoloValide = hourly.Select(h => new CoppiaOraria(h.Utc, h.Model, h.Valid)).ToList(), OreMisuratePerSerie = validSeries.Select(one => one.Count(x => x.Kwh is not null)).ToList() };   // v0.4.42: the same hours, read by «verdetto v1»
    }

    private static TotaliConfronto Totali(IEnumerable<Hour> used, Func<Hour, decimal?> pick)
    {
        decimal measured = 0, model = 0;
        foreach (var h in used) { measured += pick(h)!.Value; model += h.Model; }
        decimal diff = measured - model;
        decimal? pct = model == 0 ? null : Math.Round(100m * diff / model, 1, MidpointRounding.AwayFromZero);
        return new TotaliConfronto(measured, model, diff, pct);
    }

    private static StatisticheScarto Statistiche(IReadOnlyList<decimal> diffs)
    {
        if (diffs.Count == 0) return new StatisticheScarto(0, null, null, null, null, 0, 0, 0);
        var sorted = diffs.OrderBy(x => x).ToArray();
        decimal mean = Math.Round(sorted.Sum() / sorted.Length, 3, MidpointRounding.AwayFromZero);
        return new StatisticheScarto(sorted.Length, mean, Utilita.PercentileRangoPiuVicino(sorted, 50), Utilita.PercentileRangoPiuVicino(sorted, 10),
            Utilita.PercentileRangoPiuVicino(sorted, 90), sorted.Count(x => x > 0), sorted.Count(x => x < 0), sorted.Count(x => x == 0));
    }

    private static (bool Ok, bool Partial, string? Reason, TotaliConfronto? Total, TotaliConfronto? Found) Decide(IReadOnlyList<Hour> period, IReadOnlyList<Hour> used, Func<Hour, decimal?> pick)
    {
        if (period.Count == 0) return (false, false, "Nel periodo scelto non c'è nessuna ora intera.", null, null);
        if (used.Count == 0) return (false, false, "Nessuna ora del periodo ha un'energia misurata che si possa calcolare.", null, null);
        var totals = Totali(used, pick);
        if (used.Count * 100 < period.Count * Regole.OreMinimePct)
            return (false, true, "Le ore con un'energia misurata sono meno del " + Regole.OreMinimePct.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " % di quelle del periodo: il totale non si può calcolare, ciò che si è trovato è parziale.", null, totals);
        return (true, false, null, totals, null);
    }

    private static SerieConfronto Serie(string label, IReadOnlyList<Hour> period, Func<Hour, decimal?> pick, TimeZoneInfo fuso)
    {
        var used = period.Where(h => pick(h) is not null).ToList();
        var (ok, partial, reason, total, found) = Decide(period, used, pick);
        var days = new List<GiornoConfronto>();
        foreach (var g in period.GroupBy(h => Utilita.NomeGiorno(Utilita.DaLocale(h.Utc, fuso).Date)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var dayPeriod = g.ToList();
            var dayUsed = dayPeriod.Where(h => pick(h) is not null).ToList();
            var d = Decide(dayPeriod, dayUsed, pick);
            days.Add(new GiornoConfronto(g.Key, dayPeriod.Count, dayUsed.Count, d.Ok, d.Reason, d.Total, d.Found, dayPeriod.Count(h => h.WithExcluded)));
        }
        List<decimal> Diffs(IEnumerable<Hour> hs) => hs.Select(h => pick(h)!.Value - h.Model).ToList();
        var scatter = new ScartoOrario(Statistiche(Diffs(used)), Statistiche(Diffs(used.Where(h => !h.WithExcluded))), Statistiche(Diffs(used.Where(h => h.WithExcluded))));
        return new SerieConfronto(label, period.Count, used.Count, ok, partial, reason, total, found, days, scatter);
    }
}
