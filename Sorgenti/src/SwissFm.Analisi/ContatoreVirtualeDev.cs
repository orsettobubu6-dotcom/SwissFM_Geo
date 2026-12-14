namespace SwissFm.Analisi;

/// <summary>Bilancio di consumo su un perimetro terminale dichiarato. Non adatto a reti bidirezionali,
/// generazione o accumulo senza un modello di flussi dedicato.</summary>
public sealed record VoceVirtualeDev(string Id, string Unita, IReadOnlyList<string> Rami, TotaleSegmentato Totale);
public enum StatoVirtualeDev { Calcolabile, Incompleto, ResiduoNegativo }
public sealed record EsitoVirtualeDev(string Metodo, StatoVirtualeDev Stato, string Unita, DateTime DaUtc, DateTime AUtc,
    decimal? ResiduoMilli, IReadOnlyList<string> RamiNonAttribuiti, IReadOnlyList<string> Fonti, string Motivo);
public static class ContatoreVirtualeDev
{
    public const string Metodo = "residuo segmentato v1 DEV";
    public static EsitoVirtualeDev Calcola(VoceVirtualeDev principale, IReadOnlyList<VoceVirtualeDev> figli)
    {
        var p = principale.Totale;
        if (!(CoperturaEnergeticaDev.UnitaEnergia(principale.Unita) || principale.Unita is "m3" or "L") ||
            p.DaUtc.Kind != DateTimeKind.Utc || p.AUtc.Kind != DateTimeKind.Utc || p.AUtc <= p.DaUtc || figli.Count == 0 || figli.Count > 100_000)
            throw new ArgumentException("Bilancio, unità e periodo non validi.");
        var perimetro = new HashSet<string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var sources = new HashSet<string>(StringComparer.Ordinal);
        static bool IdValido(string id) => !string.IsNullOrWhiteSpace(id) && id == id.Trim();
        static bool Completo(TotaleSegmentato t) => t.Metodo == TotaliSegmentati.Metodo && t.Completo && t.TotaleMilli is >= 0 and <= 1_000_000_000_000_000_000_000m && t.ConsumoNotoMilli % 1m == 0 &&
            t.TotaleMilli == t.ConsumoNotoMilli && t.DurataTicks == (t.AUtc-t.DaUtc).Ticks && t.CoperturaTicks == t.DurataTicks && t.IntervalliEsclusi == 0 && t.IntervalliContati > 0;
        if (!IdValido(principale.Id) || !sources.Add(principale.Id) || principale.Rami.Count == 0 || principale.Rami.Any(r => !IdValido(r) || !perimetro.Add(r)))
            throw new ArgumentException("Perimetro principale non valido.");
        bool complete = Completo(p);
        decimal sum = 0;
        foreach (var f in figli)
        {
            var t = f.Totale;
            if (!IdValido(f.Id) || !sources.Add(f.Id) || f.Unita != principale.Unita || t.DaUtc.Kind != DateTimeKind.Utc || t.AUtc.Kind != DateTimeKind.Utc || t.DaUtc != p.DaUtc || t.AUtc != p.AUtc || f.Rami.Count == 0 || f.Rami.Any(r => !perimetro.Contains(r) || !used.Add(r)))
                throw new ArgumentException("Fonte, unità, periodo o perimetro figlio incompatibile/sovrapposto.");
            if (!Completo(t)) complete = false;
            else sum += t.TotaleMilli!.Value;
        }
        var rami = perimetro.Except(used).Order(StringComparer.Ordinal).ToArray();
        var fonti = sources.Order(StringComparer.Ordinal).ToArray();
        if (!complete) return new(Metodo, StatoVirtualeDev.Incompleto, principale.Unita, p.DaUtc, p.AUtc, null, rami, fonti, "Totali segmentati incompleti: nessuna sostituzione con zero.");
        decimal residuo = p.TotaleMilli!.Value - sum;
        return new(Metodo, residuo < 0 ? StatoVirtualeDev.ResiduoNegativo : StatoVirtualeDev.Calcolabile,
            principale.Unita, p.DaUtc, p.AUtc, residuo, rami, fonti,
            "Residuo derivato non attribuito: può includere perdite ed errori; non è misura diretta né dato di fatturazione.");
    }
}
