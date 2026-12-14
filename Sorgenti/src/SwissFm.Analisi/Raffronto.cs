namespace SwissFm.Analisi;

/// <summary>The difference «tutte le letture» − «solo valide» for the coverage. Null values and a sentence when one of the two is not computable.</summary>
public sealed record EffettoCopertura(bool Calcolabile,string? Motivo,decimal? Punti,long? TempoCopertoSecondi);

/// <summary>The same for a threshold: difference of the number of episodes and of the time over the threshold.</summary>
public sealed record EffettoSuperamenti(bool Calcolabile,string? Motivo,int? Episodi,long? TempoOltreSogliaSecondi);

public sealed record RaffrontoCopertura(string Metodo,RisultatoCopertura SoloValide,RisultatoCopertura Tutte,EffettoCopertura Effetto);
public sealed record RaffrontoSoglia(string Metodo,RisultatoSuperamenti SoloValide,RisultatoSuperamenti Tutte,EffettoSuperamenti Effetto);

/// <summary>
/// v0.4.33 · Side-by-side comparison «solo valide» / «tutte le letture» (design, section 12), family «RAFFRONTO». It does not copy any rule:
/// it calls <see cref="Copertura.Calcola"/> and <see cref="Superamenti.Calcola"/> twice, once with the valid readings and once with all of them.
/// Both calculations use the same period (the first reading ever of any quality decides the start for both).
/// </summary>
public static class Raffronto
{
    public const string FrasePrudenza = "Uno dei due risultati non è calcolabile: la differenza non si può calcolare.";

    /// <summary>v0.4.39 (design 21.3) · The effect of the excluded readings on one number (total of a counter, mean of a value): «tutte» minus «solo valide»; null when one of the two is not computable.</summary>
    public static long? EffettoMilli(long? soloValide, long? tutte) => soloValide is long v && tutte is long t ? t - v : null;

    /// <summary>
    /// v0.4.34 (aspnet 7) · The readings of one sensor and period sorted and cut ONCE: the comparison of every threshold of a sensor reuses it instead of sorting
    /// and copying all the readings again for each threshold. Also counts how many readings have the instant of arrival (design 15.1).
    /// </summary>
    public sealed class LettureRaffronto
    {
        internal Lettura[] All = Array.Empty<Lettura>();
        internal (DateTime Utc, long Milli)[] Valid = Array.Empty<(DateTime, long)>();
        internal (DateTime Utc, long Milli)[] AllPairs = Array.Empty<(DateTime, long)>();
        internal DateTime? First;
        internal LettureEscluse Excluded;
        internal ConteggioOra OraValide, OraTutte;
    }

    public static LettureRaffronto Prepara(IReadOnlyList<Lettura> tutte, DateTime da, DateTime a, DateTime adesso, DateTime? inServizioDal, DateTime? primaLetturaUtc)
    {
        var all = Utilita.Prepara(tutte);
        DateTime? first = primaLetturaUtc ?? (all.Length > 0 ? all[0].Utc : null);
        var useful = first is null ? null : Copertura.PeriodoUtile(da, a, adesso, inServizioDal, first);
        long suspect = 0, rejected = 0;
        ConteggioOra oraValid = default, oraAll = default;
        if (useful is { } u)
        {
            foreach (var r in all)
                if (r.Utc >= u.DaUtc && r.Utc < u.AUtc && r.Qualita != QualitaLettura.Valida)
                { if (r.Qualita == QualitaLettura.DaVerificare) suspect++; else rejected++; }
            oraValid = Utilita.ContaOra(all, u.DaUtc, u.AUtc, QualitaLettura.Valida);
            oraAll = Utilita.ContaOra(all, u.DaUtc, u.AUtc);
        }
        return new LettureRaffronto { All = all, Valid = Utilita.SoloValide(all), AllPairs = Utilita.Tutte(all), First = first, Excluded = new LettureEscluse(suspect, rejected), OraValide = oraValid, OraTutte = oraAll };
    }

    public static RaffrontoCopertura CalcolaCopertura(IReadOnlyList<Lettura> tutte,DateTime da,DateTime a,DateTime adesso,
        int intervalloSecondi=Regole.IntervalloPredefinitoSecondi,DateTime? inServizioDal=null,DateTime? primaLetturaUtc=null,DateTime? ultimaValidaUtc=null)
        => CalcolaCopertura(Prepara(tutte, da, a, adesso, inServizioDal, primaLetturaUtc), da, a, adesso, intervalloSecondi, inServizioDal, ultimaValidaUtc);

    public static RaffrontoCopertura CalcolaCopertura(LettureRaffronto p,DateTime da,DateTime a,DateTime adesso,
        int intervalloSecondi=Regole.IntervalloPredefinitoSecondi,DateTime? inServizioDal=null,DateTime? ultimaValidaUtc=null)
    {
        var valid = Copertura.Calcola(p.Valid, p.Excluded, da, a, adesso, intervalloSecondi, inServizioDal, p.First, ultimaValidaUtc, p.OraValide);
        var every = Copertura.Calcola(p.AllPairs, default, da, a, adesso, intervalloSecondi, inServizioDal, p.First, null, p.OraTutte);
        EffettoCopertura effect = valid.Calcolabile && every.Calcolabile && valid.CoperturaPct is decimal v && every.CoperturaPct is decimal t
            ? new EffettoCopertura(true, null, t - v, every.TempoCopertoSecondi - valid.TempoCopertoSecondi)
            : new EffettoCopertura(false, FrasePrudenza, null, null);
        return new RaffrontoCopertura(Regole.MetodoRaffronto, valid, every, effect);
    }

    public static RaffrontoSoglia CalcolaSoglia(IReadOnlyList<Lettura> tutte,Confronto confronto,long sogliaMilli,int durataMinimaMinuti,DateTime da,DateTime a,DateTime adesso,
        int intervalloSecondi=Regole.IntervalloPredefinitoSecondi,DateTime? inServizioDal=null,DateTime? primaLetturaUtc=null,DateTime? ultimaValidaUtc=null)
        => CalcolaSoglia(Prepara(tutte, da, a, adesso, inServizioDal, primaLetturaUtc), confronto, sogliaMilli, durataMinimaMinuti, da, a, adesso, intervalloSecondi, inServizioDal, ultimaValidaUtc);

    public static RaffrontoSoglia CalcolaSoglia(LettureRaffronto p,Confronto confronto,long sogliaMilli,int durataMinimaMinuti,DateTime da,DateTime a,DateTime adesso,
        int intervalloSecondi=Regole.IntervalloPredefinitoSecondi,DateTime? inServizioDal=null,DateTime? ultimaValidaUtc=null)
    {
        var valid = Superamenti.Calcola(p.Valid, p.Excluded, confronto, sogliaMilli, durataMinimaMinuti, da, a, adesso, intervalloSecondi, inServizioDal, p.First, ultimaValidaUtc, p.OraValide);
        var every = Superamenti.Calcola(p.AllPairs, default, confronto, sogliaMilli, durataMinimaMinuti, da, a, adesso, intervalloSecondi, inServizioDal, p.First, null, p.OraTutte);
        EffettoSuperamenti effect = valid.Calcolabile && every.Calcolabile && valid.TotaleEpisodi is int ev && every.TotaleEpisodi is int et
            && valid.TempoOltreSogliaSecondi is long sv && every.TempoOltreSogliaSecondi is long st
            ? new EffettoSuperamenti(true, null, et - ev, st - sv)
            : new EffettoSuperamenti(false, FrasePrudenza, null, null);
        return new RaffrontoSoglia(Regole.MetodoRaffronto, valid, every, effect);
    }
}
