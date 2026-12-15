using SwissFm.Domain;
using SwissFm.Application;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SwissFm.Collector;

// v0.4.31 · The configuration file (sensori.json): read once at start, checked completely, every problem told in a plain Italian
// sentence that names the field. Nothing here prints a value of «password» or «chiave».
public sealed record PuntoDiRaccolta(string Indirizzo,int Porta,string Utente,string Password,bool Tls,string NomeCliente)
{
    /// <summary>v0.4.34 (design 15.4) · «Another computer»: the address of the collection point is not localhost, 127.0.0.1 or ::1.</summary>
    public bool AltroComputer=>Indirizzo.Trim().ToLowerInvariant() is not ("localhost" or "127.0.0.1" or "::1" or "[::1]");
    /// <summary>v0.4.35 (design 17) · The collection point is set when it has an address. Without one the program starts «da configurare» and makes no connection attempt.</summary>
    public bool Impostato=>Indirizzo.Trim().Length>0;
    /// <summary>v0.4.34 · The user or the password would travel in clear text to another computer (no TLS).</summary>
    public bool PasswordInChiaro=>Impostato&&!Tls&&AltroComputer&&(Utente.Length>0||Password.Length>0);
}
public sealed record Ascolto(string Indirizzo,int Porta,string Chiave)
{
    /// <summary>Listening only on this computer (the default). Anything else needs a key.</summary>
    public bool Locale=>Indirizzo.ToLowerInvariant() is "localhost" or "127.0.0.1" or "::1";
}
// v0.4.32 · A threshold of a sensor: «Confronto» is "sopra" or "sotto"; «ValoreMilli» is the value in thousandths (same unit as the readings).
// v0.4.39 (design 21.5) · «PausaMinuti»: episodes closer than this to the previous one belong to the same event («superamenti v2»); 0 = every episode is an event.
// (a property, not a parameter: the constructor of the record stays the one of v0.4.32)
public sealed record Soglia(string Codice,string Nome,string Confronto,long ValoreMilli,int DurataMinimaMinuti)
{
    public int PausaMinuti{get;init;}
}
// v0.4.32 · Directory of the sensor (all new fields optional): where it is, since when it exists, how often it must transmit, its thresholds.
public sealed record Sensore(string Codice,string Nome,string Indirizzo,string Valore,string Unita,string Tipo,int IntervalloMinimo,
    string Locale="",DateTime? InServizioDal=null,int IntervalloAttesoSecondi=300,IReadOnlyList<Soglia>? Soglie=null)
{
    // v0.4.39 (design 21.2, 21.5) · the plausible consumption of a counter in one hour (thousandths of the unit; null = no limit), and after how many minutes without a valid reading
    // a silence begins (null = 12·T). Properties, not parameters: the constructor of the record stays the one of v0.4.32.
    // Experimental strict resolution in the declared unit; no rounding of accepted values.
    public decimal? RisoluzioneEsatta{get;init;}
    public long? LimiteOrarioMinMilli{get;init;}
    public long? LimiteOrarioMaxMilli{get;init;}
    public int? SilenzioMinuti{get;init;}
    // v0.4.41 (design 23.1, 23.3, 23.4, 23.7) · the links between sensors, all optional: the main counter of a counter («padre»), the limit of the share of the rest of a main
    // counter (percent, one decimal at most), the energy counter of the same circuit of a power sensor, and the zone (a free text that only groups the sensors on screen).
    public string? Padre{get;init;}
    public decimal? RestoMassimoPct{get;init;}
    public string? ContatoreAssociato{get;init;}
    public string Zona{get;init;}="";
    /// <summary>v0.4.41 (design 23.3) · A power sensor: a value of the moment in kW or W.</summary>
    public bool Potenza=>Tipo=="INSTANT"&&Unita is "kW" or "W";
    /// <summary>v0.4.39 (design 21.1) · A counter is a sensor of kind CUMULATIVE («contatore che sale»): no other field says it.</summary>
    public bool Contatore=>Tipo=="CUMULATIVE";
    /// <summary>v0.4.40 (design 22.3) · An invented sensor («sensore di prova»): its code has the reserved prefix. It never lives in sensori.json nor in the real archive.</summary>
    public bool Finto=>SwissFm.Analisi.SensoriFinti.Riservato(Codice);
    public SwissFm.Analisi.LimitiOrari LimitiOrari=>new(LimiteOrarioMinMilli,LimiteOrarioMaxMilli);
    public IReadOnlyList<Soglia> ElencoSoglie=>Soglie??Array.Empty<Soglia>();
}
public sealed record StimaOccupanti(string CodiceCo2,double VolumeM3,double RicambiOra);
// v0.4.33 · A model of reference (CityEnergyAnalyst): «File» is the full path, «FileScritto» the text as written in the configuration; «Contatore» true: the sensors
// are cumulative meters in kWh; false: instantaneous powers in kW or W.
public sealed record Modello(string Codice,string Nome,string File,string FileScritto,string Colonna,bool Legale,IReadOnlyList<string> Sensori,bool Contatore)
{
    /// <summary>v0.4.40 (design 22.2) · The format recognised from the file («CEA» or «ENERGYPLUS») and, for EnergyPlus, the unit written in the name of the column. Properties: the constructor stays the one of v0.4.33.</summary>
    public string Formato{get;init;}=SwissFm.Analisi.ModelloEnergyPlus.FormatoCea;
    public string? UnitaFile{get;init;}
    public bool AssenteAllAvvio{get;init;}
    public string FraseFormato=>AssenteAllAvvio?"Modello assente all’avvio: ricaricare la configurazione validata.":SwissFm.Analisi.ModelloEnergyPlus.Frase(Formato,UnitaFile);
}
// v0.4.34 (design 15.4) · The two explicit consents to travel in clear text: the password of the collection point towards another computer, and the page of the program
// listening on the network (the key of the interface travels in clear text, there is no HTTPS). Both default to false.
public sealed record Configurazione(PuntoDiRaccolta Punto,Ascolto Ascolto,IReadOnlyList<Sensore> Sensori,IReadOnlyList<StimaOccupanti> Stime,IReadOnlyList<Modello>? Modelli=null,
    bool ConsentiPasswordInChiaro=false,bool ConsentiAscoltoInChiaro=false)
{
    public IReadOnlyList<Modello> ElencoModelli=>Modelli??Array.Empty<Modello>();
    /// <summary>R0 REV11 · «conservazione_ricevute_giorni»: after how many days an MQTT delivery receipt may be removed (30 when the file does not say). A property: the constructor stays the one of v0.4.34.</summary>
    public int ConservazioneRicevuteGiorni{get;init;}=SwissFm.Collector.ArchivioDati.Archivio.ConservazioneRicevutePredefinitaGiorni;
    /// <summary>
    /// v0.4.35 (design 17) · The empty configuration, valid: no sensor, collection point not set, listening on this computer only. It is what the program uses when there is no
    /// configuration file at all; the first change made from the page writes the file.
    /// </summary>
    /// <summary>v0.4.35 · The port of the page when there is no file: 8766, or the one in RACCOGLITORE_PORTA (used by the proofs, which must not take the usual port).</summary>
    public static int PortaPredefinita()=>int.TryParse(Environment.GetEnvironmentVariable("RACCOGLITORE_PORTA"),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int p)&&p is >= 1024 and <= 65535?p:8766;
    public static Configurazione Vuota=>new(new PuntoDiRaccolta("",1883,"","",false,LettoreConfigurazione.NomeClientePredefinito()),new Ascolto("localhost",PortaPredefinita(),""),
        Array.Empty<Sensore>(),Array.Empty<StimaOccupanti>(),Array.Empty<Modello>());
}

public static class LettoreConfigurazione
{
    // The units of TelemetryService (kept in the same order); a test of the checks compares nothing here, the list is the one of the channels.
    public static readonly string[] Unita=RegistroMetrologico.CodiciStorici();
    public static readonly string[] Tipi={"INSTANT","CUMULATIVE","STATE"};
    public const int ChiaveMinima=24;
    /// <summary>v0.4.40 (design 22.3, rule 3) · Why a code that starts with the reserved prefix is refused, for a sensor and for a model (file and page: the same sentence).</summary>
    public const string FrasePrefissoRiservato="i codici che cominciano con «PROVA-» sono riservati ai sensori di prova (finti) del programma: scegliere un altro codice.";
    private static readonly Regex Codice=new(@"^[A-Za-z0-9][A-Za-z0-9_:.\-/]{0,99}$",RegexOptions.CultureInvariant|RegexOptions.Compiled);
    private static readonly Regex NomeCliente=new(@"^[A-Za-z0-9_\-]{1,64}$",RegexOptions.CultureInvariant|RegexOptions.Compiled);
    /// <summary>v0.4.35 · The name of the MQTT client when the file gives none: stable for this computer (the broker keeps the session by this name).</summary>
    public static string NomeClientePredefinito()=>"raccoglitore-"+new string(Environment.MachineName.Where(char.IsLetterOrDigit).Take(40).ToArray());

    public const string Esempio="""
        {
          "punto_di_raccolta": { "indirizzo": "localhost", "porta": 1883, "utente": "", "password": "", "tls": false, "nome_cliente": "" },
          "ascolto": { "indirizzo": "localhost", "porta": 8766, "chiave": "" },
          "sensori": [
            { "codice": "CO2-SALA", "nome": "CO₂ sala riunioni", "indirizzo": "edificio/sala/co2", "valore": "", "unita": "ppm", "tipo": "INSTANT", "intervallo_minimo_secondi": 60,
              "locale": "Sala riunioni, primo piano", "in_servizio_dal": "2026-01-01", "intervallo_atteso_secondi": 300,
              "soglie": [ { "codice": "CO2-1000", "nome": "CO₂ sopra 1000 ppm", "confronto": "sopra", "valore": 1000, "durata_minima_minuti": 10 } ] }
          ],
          "stime_occupanti": [
            { "codice_co2": "CO2-SALA", "volume_m3": 120, "ricambi_ora": 1.5 }
          ],
          // v0.4.34 · Il programma non parte se la password del punto di raccolta viaggerebbe in chiaro verso un altro computer (senza "tls": true), né se la pagina
          // ascolta sulla rete (la chiave viaggia in chiaro, senza HTTPS), a meno di scrivere qui, fuori dai blocchi, uno o entrambi i consensi:
          // "consenti_password_in_chiaro": true,
          // "consenti_ascolto_in_chiaro": true,
          // R0 REV11 · Dopo quanti giorni una ricevuta di consegna MQTT (eventi con identità) può essere tolta dal registro: da 1 a 3650, 30 se non è scritto.
          // Deve essere più lungo del tempo per cui il punto di raccolta tiene i messaggi non confermati.
          // "conservazione_ricevute_giorni": 30,
          // v0.4.33 · Modelli di riferimento (CityEnergyAnalyst). Vuoto di proposito: il file di un modello deve esistere, altrimenti il programma non parte.
          // Per aggiungerne uno togliere le due barre dalle righe qui sotto, scrivere il percorso del file (relativo a questa cartella) e i codici dei sensori.
          // Contatori cumulativi in kWh (tipo CUMULATIVE) oppure potenze in kW o W (tipo INSTANT), non mescolati. Vedere il LEGGIMI.
          "modelli": [
            // { "codice": "EDIFICIO-A", "nome": "Edificio A, elettricità", "file": "modelli/edificio_a.csv", "colonna": "E_sys_kWh",
            //   "ora_del_modello": "solare", "sensori": ["ENERGIA-A"] }
          ]
        }
        """;

    public static (Configurazione? Config,List<string> Errori) Leggi(string path) => LeggiConModelloOpzionale(path,false);

    public static (Configurazione? Config,List<string> Errori) LeggiConModelloOpzionale(string path,bool consentiModelloAssente)
    {
        string folder=Path.GetDirectoryName(Path.GetFullPath(path))??".";
        var errors=new List<string>();
        string text;
        try{text=File.ReadAllText(path);}
        catch(FileNotFoundException){return (null,new(){"Il file di configurazione non esiste: "+path+". Per crearne uno d'esempio avviare il programma con --esempio."});}
        catch(DirectoryNotFoundException){return (null,new(){"Il file di configurazione non esiste: "+path+". Per crearne uno d'esempio avviare il programma con --esempio."});}
        catch(Exception ex){return (null,new(){"Il file di configurazione non si può leggere ("+ex.Message+"): "+path});}
        return AnalizzaConModelloOpzionale(text,errors,folder,consentiModelloAssente);
    }

    /// <param name="cartella">The folder of the configuration file: the files of the models are relative to it (the current folder if null).</param>
    public static (Configurazione? Config,List<string> Errori) Analizza(string text,List<string>? errors=null,string? cartella=null) => AnalizzaConModelloOpzionale(text,errors,cartella,false);

    public static (Configurazione? Config,List<string> Errori) AnalizzaConModelloOpzionale(string text,List<string>? errors=null,string? cartella=null,bool consentiModelloAssente=false)
    {
        errors??=new();
        JsonDocument doc;
        try{doc=JsonDocument.Parse(text,new JsonDocumentOptions{AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip,MaxDepth=16});}
        catch(JsonException ex){return (null,new(){"Il file di configurazione non è scritto correttamente (riga "+((ex.LineNumber??0)+1).ToString(CultureInfo.InvariantCulture)+"): controllare virgole, virgolette e parentesi."});}
        using(doc)
        {
            var root=doc.RootElement;
            if(!Obj(root,"il file",new[]{"punto_di_raccolta","ascolto","sensori","stime_occupanti","modelli","consenti_password_in_chiaro","consenti_ascolto_in_chiaro","conservazione_ricevute_giorni"},errors))return (null,errors);
            // v0.4.34 (design 15.4) · the two explicit consents (both false when absent)
            bool allowPassword=Bool(root,"consenti_password_in_chiaro","consenti_password_in_chiaro",false,errors);
            bool allowListening=Bool(root,"consenti_ascolto_in_chiaro","consenti_ascolto_in_chiaro",false,errors);
            // R0 REV11 · retention of the MQTT delivery receipts, in days (absent = 30; below 1 or above 3650 is an error of the file)
            int receiptDays=Int(root,"conservazione_ricevute_giorni","conservazione_ricevute_giorni",SwissFm.Collector.ArchivioDati.Archivio.ConservazioneRicevutePredefinitaGiorni,1,SwissFm.Collector.ArchivioDati.Archivio.ConservazioneRicevuteMassimaGiorni,errors);

            // --- punto_di_raccolta ---
            string host="",user="",password="",client="";int port=1883;bool tls=false;
            if(root.TryGetProperty("punto_di_raccolta",out var pr)&&Obj(pr,"punto_di_raccolta",new[]{"indirizzo","porta","utente","password","tls","nome_cliente"},errors))
            {
                host=Str(pr,"indirizzo","punto_di_raccolta.indirizzo",false,"",200,errors);   // v0.4.35: empty or missing = not set («da configurare»)
                port=Int(pr,"porta","punto_di_raccolta.porta",1883,1,65535,errors);
                user=Str(pr,"utente","punto_di_raccolta.utente",false,"",256,errors);
                password=Str(pr,"password","punto_di_raccolta.password",false,"",256,errors);
                if(password.Length>0&&user.Length==0)errors.Add("Campo «punto_di_raccolta.utente»: se «punto_di_raccolta.password» è compilato serve anche il nome utente; la password non verrà inviata da sola.");
                tls=Bool(pr,"tls","punto_di_raccolta.tls",false,errors);
                client=Str(pr,"nome_cliente","punto_di_raccolta.nome_cliente",false,"",64,errors);
                if(client.Length>0&&!NomeCliente.IsMatch(client))errors.Add("Campo «punto_di_raccolta.nome_cliente»: usare solo lettere senza accenti, cifre, _ e -, al massimo 64 caratteri.");
            }
            if(client.Length==0)client=NomeClientePredefinito();

            // --- ascolto ---
            string listen="localhost",key="";int listenPort=8766;
            if(root.TryGetProperty("ascolto",out var asc)&&Obj(asc,"ascolto",new[]{"indirizzo","porta","chiave"},errors))
            {
                listen=Str(asc,"indirizzo","ascolto.indirizzo",false,"localhost",100,errors);
                listenPort=Int(asc,"porta","ascolto.porta",8766,1,65535,errors);
                key=Str(asc,"chiave","ascolto.chiave",false,"",200,errors);
            }
            var listening=new Ascolto(listen,listenPort,key);
            if(!listening.Locale)
            {
                if(!System.Net.IPAddress.TryParse(listen,out _))
                    errors.Add("Campo «ascolto.indirizzo»: scrivere «localhost» oppure un indirizzo IP (per esempio 0.0.0.0 per ascoltare su tutta la rete).");
                else if(key.Length<ChiaveMinima)
                    errors.Add("Campo «ascolto.chiave»: se il programma ascolta sulla rete (non solo su questo computer) serve una chiave di almeno "+ChiaveMinima.ToString(CultureInfo.InvariantCulture)
                        +" caratteri; ora ne ha "+key.Length.ToString(CultureInfo.InvariantCulture)+". Il programma non parte senza.");
            }

            // --- sensori ---
            var sensors=new List<Sensore>();
            // v0.4.35 (design 17) · no sensor is a valid configuration («sensori» missing or empty): the program starts and shows «Primi passi»
            if(!root.TryGetProperty("sensori",out var sa)||sa.ValueKind==JsonValueKind.Null){/* none yet */}
            else if(sa.ValueKind!=JsonValueKind.Array)errors.Add("Campo «sensori»: deve essere un elenco.");
            else
            {
                if(sa.GetArrayLength()>2000)errors.Add("Campo «sensori»: troppi sensori (al massimo 2000).");
                var seen=new HashSet<string>(StringComparer.Ordinal);
                int i=0;
                foreach(var s in sa.EnumerateArray().Take(2000))
                {
                    string p="sensori["+(++i).ToString(CultureInfo.InvariantCulture)+"]";
                    if(!Obj(s,p,new[]{"codice","nome","indirizzo","valore","unita","tipo","intervallo_minimo_secondi","locale","in_servizio_dal","intervallo_atteso_secondi","soglie","limite_orario_min","limite_orario_max","silenzio_minuti","padre","resto_massimo_percento","contatore_associato","zona","risoluzione_esatta"},errors))continue;
                    string code=Str(s,"codice",p+".codice",true,"",100,errors);
                    if(code.Length>0&&!Codice.IsMatch(code))errors.Add("Campo «"+p+".codice»: usare lettere senza accenti, cifre e i segni _ : . - /, deve iniziare con una lettera o una cifra, al massimo 100 caratteri.");
                    // v0.4.40 (design 22.3, rule 3) · the prefix of the invented sensors is reserved: a real sensor can never be mistaken for one of them
                    else if(code.Length>0&&SwissFm.Analisi.SensoriFinti.Riservato(code))errors.Add("Campo «"+p+".codice»: "+FrasePrefissoRiservato);
                    else if(code.Length>0&&!seen.Add(code))errors.Add("Campo «"+p+".codice»: il codice «"+code+"» è già usato da un altro sensore; ogni sensore ha un codice diverso.");
                    string name=Str(s,"nome",p+".nome",false,code,200,errors);
                    string topic=Str(s,"indirizzo",p+".indirizzo",true,"",200,errors);
                    if(topic.Length>0)
                    {
                        try{topic=LiveTelemetryService.Topic(topic);}
                        catch(ArgumentException ex){errors.Add("Campo «"+p+".indirizzo»: "+ex.Message);}
                    }
                    string vkey=Str(s,"valore",p+".valore",false,"",80,errors);
                    try{vkey=LiveTelemetryService.ValueKey(vkey);}
                    catch(ArgumentException ex){errors.Add("Campo «"+p+".valore»: "+ex.Message);}
                    string unit=Str(s,"unita",p+".unita",true,"",20,errors);
                    if(unit.Length>0&&!Unita.Contains(unit))errors.Add("Campo «"+p+".unita»: «"+unit+"» non è un'unità ammessa; ammesse: "+string.Join(", ",Unita)+".");
                    string kind=Str(s,"tipo",p+".tipo",false,"INSTANT",20,errors);
                    if(!Tipi.Contains(kind))errors.Add("Campo «"+p+".tipo»: «"+kind+"» non è ammesso; scrivere INSTANT (valore del momento), CUMULATIVE (contatore che sale) oppure STATE (0 o 1).");
                    decimal? resolution=null;
                    if(s.TryGetProperty("risoluzione_esatta",out var res)&&res.ValueKind!=JsonValueKind.Null)
                    {
                        if(res.ValueKind!=JsonValueKind.Number||!res.TryGetDecimal(out decimal step)||step<=0||!RegistroMetrologico.TryMilli(step,false,out _))
                            errors.Add("Campo «"+p+".risoluzione_esatta»: numero positivo rappresentabile esattamente in millesimi.");
                        else resolution=step;
                    }
                    int gap=Int(s,"intervallo_minimo_secondi",p+".intervallo_minimo_secondi",60,1,86400,errors);
                    // v0.4.32 · directory fields, all optional
                    string place=Str(s,"locale",p+".locale",false,"",200,errors);
                    DateTime? since=null;
                    if(s.TryGetProperty("in_servizio_dal",out var sv)&&sv.ValueKind!=JsonValueKind.Null)
                    {
                        if(sv.ValueKind!=JsonValueKind.String||!DateTime.TryParseExact(sv.GetString(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var sd))
                            errors.Add("Campo «"+p+".in_servizio_dal»: scrivere una data nella forma aaaa-mm-gg, per esempio 2026-01-31.");
                        else since=new DateTime(sd.Year,sd.Month,sd.Day,0,0,0,DateTimeKind.Utc);
                    }
                    int expected=Int(s,"intervallo_atteso_secondi",p+".intervallo_atteso_secondi",SwissFm.Analisi.Regole.IntervalloPredefinitoSecondi,
                        SwissFm.Analisi.Regole.IntervalloMinimoSecondi,SwissFm.Analisi.Regole.IntervalloMassimoSecondi,errors);
                    var limits=new List<Soglia>();
                    if(s.TryGetProperty("soglie",out var th)&&th.ValueKind!=JsonValueKind.Null)
                    {
                        if(th.ValueKind!=JsonValueKind.Array)errors.Add("Campo «"+p+".soglie»: deve essere un elenco (anche vuoto).");
                        else
                        {
                            if(th.GetArrayLength()>20)errors.Add("Campo «"+p+".soglie»: troppe soglie (al massimo 20 per sensore).");
                            var seenLimit=new HashSet<string>(StringComparer.Ordinal);int j=0;
                            foreach(var t in th.EnumerateArray().Take(20))
                            {
                                string q=p+".soglie["+(++j).ToString(CultureInfo.InvariantCulture)+"]";
                                if(!Obj(t,q,new[]{"codice","nome","confronto","valore","durata_minima_minuti","pausa_minuti"},errors))continue;
                                string lc=Str(t,"codice",q+".codice",true,"",100,errors);
                                if(lc.Length>0&&!Codice.IsMatch(lc))errors.Add("Campo «"+q+".codice»: usare lettere senza accenti, cifre e i segni _ : . - /, deve iniziare con una lettera o una cifra, al massimo 100 caratteri.");
                                else if(lc.Length>0&&!seenLimit.Add(lc))errors.Add("Campo «"+q+".codice»: il codice «"+lc+"» è già usato da un'altra soglia dello stesso sensore; ogni soglia ha un codice diverso.");
                                string ln=Str(t,"nome",q+".nome",false,lc,200,errors);
                                string cmp=Str(t,"confronto",q+".confronto",true,"",20,errors);
                                if(cmp.Length>0&&cmp is not ("sopra" or "sotto"))errors.Add("Campo «"+q+".confronto»: scrivere «sopra» (supera quando il valore è maggiore) oppure «sotto» (quando è minore).");
                                long milli=0;
                                if(!t.TryGetProperty("valore",out var vv)||vv.ValueKind==JsonValueKind.Null)errors.Add("Campo «"+q+".valore»: manca.");
                                else if(vv.ValueKind!=JsonValueKind.Number||!vv.TryGetDecimal(out decimal dv)||Math.Abs(dv)>9000000000m)errors.Add("Campo «"+q+".valore»: deve essere un numero (punto per i decimali).");
                                else if(decimal.Round(dv,3)!=dv)errors.Add("Campo «"+q+".valore»: al massimo tre decimali.");
                                else milli=decimal.ToInt64(dv*1000m);
                                int minutes=Int(t,"durata_minima_minuti",q+".durata_minima_minuti",SwissFm.Analisi.Regole.DurataMinimaPredefinitaMinuti,0,SwissFm.Analisi.Regole.DurataMinimaMassimaMinuti,errors);
                                // v0.4.39 (design 21.5) · the pause between two events of this threshold (optional; 0 when missing: every episode is an event, as before)
                                int pause=Int(t,"pausa_minuti",q+".pausa_minuti",0,0,SwissFm.Analisi.Regole.PausaMassimaMinuti,errors);
                                limits.Add(new Soglia(lc,ln.Length==0?lc:ln,cmp,milli,minutes){PausaMinuti=pause});
                            }
                        }
                    }
                    // v0.4.39 (design 21.2, 21.5, 21.7) · optional: the hourly limits of a counter and the silence limit
                    long? hourMin=Milli(s,"limite_orario_min",p+".limite_orario_min",errors),hourMax=Milli(s,"limite_orario_max",p+".limite_orario_max",errors);
                    foreach(string f in new[]{"limite_orario_min","limite_orario_max"})
                        if(s.TryGetProperty(f,out var lv)&&lv.ValueKind!=JsonValueKind.Null&&kind!="CUMULATIVE")
                            errors.Add("Campo «"+p+"."+f+"»: il limite orario vale solo per un contatore che sale (tipo CUMULATIVE); toglierlo, oppure cambiare il tipo del sensore.");
                    if(hourMin is long hmin&&hourMax is long hmax&&hmin>hmax)errors.Add("Campo «"+p+".limite_orario_min»: il minimo non può essere più grande del massimo («limite_orario_max»).");
                    int? silence=null;
                    if(s.TryGetProperty("silenzio_minuti",out var sil)&&sil.ValueKind!=JsonValueKind.Null)
                    {
                        int before=errors.Count;
                        int m=Int(s,"silenzio_minuti",p+".silenzio_minuti",1,1,SwissFm.Analisi.Regole.SilenzioMassimoMinuti,errors);
                        if(errors.Count==before)
                        {
                            if((long)m*60<(long)expected*SwissFm.Analisi.Regole.FattoreTolleranza)
                                errors.Add("Campo «"+p+".silenzio_minuti»: deve essere almeno il doppio dell'intervallo atteso del sensore ("+expected.ToString(CultureInfo.InvariantCulture)+" secondi), cioè almeno "
                                    +(((long)expected*SwissFm.Analisi.Regole.FattoreTolleranza+59)/60).ToString(CultureInfo.InvariantCulture)+" minuti.");
                            else silence=m;
                        }
                    }
                    // v0.4.41 (design 23.1, 23.3, 23.4, 23.7) · the links: read here, checked all together after the loop (a parent may be written further down in the file)
                    string parent=Str(s,"padre",p+".padre",false,"",100,errors),meter=Str(s,"contatore_associato",p+".contatore_associato",false,"",100,errors);
                    string zone=Str(s,"zona",p+".zona",false,"",SwissFm.Collector.Collegamenti.ZonaMassima,errors);
                    if(SwissFm.Collector.Collegamenti.ErroreZona(zone) is string zoneError){errors.Add("Campo «"+p+".zona»: "+zoneError);zone="";}
                    decimal? restLimit=null;
                    if(s.TryGetProperty("resto_massimo_percento",out var rl)&&rl.ValueKind!=JsonValueKind.Null)
                    {
                        if(rl.ValueKind!=JsonValueKind.Number||!rl.TryGetDecimal(out decimal rd)||rd<=0||rd>100)errors.Add("Campo «"+p+".resto_massimo_percento»: deve essere un numero maggiore di 0 e al più 100 (punto per i decimali).");
                        else if(decimal.Round(rd,1)!=rd)errors.Add("Campo «"+p+".resto_massimo_percento»: al massimo un decimale.");
                        else if(kind!="CUMULATIVE")errors.Add("Campo «"+p+".resto_massimo_percento»: il resto massimo vale solo per un contatore che sale (tipo CUMULATIVE); toglierlo, oppure cambiare il tipo del sensore.");
                        else restLimit=rd;
                    }
                    sensors.Add(new Sensore(code,name.Length==0?code:name,topic,vkey,unit,kind,gap,place,since,expected,limits){RisoluzioneEsatta=resolution,LimiteOrarioMinMilli=hourMin,LimiteOrarioMaxMilli=hourMax,SilenzioMinuti=silence,
                        Padre=parent.Length==0?null:parent,RestoMassimoPct=restLimit,ContatoreAssociato=meter.Length==0?null:meter,Zona=zone});
                }
                // v0.4.41 (design 23.1, 23.3) · the links between the sensors, checked in this ONE place (file and page): the sentences name the field of the sensor that declares the link
                errors.AddRange(SwissFm.Collector.Collegamenti.Controlla(sensors));
            }

            // --- stime_occupanti ---
            var estimates=new List<StimaOccupanti>();
            if(root.TryGetProperty("stime_occupanti",out var ea))
            {
                if(ea.ValueKind!=JsonValueKind.Array)errors.Add("Campo «stime_occupanti»: deve essere un elenco (anche vuoto).");
                else
                {
                    var seen=new HashSet<string>(StringComparer.Ordinal);int i=0;
                    foreach(var e in ea.EnumerateArray().Take(2000))
                    {
                        string p="stime_occupanti["+(++i).ToString(CultureInfo.InvariantCulture)+"]";
                        if(!Obj(e,p,new[]{"codice_co2","volume_m3","ricambi_ora"},errors))continue;
                        string co2=Str(e,"codice_co2",p+".codice_co2",true,"",100,errors);
                        double vol=Num(e,"volume_m3",p+".volume_m3",true,0.1,10000000,errors);
                        double ach=Num(e,"ricambi_ora",p+".ricambi_ora",true,0.01,100,errors);
                        if(co2.Length>0)
                        {
                            var target=sensors.FirstOrDefault(x=>x.Codice==co2);
                            if(target is null)errors.Add("Campo «"+p+".codice_co2»: nessun sensore ha il codice «"+co2+"».");
                            else if(target.Unita!="ppm"||target.Tipo!="INSTANT")errors.Add("Campo «"+p+".codice_co2»: il sensore «"+co2+"» deve misurare la CO₂ (unità ppm, tipo INSTANT).");
                            else if(!seen.Add(co2))errors.Add("Campo «"+p+".codice_co2»: per il sensore «"+co2+"» c'è già una stima.");
                        }
                        estimates.Add(new StimaOccupanti(co2,vol,ach));
                    }
                }
            }

            // --- modelli (v0.4.33) ---
            var models=new List<Modello>();
            if(root.TryGetProperty("modelli",out var ma)&&ma.ValueKind!=JsonValueKind.Null)
            {
                if(ma.ValueKind!=JsonValueKind.Array)errors.Add("Campo «modelli»: deve essere un elenco (anche vuoto).");
                else
                {
                    if(ma.GetArrayLength()>50)errors.Add("Campo «modelli»: troppi modelli (al massimo 50).");
                    var seen=new HashSet<string>(StringComparer.Ordinal);int i=0;
                    foreach(var m in ma.EnumerateArray().Take(50))
                    {
                        string p="modelli["+(++i).ToString(CultureInfo.InvariantCulture)+"]";
                        if(!Obj(m,p,new[]{"codice","nome","file","colonna","ora_del_modello","sensori"},errors))continue;
                        string code=Str(m,"codice",p+".codice",true,"",100,errors);
                        if(code.Length>0&&!Codice.IsMatch(code))errors.Add("Campo «"+p+".codice»: usare lettere senza accenti, cifre e i segni _ : . - /, deve iniziare con una lettera o una cifra, al massimo 100 caratteri.");
                        else if(code.Length>0&&SwissFm.Analisi.SensoriFinti.Riservato(code))errors.Add("Campo «"+p+".codice»: "+FrasePrefissoRiservato);   // v0.4.40 (design 22.3, rule 3)
                        else if(code.Length>0&&!seen.Add(code))errors.Add("Campo «"+p+".codice»: il codice «"+code+"» è già usato da un altro modello; ogni modello ha un codice diverso.");
                        string name=Str(m,"nome",p+".nome",false,code,200,errors);
                        string fileText=Str(m,"file",p+".file",true,"",500,errors);
                        string column=Str(m,"colonna",p+".colonna",true,"",100,errors);
                        string hour=Str(m,"ora_del_modello",p+".ora_del_modello",false,"solare",20,errors);
                        if(hour is not ("solare" or "legale"))errors.Add("Campo «"+p+".ora_del_modello»: scrivere «solare» (UTC+1 tutto l'anno) oppure «legale» (ora svizzera con l'ora estiva).");
                        // the sensors of the model: all cumulative meters in kWh, or all instantaneous powers in kW or W
                        var codes=new List<string>();bool? meter=null;
                        if(!m.TryGetProperty("sensori",out var sl)||sl.ValueKind==JsonValueKind.Null){errors.Add("Campo «"+p+".sensori»: manca. Serve l'elenco dei codici dei sensori che misurano questo edificio.");}
                        else if(sl.ValueKind!=JsonValueKind.Array){errors.Add("Campo «"+p+".sensori»: deve essere un elenco di codici fra virgolette.");}
                        else
                        {
                            if(sl.GetArrayLength()==0){errors.Add("Campo «"+p+".sensori»: l'elenco è vuoto, serve almeno un sensore.");}
                            if(sl.GetArrayLength()>100){errors.Add("Campo «"+p+".sensori»: troppi sensori (al massimo 100).");}
                            int j=0;string? firstName=null;
                            foreach(var e in sl.EnumerateArray().Take(100))
                            {
                                string q=p+".sensori["+(++j).ToString(CultureInfo.InvariantCulture)+"]";
                                if(e.ValueKind!=JsonValueKind.String){errors.Add("Campo «"+q+"»: deve essere un codice fra virgolette.");continue;}
                                string sc=e.GetString()??"";
                                var target=sensors.FirstOrDefault(x=>x.Codice==sc);
                                if(target is null){errors.Add("Campo «"+q+"»: nessun sensore ha il codice «"+sc+"».");continue;}
                                if(codes.Contains(sc)){errors.Add("Campo «"+q+"»: il sensore «"+sc+"» è scritto due volte.");continue;}
                                bool isMeter=target.Tipo=="CUMULATIVE"&&target.Unita=="kWh";
                                bool isPower=target.Tipo=="INSTANT"&&target.Unita is "kW" or "W";
                                if(!isMeter&&!isPower){errors.Add("Campo «"+q+"»: il sensore «"+sc+"» ha unità «"+target.Unita+"» e tipo «"+target.Tipo+"»: per un modello sono ammessi solo contatori cumulativi in kWh (tipo CUMULATIVE) oppure potenze in kW o W (tipo INSTANT).");continue;}
                                if(meter is null){meter=isMeter;firstName=sc;}
                                else if(meter!=isMeter){errors.Add("Campo «"+q+"»: i sensori di un modello devono essere tutti contatori in kWh oppure tutte potenze in kW o W: «"+firstName+"» è "+(meter==true?"un contatore":"una potenza")+" e «"+sc+"» è "+(isMeter?"un contatore":"una potenza")+".");continue;}
                                codes.Add(sc);
                            }
                        }
                        // the file: relative to the folder of the configuration; read now, completely, so that a wrong file stops the start with a sentence
                        bool assente=false;string full="";string format=SwissFm.Analisi.ModelloEnergyPlus.FormatoCea;string? unit=null;
                        if(fileText.Length>0)
                        {
                            full=Path.IsPathRooted(fileText)?fileText:Path.GetFullPath(Path.Combine(cartella??Directory.GetCurrentDirectory(),fileText));
                            if(!File.Exists(full)){assente=true;if(!consentiModelloAssente)errors.Add("Campo «"+p+".file»: il file «"+fileText+"» non esiste (cercato in «"+full+"»; un percorso senza cartella iniziale parte dalla cartella del file di configurazione).");}
                            else if(column.Length>0)
                            {
                                var loaded=SwissFm.Collector.Modelli.LettoreModello.CaricaConFormato(full,column,hour=="legale");
                                string? where=loaded.Dove,sentence=loaded.Frase;
                                format=loaded.Formato;unit=loaded.Unita;   // v0.4.40 (design 22.2): recognised from the file, declared in every result
                                if(sentence is not null)errors.Add("Campo «"+p+"."+(where=="colonna"?"colonna":"file")+"»: "+sentence);
                            }
                        }
                        models.Add(new Modello(code,name.Length==0?code:name,full,fileText,column,hour=="legale",codes,meter==true){Formato=assente?"ASSENTE":format,UnitaFile=unit,AssenteAllAvvio=assente});
                    }
                }
            }
            if(errors.Count>0)return (null,errors);
            return (new Configurazione(new PuntoDiRaccolta(host,port,user,password,tls,client),listening,sensors,estimates,models,allowPassword,allowListening){ConservazioneRicevuteGiorni=receiptDays},errors);
        }
    }

    /// <summary>
    /// v0.4.34 (design 15.4; minacce M4, M5) · The consents to clear text. Called at start and by --controlla (not by the report, which neither listens nor connects).
    /// An empty list means the program may start. The sentences name the field to change and never print a user, a password or a key.
    /// </summary>
    public static List<string> ControllaConsensi(Configurazione c)
    {
        var errors=new List<string>();
        if(c.Punto.PasswordInChiaro&&!c.ConsentiPasswordInChiaro)
            errors.Add("Campo «punto_di_raccolta.tls»: il punto di raccolta è un altro computer e il collegamento non è cifrato, quindi l'utente e la password viaggerebbero in chiaro sulla rete. "
                +"Scrivere \"tls\": true (se il punto di raccolta lo permette); se la rete è davvero fidata, scrivere \"consenti_password_in_chiaro\": true nel file, fuori dai blocchi. Il programma non parte senza.");
        if(!c.Ascolto.Locale&&!c.ConsentiAscoltoInChiaro)
            errors.Add("Campo «ascolto.indirizzo»: il programma ascolterebbe sulla rete, dove la chiave viaggia in chiaro (non c'è HTTPS). "
                +"Scrivere «localhost», oppure, se la rete è davvero fidata, scrivere \"consenti_ascolto_in_chiaro\": true nel file, fuori dai blocchi. Il programma non parte senza.");
        return errors;
    }

    private static bool Obj(JsonElement el,string path,string[] allowed,List<string> errors)
    {
        if(el.ValueKind!=JsonValueKind.Object){errors.Add("Campo «"+path+"»: deve essere un blocco racchiuso fra { e }.");return false;}
        foreach(var p in el.EnumerateObject())
            if(!allowed.Contains(p.Name))errors.Add("Campo «"+(path=="il file"?p.Name:path+"."+p.Name)+"»: non esiste (errore di battitura?). Campi ammessi: "+string.Join(", ",allowed)+".");
        return true;
    }
    private static string Str(JsonElement o,string name,string path,bool required,string def,int max,List<string> errors)
    {
        if(!o.TryGetProperty(name,out var v)||v.ValueKind==JsonValueKind.Null){if(required)errors.Add("Campo «"+path+"»: manca.");return def;}
        if(v.ValueKind!=JsonValueKind.String){errors.Add("Campo «"+path+"»: deve essere un testo fra virgolette.");return def;}
        string s=v.GetString()??"";
        if(!path.EndsWith("password",StringComparison.Ordinal)&&!path.EndsWith("chiave",StringComparison.Ordinal))s=s.Trim();
        if(required&&s.Length==0){errors.Add("Campo «"+path+"»: è vuoto.");return def;}
        if(s.Length>max){errors.Add("Campo «"+path+"»: troppo lungo (al massimo "+max.ToString(CultureInfo.InvariantCulture)+" caratteri).");return def;}
        return s;
    }
    /// <summary>v0.4.39 (design 21.7) · An optional number from 0 to 9'000'000'000 with at most three decimals, in thousandths; null when missing (or wrong: the sentence is added).</summary>
    private static long? Milli(JsonElement o,string name,string path,List<string> errors)
    {
        if(!o.TryGetProperty(name,out var v)||v.ValueKind==JsonValueKind.Null)return null;
        if(v.ValueKind!=JsonValueKind.Number||!v.TryGetDecimal(out decimal d)||d>9000000000m){errors.Add("Campo «"+path+"»: deve essere un numero (punto per i decimali), da 0 a 9000000000.");return null;}
        if(d<0){errors.Add("Campo «"+path+"»: non può essere negativo.");return null;}
        if(decimal.Round(d,3)!=d){errors.Add("Campo «"+path+"»: al massimo tre decimali.");return null;}
        return decimal.ToInt64(d*1000m);
    }
    private static int Int(JsonElement o,string name,string path,int def,int min,int max,List<string> errors)
    {
        if(!o.TryGetProperty(name,out var v)||v.ValueKind==JsonValueKind.Null)return def;
        if(v.ValueKind!=JsonValueKind.Number||!v.TryGetInt32(out int n)||n<min||n>max){errors.Add("Campo «"+path+"»: deve essere un numero intero da "+min.ToString(CultureInfo.InvariantCulture)+" a "+max.ToString(CultureInfo.InvariantCulture)+".");return def;}
        return n;
    }
    private static double Num(JsonElement o,string name,string path,bool required,double min,double max,List<string> errors)
    {
        if(!o.TryGetProperty(name,out var v)||v.ValueKind==JsonValueKind.Null){if(required)errors.Add("Campo «"+path+"»: manca.");return 0;}
        if(v.ValueKind!=JsonValueKind.Number||!v.TryGetDouble(out double d)||!double.IsFinite(d)||d<min||d>max){errors.Add("Campo «"+path+"»: deve essere un numero da "+min.ToString(CultureInfo.InvariantCulture)+" a "+max.ToString(CultureInfo.InvariantCulture)+" (punto per i decimali).");return 0;}
        return d;
    }
    private static bool Bool(JsonElement o,string name,string path,bool def,List<string> errors)
    {
        if(!o.TryGetProperty(name,out var v)||v.ValueKind==JsonValueKind.Null)return def;
        if(v.ValueKind is JsonValueKind.True or JsonValueKind.False)return v.GetBoolean();
        errors.Add("Campo «"+path+"»: scrivere true oppure false (senza virgolette).");return def;
    }
}
