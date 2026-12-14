using SwissFm.Analisi;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Modelli;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SwissFm.Collector.Finti;

/// <summary>What the routes need of the invented sensors at one moment: their configuration (sensors and model), their SEPARATE archive and the registry of their model.</summary>
public sealed record FintiAttivi(Configurazione Config,Archivio Archivio,RegistroModelli Modelli);

/// <summary>
/// v0.4.40 (design 22.3) · The invented sensors («sensori di prova»): a fixed set of four sensors whose readings are generated inside the program («sensori finti v1», pure rules in
/// the library), so that the program can be seen working without a collection point and without a real sensor. SEPARATION: their state is in «prova.json», their readings in
/// «prova.sqlite», their invented model in «prova_modello.csv», three files NEXT to sensori.json; sensori.json and the real archive are never touched, not even by a line in the
/// register of the changes. Nothing here comes from a request: names, codes, paths and numbers are decided by the program. Removing them deletes those files: the only place
/// where readings are deleted, and only invented ones.
/// </summary>
public sealed class SensoriDiProva:IDisposable
{
    public const string FileStato="prova.json",FileArchivio="prova.sqlite",FileModello="prova_modello.csv";
    public const string CodiceModello="PROVA-MODELLO";
    /// <summary>The most live instants written by one step of the generator (two minutes): a longer stop (the computer slept, the program was off) stays a hole.</summary>
    public const int MaxIstantiPerPasso=24;
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private readonly object gate=new();
    private readonly string folder;
    private readonly DecisioneArrivo decide;
    private ILogger? log;
    private FintiAttivi? active;
    private long seed;private DateTime origin,created,lastGenerated;
    private string? warning;
    public ILogger? Log{set{lock(gate)log=value;}}

    public SensoriDiProva(string folder,DecisioneArrivo decide,ILogger? log=null){this.folder=Path.GetFullPath(folder);this.decide=decide;this.log=log;}

    public string PercorsoStato=>Path.Combine(folder,FileStato);
    public string PercorsoArchivio=>Path.Combine(folder,FileArchivio);
    public string PercorsoModello=>Path.Combine(folder,FileModello);
    /// <summary>Every file the invented sensors may leave on the disk (the two service files of SQLite included).</summary>
    public IReadOnlyList<string> File=>new[]{PercorsoArchivio,PercorsoArchivio+"-wal",PercorsoArchivio+"-shm",PercorsoModello,PercorsoStato};

    /// <summary>The invented sensors when they are active (null otherwise). The answer is a snapshot: a route uses it for one request.</summary>
    public FintiAttivi? Attivi{get{lock(gate)return active;}}
    /// <summary>A sentence when something of the invented sensors is not as it should be (a state file that cannot be read, files that could not be deleted); null otherwise.</summary>
    public string? Avviso{get{lock(gate)return warning;}}
    private string? rebuiltFrom,rebuildFailed;
    /// <summary>v0.4.41 (design 23.5) · The method of the invented archive found at start and rebuilt (null: nothing was rebuilt, or the rebuilding FAILED: see <see cref="RifacimentoFallito"/>). The real archive is never rebuilt.</summary>
    public string? RifattoDa{get{lock(gate)return rebuiltFrom;}}
    /// <summary>v0.4.41 (design 23.10, point 4) · Set when the rebuilding of an older invented archive FAILED: the method found and why, in one sentence for the log. Null otherwise.</summary>
    public string? RifacimentoFallito{get{lock(gate)return rebuildFailed;}}

    /// <summary>
    /// v0.4.41 (design 23.10, point 4) · What a rebuilding of the invented archive leaves in the state, decided in ONE pure place from the outcome of the new start: «RifattoDa» is set ONLY when
    /// it succeeded; when it failed the invented sensors are NOT active, «RifacimentoFallito» says the method and the reason, and the warning for the page says so.
    /// </summary>
    public static (string? RifattoDa,string? Fallito,string? Avviso,bool Attivo) EsitoRifacimento(string method,bool riuscito,string frase)
    {
        string found=method.Length==0?"(non dichiarato)":method;
        if(riuscito)return (found,null,null,true);
        return (null,"rebuilding FAILED: the invented archive made by «"+found+"» could not be rebuilt ("+frase+"); the invented sensors are not started",
            "I sensori finti salvati da una versione precedente non si sono potuti rifare: non sono partiti. "+frase+" Con «Togli i sensori finti» si cancellano i loro file.",false);
    }
    public (long Seme,DateTime OrigineUtc,DateTime CreatiUtc)? Parametri{get{lock(gate)return active is null?null:(seed,origin,created);}}

    // v0.4.41 (design 23.5) · the three zones of the invented sensors (each says that it is invented)
    public const string ZonaSala="Sala riunioni (finta)",ZonaCentrale="Centrale tecnica (finta)",ZonaUffici="Uffici (finti)";
    /// <summary>
    /// The invented sensors: constants of the program. Every name says «(finto)», every code has the reserved prefix. v0.4.41 (design 23.5, «sensori finti v2»): seven of them,
    /// a small circuit: the four of v0.4.40 (same codes, same order) and three sub-counters of «PROVA-ENERGIA» (the main counter), one reading every five minutes; the power is
    /// associated with the main counter; every sensor has a zone. The links are among invented sensors only (they live in their own configuration).
    /// </summary>
    public static IReadOnlyList<(Sensore Sensore,TipoFinto Tipo)> Elenco()
    {
        string main=SensoriFinti.Prefisso+"ENERGIA";
        Sensore S(string code,string name,string unit,string kind,string zone,IReadOnlyList<Soglia>? limits=null,int expected=SensoriFinti.IntervalloAttesoSecondi,string? parent=null,string? meter=null)
            =>new(code,name,"prova/"+code.ToLowerInvariant(),"",unit,kind,1,"Sala di prova (finta)",null,expected,limits){Zona=zone,Padre=parent,ContatoreAssociato=meter};
        return new[]
        {
            (S(SensoriFinti.Prefisso+"CO2","CO₂ sala (finto)","ppm","INSTANT",ZonaSala,new[]{new Soglia("CO2-1000","CO₂ sopra 1000 ppm (finto)","sopra",1000000,10)}),TipoFinto.Co2),
            (S(SensoriFinti.Prefisso+"TEMPERATURA","Temperatura sala (finto)","C","INSTANT",ZonaSala),TipoFinto.Temperatura),
            (S(SensoriFinti.Prefisso+"POTENZA","Potenza elettrica (finto)","kW","INSTANT",ZonaCentrale,meter:main),TipoFinto.Potenza),
            (S(main,"Contatore di energia (finto)","kWh","CUMULATIVE",ZonaCentrale),TipoFinto.Energia),
            (S(main+"-CLIMA","Sottocontatore clima (finto)","kWh","CUMULATIVE",ZonaCentrale,null,SensoriFinti.PassoSottocontatoriSecondi,main),TipoFinto.EnergiaClima),
            (S(main+"-LUCI","Sottocontatore luci (finto)","kWh","CUMULATIVE",ZonaUffici,null,SensoriFinti.PassoSottocontatoriSecondi,main),TipoFinto.EnergiaLuci),
            (S(main+"-PRESE","Sottocontatore prese (finto)","kWh","CUMULATIVE",ZonaUffici,null,SensoriFinti.PassoSottocontatoriSecondi,main),TipoFinto.EnergiaPrese)
        };
    }

    private Configurazione Configura()
    {
        var model=new Modello(CodiceModello,"Modello di prova (finto)",PercorsoModello,FileModello,"Electricity:Facility",false,new[]{SensoriFinti.Prefisso+"ENERGIA"},true)
            {Formato=ModelloEnergyPlus.Formato,UnitaFile="J"};
        var empty=Configurazione.Vuota;
        return new Configurazione(empty.Punto,empty.Ascolto,Elenco().Select(x=>x.Sensore).ToList(),Array.Empty<StimaOccupanti>(),new[]{model});
    }

    private static DateTime Secondo(DateTime t)=>new(t.Ticks-t.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
    private static string Iso(DateTime t)=>t.ToString(Archivio.Iso,Inv);

    /// <summary>The rows of one instant for every sensor (a silent sensor gives none).</summary>
    private void Righe(List<(Sensore,DateTime,long)> rows,DateTime at)
    {
        foreach(var (s,kind) in Elenco())
            if(SensoriFinti.Valore(kind,seed,origin,at) is long v)rows.Add((s,at,v));
    }

    private FintiAttivi Apri()
    {
        var config=Configura();
        if(!System.IO.File.Exists(PercorsoModello))System.IO.File.WriteAllText(PercorsoModello,SensoriFinti.FileModello(),new UTF8Encoding(false));
        var archive=new Archivio(PercorsoArchivio,config.Sensori,decide){DiProva=true};
        try{archive.Apri();}catch{archive.Dispose();throw;}
        return new FintiAttivi(config,archive,new RegistroModelli(config.ElencoModelli,log));
    }

    /// <summary>
    /// At the start of the program (design 22.3, rule 7): with a readable «prova.json» the invented sensors go on; the time the program was off stays a hole. Without it, files
    /// left behind by an interrupted creation are removed. A state file that cannot be read never stops the program: the sentence is kept for the page.
    /// </summary>
    public void Riprendi(DateTime nowUtc)
    {
        lock(gate)
        {
            if(!System.IO.File.Exists(PercorsoStato))return;   // nothing is deleted at start: files are deleted only by the two explicit actions of the page
            try
            {
                using var doc=JsonDocument.Parse(System.IO.File.ReadAllText(PercorsoStato,Encoding.UTF8));
                var root=doc.RootElement;
                // v0.4.41 (design 23.5) · an invented archive made by an older method (v0.4.40: four sensors) is REBUILT: the files of the invented sensors (and only those) are
                // deleted and made again with the past of 24 hours. The real archive and sensori.json are never rebuilt nor touched.
                string method=root.TryGetProperty("metodo",out var mp)&&mp.ValueKind==JsonValueKind.String?mp.GetString()??"":"";
                if(method!=SensoriFinti.Metodo)
                {
                    var again=Avvia(nowUtc);
                    var outcome=EsitoRifacimento(method,again.Riuscito,again.Frase);
                    rebuiltFrom=outcome.RifattoDa;rebuildFailed=outcome.Fallito;   // told in the log by the program once its logger exists (the start comes before it)
                    if(!outcome.Attivo){active=null;warning=outcome.Avviso;}
                    return;
                }
                seed=root.GetProperty("seme").GetInt64();
                created=DateTime.ParseExact(root.GetProperty("creati_utc").GetString()??"",Archivio.Iso,Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
                origin=DateTime.ParseExact(root.GetProperty("origine_utc").GetString()??"",Archivio.Iso,Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
                active=Apri();
                lastGenerated=Secondo(nowUtc).AddSeconds(-SensoriFinti.PassoSecondi);
                warning=null;
                log?.LogWarning("INVENTED sensors are active (state file found): their readings are generated by the program, in a separate archive");
            }
            catch(Exception ex)
            {
                active=null;
                warning="Il file dei sensori di prova (prova.json) non si può leggere: i sensori finti non sono partiti. Con «Togli i sensori finti» si cancellano i loro file.";
                log?.LogError("The state file of the invented sensors cannot be used ({Reason}): they are not started",ex.Message);
            }
        }
    }

    /// <summary>
    /// «Prova con sensori finti» (design 22.3, rules 1 and 2): writes the invented model, opens the separate archive, generates the last 24 hours (one reading a minute) and, last,
    /// writes «prova.json». Already active: refused.
    /// </summary>
    public (bool Riuscito,int Stato,string Frase) Avvia(DateTime nowUtc)
    {
        lock(gate)
        {
            if(active is not null)return (false,409,"I sensori finti sono già attivi.");
            try
            {
                if(!Cancella(out string? left))return (false,500,left!);   // nothing of an older trial may be mixed with the new one
                Directory.CreateDirectory(folder);
                seed=SensoriFinti.SemePredefinito;created=Secondo(nowUtc);origin=SensoriFinti.Origine(created);
                var opened=Apri();
                try
                {
                    var rows=new List<(Sensore,DateTime,long)>();
                    DateTime last=created.AddHours(-SensoriFinti.OrePassato);
                    foreach(var at in SensoriFinti.IstantiPassato(created)){Righe(rows,at);last=at;}
                    opened.Archivio.RegistraGenerate(rows,created);
                    opened.Archivio.Checkpoint();   // v0.4.43 (O-1): 139'000 rows were written in one transaction; without this the WAL file stays as big as the data (53 MB on disk instead of 26)
                    lastGenerated=last;
                    string json=JsonSerializer.Serialize(new Dictionary<string,object>{["nota"]=SensoriFinti.FraseBanner,["metodo"]=SensoriFinti.Metodo,["attivi"]=true,["seme"]=seed,
                        ["creati_utc"]=Iso(created),["origine_utc"]=Iso(origin)},new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
                    string tmp=PercorsoStato+".nuovo";
                    System.IO.File.WriteAllText(tmp,json+"\n",new UTF8Encoding(false));
                    System.IO.File.Move(tmp,PercorsoStato,true);
                }
                catch{opened.Archivio.Dispose();Cancella(out _);throw;}
                active=opened;warning=null;
                log?.LogWarning("INVENTED sensors started from the page: {Count} sensors, readings generated by the program in a separate archive",opened.Config.Sensori.Count);
                return (true,200,"Sensori finti avviati.");
            }
            catch(Exception ex)
            {
                log?.LogError("The invented sensors could not be started ({Reason})",ex.Message);
                return (false,500,"I sensori finti non si sono potuti avviare: il programma non riesce a scrivere i loro file nella cartella dei dati.");
            }
        }
    }

    /// <summary>Deletes every file of the invented sensors. False with a sentence if one of them cannot be deleted.</summary>
    private bool Cancella(out string? sentence)
    {
        sentence=null;bool ok=true;
        foreach(string f in File.Append(PercorsoStato+".nuovo"))
        {
            try{if(System.IO.File.Exists(f))System.IO.File.Delete(f);}
            catch(Exception ex){ok=false;log?.LogError("A file of the invented sensors could not be deleted ({Reason})",ex.Message);}
        }
        if(!ok)sentence="Non tutti i file dei sensori finti si sono lasciati cancellare (forse sono ancora in uso): riprovare fra un momento con «Togli i sensori finti».";
        return ok;
    }

    /// <summary>
    /// «Togli i sensori finti» (design 22.3, rule 6): stops the generator, forgets the invented sensors and DELETES their files (state, archive, model). The real archive and
    /// sensori.json are not opened, not read and not written here.
    /// </summary>
    public (bool Riuscito,int Stato,string Frase) Togli()
    {
        lock(gate)
        {
            bool something=active is not null||warning is not null||File.Any(System.IO.File.Exists);
            if(!something)return (false,409,"Non ci sono sensori finti da togliere.");
            var old=active;active=null;
            try{old?.Archivio.Dispose();}catch(Exception){/* closing never stops the removal */}
            if(!Cancella(out string? left)){warning=left;return (false,500,left!);}
            warning=null;
            log?.LogWarning("INVENTED sensors removed from the page: their files were deleted");
            return (true,200,"Sensori finti tolti: le letture finte sono state cancellate. Le letture vere non sono state toccate.");
        }
    }

    /// <summary>One step of the generator: the live instants (multiples of five seconds) not written yet, up to now. Returns how many readings were written.</summary>
    public int Genera(DateTime nowUtc)
    {
        lock(gate)
        {
            if(active is null)return 0;
            var instants=SensoriFinti.IstantiVivi(lastGenerated,Secondo(nowUtc),MaxIstantiPerPasso);
            if(instants.Count==0)return 0;
            var rows=new List<(Sensore,DateTime,long)>();
            foreach(var at in instants)Righe(rows,at);
            int n=active.Archivio.RegistraGenerate(rows,nowUtc);
            lastGenerated=instants[^1];
            return n;
        }
    }

    public void Dispose(){lock(gate){try{active?.Archivio.Dispose();}catch(Exception){/* shutting down */}active=null;}}
}

/// <summary>v0.4.40 (design 22.3) · The generator runs inside the program: one step a second (it writes only when a multiple of five seconds has passed). No MQTT, no network.</summary>
public sealed class ServizioProva(SensoriDiProva prova,ILogger<ServizioProva> log,TimeProvider time):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try{prova.Genera(time.Utc());}
            catch(Exception ex){log.LogError("The generator of the invented sensors could not write ({Reason}): it tries again",ex.Message);}
            try{await Task.Delay(1000,stoppingToken);}catch(OperationCanceledException){break;}
        }
    }
}
