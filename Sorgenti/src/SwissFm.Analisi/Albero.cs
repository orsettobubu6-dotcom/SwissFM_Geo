namespace SwissFm.Analisi;

/// <summary>v0.4.41 (design 23.1) · Why a counter cannot have the parent it declares. «Nessuno»: it can.</summary>
public enum ErroreAlbero { Nessuno, SeStesso, PadreInesistente, Ciclo, TroppoProfondo }

/// <summary>One counter of a tree in display order: its level (1 = the main counter of all), its parent (null for a root) and how many direct children it has.</summary>
public sealed record NodoAlbero(string Codice, string? Padre, int Livello, int Figli);

/// <summary>
/// v0.4.41 · «albero v1» (design 23.1): the tree of the counters. A counter may declare ONE parent (its main counter). PURE: the input is the map code → parent
/// (null or empty = no parent); nothing here knows units or kinds (the validation of the configuration checks those, in its one place, and calls this for the shape).
/// Rules: a counter is never its own parent; the parent exists; following the parents never comes back to the start (no cycle); a tree has at most
/// <see cref="ProfonditaMassima"/> levels. The idea of a meter tree comes from the study of open programs; none of their code is used.
/// </summary>
public static class Albero
{
    public const string Metodo = "albero v1";
    /// <summary>The most levels of a tree: the root is level 1, so a chain holds at most this many counters.</summary>
    public const int ProfonditaMassima = 4;

    private static string? Padre(IReadOnlyDictionary<string, string?> padri, string code)
        => padri.TryGetValue(code, out var p) && !string.IsNullOrEmpty(p) ? p : null;

    /// <summary>The error of ONE counter (the first that applies, in the order of the enum). A counter below a cycle it is not part of is «Ciclo» too: its chain never ends.</summary>
    public static ErroreAlbero Controlla(IReadOnlyDictionary<string, string?> padri, string codice)
    {
        var p = Padre(padri, codice);
        if (p is null) return ErroreAlbero.Nessuno;
        if (p == codice) return ErroreAlbero.SeStesso;
        if (!padri.ContainsKey(p)) return ErroreAlbero.PadreInesistente;
        var seen = new HashSet<string>(StringComparer.Ordinal) { codice };
        int level = 1;
        for (string? at = p; at is not null; at = Padre(padri, at))
        {
            if (!seen.Add(at)) return ErroreAlbero.Ciclo;
            if (!padri.ContainsKey(at)) break;   // a missing ancestor is the error of the counter that names it, not of this one
            level++;
        }
        return level > ProfonditaMassima ? ErroreAlbero.TroppoProfondo : ErroreAlbero.Nessuno;
    }

    /// <summary>The level of a counter (1 = it has no parent); 0 when its chain is not valid.</summary>
    public static int Livello(IReadOnlyDictionary<string, string?> padri, string codice)
    {
        if (!padri.ContainsKey(codice)) return 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int level = 0;
        for (string? at = codice; at is not null; at = Padre(padri, at))
        {
            if (!seen.Add(at) || !padri.ContainsKey(at)) return 0;
            level++;
        }
        return level;
    }

    /// <summary>The direct children of a counter, in the order of the input.</summary>
    public static IReadOnlyList<string> Figli(IReadOnlyDictionary<string, string?> padri, string codice, IEnumerable<string>? ordine = null)
        => (ordine ?? padri.Keys).Where(c => Padre(padri, c) == codice).ToList();

    /// <summary>How many levels there are from a counter down to its deepest descendant (1 = it has no child). A cycle below gives a number above the maximum.</summary>
    public static int Altezza(IReadOnlyDictionary<string, string?> padri, string codice)
    {
        int Down(string code, int depth)
        {
            if (depth > ProfonditaMassima + 1) return depth;
            int best = depth;
            foreach (var kv in padri) if (Padre(padri, kv.Key) == code) best = Math.Max(best, Down(kv.Key, depth + 1));
            return best;
        }
        return Down(codice, 1);
    }

    /// <summary>
    /// v0.4.41 (design 23.10, point 6) · The levels and the heights of ALL the counters, computed ONCE in a pass over the map (not once per pair counter/candidate, which cost
    /// the cube of the number of counters). Level: as <see cref="Livello"/> (0 when the chain is not valid). Height: levels from the counter down to its deepest descendant
    /// (1 = no child); above the maximum for a counter whose chain is not valid.
    /// </summary>
    public sealed class Livelli
    {
        private readonly IReadOnlyDictionary<string, string?> _padri;
        private readonly Dictionary<string, int> _livello = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _altezza = new(StringComparer.Ordinal);

        public Livelli(IReadOnlyDictionary<string, string?> padri)
        {
            _padri = padri;
            foreach (var code in padri.Keys) Level(code);
            // heights: deepest levels first, each adds itself to its parent (a valid chain has at most ProfonditaMassima levels)
            foreach (var code in padri.Keys) _altezza[code] = _livello[code] == 0 ? ProfonditaMassima + 1 : 1;
            foreach (var code in padri.Keys.Where(c => _livello[c] > 0).OrderByDescending(c => _livello[c]))
            {
                var parent = Padre(padri, code);
                if (parent is not null && _livello.TryGetValue(parent, out int pl) && pl > 0) _altezza[parent] = Math.Max(_altezza[parent], _altezza[code] + 1);
            }
        }

        private int Level(string code)
        {
            if (_livello.TryGetValue(code, out int known)) return known;
            // walk up until a known counter, a root, a missing ancestor or a cycle
            var path = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            string? at = code; int baseLevel = 0; bool valid = true;
            while (at is not null)
            {
                if (_livello.TryGetValue(at, out int k)) { baseLevel = k; valid = k > 0; break; }
                if (!_padri.ContainsKey(at) || !seen.Add(at)) { valid = false; break; }
                path.Add(at); at = Padre(_padri, at);
            }
            for (int i = path.Count - 1; i >= 0; i--) { baseLevel = valid ? baseLevel + 1 : 0; _livello[path[i]] = baseLevel; }
            return _livello[code];
        }

        public int Livello(string code) => _livello.TryGetValue(code, out int l) ? l : 0;
        public int Altezza(string code) => _altezza.TryGetValue(code, out int h) ? h : 1;

        /// <summary>Same answer as <see cref="Albero.PuoEsserePadre"/>, in the time of the length of a chain.</summary>
        public bool PuoEsserePadre(string codice, string candidato)
        {
            if (candidato == codice || !_padri.ContainsKey(candidato)) return false;
            int level = Livello(candidato);
            if (level == 0) return false;
            for (string? at = candidato; at is not null; at = Padre(_padri, at)) if (at == codice) return false;
            return level + Altezza(codice) <= ProfonditaMassima;
        }
    }

    /// <summary>
    /// True when «candidato» may become the parent of «codice» without breaking the shape: it is another counter, it is not «codice» itself nor one of its descendants
    /// (no cycle), and the tree stays within the levels (level of the candidate + height of the subtree of «codice»). Units and kinds are checked by the caller.
    /// For many questions on the same map use <see cref="Livelli"/> once.
    /// </summary>
    public static bool PuoEsserePadre(IReadOnlyDictionary<string, string?> padri, string codice, string candidato)
        => new Livelli(padri).PuoEsserePadre(codice, candidato);

    /// <summary>
    /// The counters that are part of a tree (they have a parent or a child), depth first: every root followed by its children, each followed by its own.
    /// «ordine» is the order of the configuration (roots and brothers keep it). Counters with an invalid chain are left out.
    /// </summary>
    public static IReadOnlyList<NodoAlbero> Ordina(IReadOnlyDictionary<string, string?> padri, IReadOnlyList<string> ordine)
    {
        var list = new List<NodoAlbero>();
        void Add(string code, int level)
        {
            if (level > ProfonditaMassima) return;
            var kids = Figli(padri, code, ordine);
            list.Add(new NodoAlbero(code, Padre(padri, code), level, kids.Count));
            foreach (string k in kids) Add(k, level + 1);
        }
        foreach (string code in ordine)
            if (padri.ContainsKey(code) && Padre(padri, code) is null && Figli(padri, code, ordine).Count > 0) Add(code, 1);
        return list;
    }
}
