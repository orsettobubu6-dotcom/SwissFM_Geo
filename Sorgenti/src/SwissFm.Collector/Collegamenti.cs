using SwissFm.Analisi;
using System.Globalization;

namespace SwissFm.Collector;

/// <summary>
/// v0.4.41 (design 23.1, 23.3, 23.4) · The links between the sensors of ONE configuration: the main counter of a counter («padre»), the energy counter of the same circuit of
/// a power sensor («contatore_associato»), the zones. The check of the links lives here and is called by the validation of the configuration (file and page: one place, the
/// same sentences); the shape of the tree (cycles, levels) is the pure rule of the library («albero v1»). The page asks here which choices are valid: it decides nothing.
/// The real sensors and the invented ones live in two configurations: a tree never mixes them.
/// </summary>
public static class Collegamenti
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    /// <summary>The longest name of a zone.</summary>
    public const int ZonaMassima=80;
    public const string SenzaZona="Senza zona";

    public static Dictionary<string,string?> Padri(IEnumerable<Sensore> sensors)
    {
        var map=new Dictionary<string,string?>(StringComparer.Ordinal);
        foreach(var s in sensors)if(s.Contatore&&s.Codice.Length>0)map.TryAdd(s.Codice,s.Padre);
        return map;
    }

    /// <summary>The sentences of everything that is wrong in the links («Campo «sensori[n].campo»: …», n from 1 in the order of the list); empty when all is fine.</summary>
    public static List<string> Controlla(IReadOnlyList<Sensore> sensors)
    {
        var errors=new List<string>();
        var parents=Padri(sensors);
        var associated=new Dictionary<string,string>(StringComparer.Ordinal);   // counter → the power sensor that names it
        for(int i=0;i<sensors.Count;i++)
        {
            var s=sensors[i];
            string p="sensori["+(i+1).ToString(Inv)+"]";
            if(s.Padre is string parent)
            {
                string f="Campo «"+p+".padre»: ";
                var target=sensors.FirstOrDefault(x=>x.Codice==parent);
                if(!s.Contatore)errors.Add(f+"il contatore principale si può indicare solo per un contatore che sale (tipo CUMULATIVE); toglierlo, oppure cambiare il tipo del sensore.");
                else if(parent==s.Codice)errors.Add(f+"un contatore non può essere il contatore principale di sé stesso.");
                else if(SensoriFinti.Riservato(parent)&&!s.Finto)errors.Add(f+"i sensori di prova (finti) non entrano mai nell'albero dei sensori veri: «"+parent+"» è un codice riservato ai sensori finti.");
                else if(target is null)errors.Add(f+"nessun sensore ha il codice «"+parent+"».");
                else if(!target.Contatore)errors.Add(f+"il sensore «"+parent+"» non è un contatore che sale (tipo CUMULATIVE): solo un contatore può essere il contatore principale.");
                else if(target.Unita!=s.Unita)errors.Add(f+"il contatore principale «"+parent+"» misura in «"+target.Unita+"» e questo contatore in «"+s.Unita+"»: devono avere la stessa unità.");
                else switch(Albero.Controlla(parents,s.Codice))
                {
                    case ErroreAlbero.Ciclo:errors.Add(f+"seguendo i contatori principali da «"+parent+"» si torna a questo contatore (un ciclo): un contatore non può stare sotto un suo sottocontatore.");break;
                    case ErroreAlbero.TroppoProfondo:errors.Add(f+"l'albero dei contatori può avere al più "+Albero.ProfonditaMassima.ToString(Inv)+" livelli: questo contatore sarebbe più in basso.");break;
                    case ErroreAlbero.SeStesso:errors.Add(f+"un contatore non può essere il contatore principale di sé stesso.");break;
                    case ErroreAlbero.PadreInesistente:errors.Add(f+"nessun sensore ha il codice «"+parent+"».");break;
                }
            }
            if(s.ContatoreAssociato is string meter)
            {
                string f="Campo «"+p+".contatore_associato»: ";
                var target=sensors.FirstOrDefault(x=>x.Codice==meter);
                if(!s.Potenza)errors.Add(f+"il contatore dello stesso circuito si può indicare solo per una potenza (valore del momento, tipo INSTANT, in kW o W); toglierlo, oppure cambiare il tipo del sensore.");
                else if(SensoriFinti.Riservato(meter)&&!s.Finto)errors.Add(f+"i sensori di prova (finti) non si collegano mai ai sensori veri: «"+meter+"» è un codice riservato ai sensori finti.");
                else if(target is null)errors.Add(f+"nessun sensore ha il codice «"+meter+"».");
                else if(!target.Contatore||target.Unita!="kWh")errors.Add(f+"il sensore «"+meter+"» non è un contatore di energia (contatore che sale, tipo CUMULATIVE, in kWh).");
                else if(associated.TryGetValue(meter,out var other))errors.Add(f+"il contatore «"+meter+"» è già il contatore dello stesso circuito della potenza «"+other+"»: un contatore si associa a una sola potenza.");
                else associated[meter]=s.Codice;
            }
        }
        return errors;
    }

    /// <summary>The counters that may be chosen as the main counter of «sensor» (same unit, not itself, not one of its descendants, within the levels), in the order of the configuration.</summary>
    public static IReadOnlyList<Sensore> PadriPossibili(IReadOnlyList<Sensore> sensors,Sensore sensor)
    {
        if(!sensor.Contatore)return Array.Empty<Sensore>();
        var levels=new Albero.Livelli(Padri(sensors));
        return sensors.Where(x=>x.Contatore&&x.Unita==sensor.Unita&&x.Finto==sensor.Finto&&levels.PuoEsserePadre(sensor.Codice,x.Codice)).ToList();
    }
    /// <summary>
    /// v0.4.41 (design 23.10, point 6) · The candidates of EVERY sensor of the configuration, the heights and levels computed ONCE for the whole request. Counters only get candidates of
    /// their own unit and kind (real or invented); the cost is the number of counters times the candidates times the length of a chain (at most 4), not its cube.
    /// </summary>
    public static IReadOnlyDictionary<string,IReadOnlyList<Sensore>> PadriPossibiliPerTutti(IReadOnlyList<Sensore> sensors)
    {
        var levels=new Albero.Livelli(Padri(sensors));
        var groups=sensors.Where(x=>x.Contatore).GroupBy(x=>(x.Unita,x.Finto)).ToDictionary(g=>g.Key,g=>g.ToList());
        var result=new Dictionary<string,IReadOnlyList<Sensore>>(StringComparer.Ordinal);
        foreach(var s in sensors)
        {
            if(result.ContainsKey(s.Codice))continue;
            result[s.Codice]=s.Contatore&&groups.TryGetValue((s.Unita,s.Finto),out var group)?group.Where(x=>levels.PuoEsserePadre(s.Codice,x.Codice)).ToList():Array.Empty<Sensore>();
        }
        return result;
    }
    /// <summary>The counters that may be chosen as the main counter of a NEW counter of a unit: every counter of that unit that is not on the last level.</summary>
    public static IReadOnlyList<Sensore> PadriPerNuovo(IReadOnlyList<Sensore> sensors,string unit)
    {
        var levels=new Albero.Livelli(Padri(sensors));
        return sensors.Where(x=>x.Contatore&&x.Unita==unit&&levels.Livello(x.Codice) is >0 and <Albero.ProfonditaMassima).ToList();
    }
    /// <summary>The energy counters (kWh) that a power sensor may be associated with: those no OTHER power sensor names.</summary>
    public static IReadOnlyList<Sensore> ContatoriPossibili(IReadOnlyList<Sensore> sensors,string? powerCode)
    {
        var taken=new HashSet<string>(sensors.Where(x=>x.ContatoreAssociato is not null&&x.Codice!=powerCode).Select(x=>x.ContatoreAssociato!),StringComparer.Ordinal);
        return sensors.Where(x=>x.Contatore&&x.Unita=="kWh"&&!taken.Contains(x.Codice)).ToList();
    }
    /// <summary>The zones in use, each once, in alphabetical order (ordinal, case ignored): the suggestions of the form.</summary>
    public static IReadOnlyList<string> Zone(IEnumerable<Sensore> sensors)
        =>sensors.Select(s=>s.Zona).Where(z=>z.Length>0).Distinct(StringComparer.Ordinal).OrderBy(z=>z,StringComparer.OrdinalIgnoreCase).ThenBy(z=>z,StringComparer.Ordinal).ToList();
    /// <summary>The way codes are compared everywhere in the links: spaces at both ends do not count (the validation of the file trims every text the same way).</summary>
    public static string Normalizza(string? code)=>(code??"").Trim();
    /// <summary>
    /// v0.4.41 (design 23.10, point 3) · THE ONE place that says who uses a sensor as its main counter («padre») or as its associated counter («contatore_associato»): the codes of the
    /// users, in the order given; empty when nobody does. PURE, on the plain links, so that the file (raw JSON, in «TogliSensore») and the loaded configuration ask the same thing.
    /// All codes are compared after <see cref="Normalizza"/>.
    /// </summary>
    public static IReadOnlyList<string> UsatoDa(IEnumerable<(string Codice,string? Padre,string? Associato)> links,string code)
    {
        string target=Normalizza(code);
        if(target.Length==0)return Array.Empty<string>();
        return links.Where(x=>Normalizza(x.Padre)==target||Normalizza(x.Associato)==target).Select(x=>Normalizza(x.Codice)).ToList();
    }
    public static IReadOnlyList<string> UsatoDa(IEnumerable<Sensore> sensors,string code)=>UsatoDa(sensors.Select(x=>(x.Codice,x.Padre,x.ContatoreAssociato)),code);

    /// <summary>
    /// The sentence that refuses a zone name, or null when it is fine (v0.4.41, design 23.10 points 5 and 10): «Senza zona» is the name of the group of the sensors without a zone and
    /// cannot be typed (case ignored); control characters, the Unicode bidirectional controls (U+202A–U+202E, U+2066–U+2069) and the line and paragraph separators (U+2028, U+2029) are refused.
    /// </summary>
    public static string? ErroreZona(string zone)
    {
        if(string.Equals(zone,SenzaZona,StringComparison.OrdinalIgnoreCase))return "«"+SenzaZona+"» è il nome del gruppo dei sensori senza zona: scegliere un altro nome o lasciare il campo vuoto.";
        if(zone.Any(c=>char.IsControl(c)||c is >='\u202A' and <='\u202E' or >='\u2066' and <='\u2069' or '\u2028' or '\u2029'))
            return "il nome della zona non può contenere caratteri di controllo (a capo, tabulazioni, segni di direzione del testo, separatori di riga).";
        return null;
    }
}
