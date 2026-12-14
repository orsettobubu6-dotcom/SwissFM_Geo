namespace SwissFm.Analisi;

public enum OriginePesoEnergetico { Misurato, Stimato }
public enum TipoMonitoraggioEnergetico { Fisico, Virtuale }
/// <summary>Ramo terminale disgiunto; Uso identifica una combinazione zona/uso significativo.
/// Energia in una sola unità e periodo di riferimento, dichiarati per tutto il piano.</summary>
public sealed record RamoEnergeticoDev(string Id, string Uso, decimal Energia,
    OriginePesoEnergetico Origine, string Evidenza);
public sealed record GruppoMonitoraggioDev(string Id, TipoMonitoraggioEnergetico Tipo,
    IReadOnlyList<string> Rami, string Evidenza);
public sealed record RigaCoperturaEnergeticaDev(string Id, TipoMonitoraggioEnergetico Tipo,
    decimal Energia, decimal QuotaUsoDominante, decimal CoefficienteB);
public sealed record EsitoCoperturaEnergeticaDev(string Metodo, string Unita, DateTime DaUtc, DateTime AUtc,
    decimal EnergiaRiferimento, decimal EnergiaStimata, decimal QuotaFisica, decimal QuotaConVirtuali,
    decimal LocFisico, decimal LocConVirtuali, IReadOnlyList<RigaCoperturaEnergeticaDev> Gruppi,
    IReadOnlyList<string> RamiNonCoperti);

/// <summary>Adattamento sperimentale del metodo B di Flamini, pp. 68–84.
/// Input: partizione esplicita dei rami terminali, non contatori sovrapposti.
/// Non è copertura temporale, né prova di integrità, accuratezza o conformità normativa.</summary>
public static class CoperturaEnergeticaDev
{
    public const string Metodo = "SwissFM LoC-B partizione v1 DEV";
    public const decimal EnergiaMassima = 1_000_000_000_000_000_000m;
    public static bool UnitaEnergia(string unita) => unita is "Wh" or "kWh" or "MWh" or "J" or "MJ" or "GJ";
    private static bool Testo(string s) => !string.IsNullOrWhiteSpace(s) && s == s.Trim();
    public static EsitoCoperturaEnergeticaDev Calcola(string unita, DateTime da, DateTime a,
        decimal riferimento, IReadOnlyList<RamoEnergeticoDev> rami, IReadOnlyList<GruppoMonitoraggioDev> gruppi)
    {
        if (!UnitaEnergia(unita) || da.Kind != DateTimeKind.Utc || a.Kind != DateTimeKind.Utc || a <= da || riferimento <= 0 || riferimento > EnergiaMassima || riferimento % 0.001m != 0)
            throw new ArgumentException("Unità energetica, periodo UTC e riferimento positivo obbligatori.");
        if (rami.Count == 0 || rami.Count > 100_000 || gruppi.Count > rami.Count)
            throw new ArgumentException("Dimensione del piano non valida.");
        var byId = new Dictionary<string, RamoEnergeticoDev>(StringComparer.Ordinal);
        decimal sum = 0, stimata = 0;
        foreach (var r in rami)
        {
            if (!Testo(r.Id) || !Testo(r.Uso) || !Testo(r.Evidenza) || r.Energia < 0 || r.Energia > riferimento || r.Energia % 0.001m != 0 || !Enum.IsDefined(r.Origine) || !byId.TryAdd(r.Id, r))
                throw new ArgumentException("Ramo non valido o duplicato.");
            sum += r.Energia;
            if (sum > riferimento) throw new ArgumentException("Pesi eccedono il riferimento.");
            if (r.Origine == OriginePesoEnergetico.Stimato) stimata += r.Energia;
        }
        if (sum != riferimento) throw new ArgumentException("Pesi non riconciliati: dichiarare il residuo come ramo separato.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<RigaCoperturaEnergeticaDev>();
        decimal fisica = 0, totale = 0, locF = 0, locT = 0;
        foreach (var g in gruppi.OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            if (!Testo(g.Id) || !Testo(g.Evidenza) || !Enum.IsDefined(g.Tipo) || !ids.Add(g.Id) || g.Rami.Count == 0)
                throw new ArgumentException("Gruppo non valido o duplicato.");
            var usi = new Dictionary<string, decimal>(StringComparer.Ordinal);
            decimal e = 0;
            foreach (var id in g.Rami)
            {
                if (!byId.TryGetValue(id, out var r) || !seen.Add(id)) throw new ArgumentException("Ramo sconosciuto o sovrapposto.");
                e += r.Energia;
                usi[r.Uso] = usi.GetValueOrDefault(r.Uso) + r.Energia;
            }
            decimal max = usi.Values.Max();
            // Confronti senza arrotondamento del rapporto; figura 40, metodo B.
            decimal c = e == 0 || max * 2 <= e ? 0 : max == e ? 1 : max * 4 <= e * 3 ? 0.25m : 0.5m;
            rows.Add(new(g.Id, g.Tipo, e, e == 0 ? 0 : max / e, c));
            totale += e; locT += e * c;
            if (g.Tipo == TipoMonitoraggioEnergetico.Fisico) { fisica += e; locF += e * c; }
        }
        return new(Metodo, unita, da, a, riferimento, stimata, fisica / riferimento, totale / riferimento,
            locF / riferimento, locT / riferimento, rows.AsReadOnly(), byId.Keys.Where(k => !seen.Contains(k)).Order(StringComparer.Ordinal).ToArray());
    }
}
