namespace SwissFm.Analisi;

public sealed record NodoEnergeticoDev(string Id, string? Padre);
public sealed record MisuratoreTopologicoDev(string Id, string Nodo, string Evidenza);
public sealed record LimitiResiduoDev(decimal Residuo, decimal? Inferiore, decimal? Superiore);

/// <summary>v0.4.44.8 DEV. Radial consumption topology only; no flow, storage or generation model.
/// The caller must establish the real topology, time alignment and measurement provenance.</summary>
public sealed class TopologiaEnergeticaDev
{
    private readonly Dictionary<string, string[]> _foglie;
    public string Radice { get; }
    private TopologiaEnergeticaDev(string radice, Dictionary<string, string[]> foglie)
    { Radice = radice; _foglie = foglie; }
    private static bool IdValido(string s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 128 && s == s.Trim() && !s.Any(char.IsControl);
    public static TopologiaEnergeticaDev Crea(IReadOnlyList<NodoEnergeticoDev> nodi)
    {
        if (nodi.Count is < 1 or > 2000) throw new ArgumentException("Dimensione topologia non valida.");
        var byId = new Dictionary<string, NodoEnergeticoDev>(StringComparer.Ordinal);
        foreach (var n in nodi)
            if (!IdValido(n.Id) || !byId.TryAdd(n.Id, n)) throw new ArgumentException("ID nodo non valido o duplicato.");
        var figli = byId.Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.Ordinal);
        var roots = nodi.Where(n => n.Padre is null).ToArray();
        if (roots.Length != 1) throw new ArgumentException("Richiesta una radice.");
        foreach (var n in nodi)
        {
            if (n.Padre is null) continue;
            if (n.Padre == n.Id || !figli.TryGetValue(n.Padre, out var list)) throw new ArgumentException("Padre non valido.");
            list.Add(n.Id);
        }
        var order = new List<string>();
        var pending = new Stack<string>(); pending.Push(roots[0].Id);
        while (pending.TryPop(out var key))
        {
            order.Add(key);
            foreach (var ch in figli[key]) pending.Push(ch);
        }
        if (order.Count != nodi.Count) throw new ArgumentException("Ciclo o componente scollegata.");
        var foglie = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (int i = order.Count - 1; i >= 0; i--)
        {
            var k = order[i];
            foglie.Add(k, figli[k].Count == 0 ? new[] { k } : figli[k].SelectMany(f => foglie[f]).Order(StringComparer.Ordinal).ToArray());
        }
        return new(roots[0].Id, foglie);
    }
    public IReadOnlyList<string> Foglie(string nodo) => _foglie.TryGetValue(nodo, out var leaves)
        ? Array.AsReadOnly(leaves) : throw new ArgumentException("Nodo sconosciuto.");
    public EsitoCoperturaEnergeticaDev Copertura(string unita, DateTime da, DateTime a, decimal riferimento,
        IReadOnlyList<RamoEnergeticoDev> rami, IReadOnlyList<MisuratoreTopologicoDev> misuratori)
    {
        if (rami.Count != _foglie[Radice].Length || !new HashSet<string>(rami.Select(r => r.Id), StringComparer.Ordinal).SetEquals(_foglie[Radice]))
            throw new ArgumentException("Rami non coincidenti con le foglie.");
        if (misuratori.Count > 2000) throw new ArgumentException("Troppi misuratori.");
        var gruppi = misuratori.Select(m => new GruppoMonitoraggioDev(m.Id, TipoMonitoraggioEnergetico.Fisico, Foglie(m.Nodo), m.Evidenza)).ToArray();
        return CoperturaEnergeticaDev.Calcola(unita, da, a, riferimento, rami, gruppi);
    }
    /// <summary>Conservative absolute bounds, not standard or expanded uncertainty.
    /// Null bounds remain unknown. No independence assumption. Caller must validate source totals.</summary>
    public static LimitiResiduoDev LimitiResiduo(decimal residuo, IReadOnlyList<decimal?> limiti)
    {
        if (limiti.Count is < 2 or > 2000 || residuo < -2000m * CoperturaEnergeticaDev.EnergiaMassima || residuo > CoperturaEnergeticaDev.EnergiaMassima || limiti.Any(x => x is < 0 or > CoperturaEnergeticaDev.EnergiaMassima))
            throw new ArgumentException("Limiti non validi.");
        if (limiti.Any(x => x is null)) return new(residuo, null, null);
        decimal bound = limiti.Sum(x => x.GetValueOrDefault());
        return new(residuo, residuo - bound, residuo + bound);
    }
}
