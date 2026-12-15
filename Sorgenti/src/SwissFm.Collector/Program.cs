using Microsoft.Data.Sqlite;
using SwissFm.Collector.Acquisizione;
using SwissFm.Collector.Impostazioni;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Presentazione;
using System.Globalization;
using System.Net;
using System.Text;

namespace SwissFm.Collector;

// v0.4.31 · Raccoglitore dei sensori: receives sensor readings from an MQTT broker (client only, never a broker), keeps them in its own
// SQLite file, shows a local read-only page and offers the readings to SwissFM Geo over HTTP. It runs without SwissFM Geo.
public static class Program
{
    public const string Versione="0.4.44.24";
    private const string Aiuto="""
        Raccoglitore dei sensori, versione 0.4.44.24 (sperimentale)
        Uso:  SwissFm.Raccoglitore [opzione]
          (nessuna)           avvia il programma e apre la pagina nel browser (senza file di configurazione parte lo stesso, «da configurare»)
          --senza-browser     avvia il programma senza aprire il browser (lo stesso fa la variabile RACCOGLITORE_SENZA_BROWSER=1)
          --controlla         controlla il file di configurazione e non avvia nulla
          --esempio           scrive un file di configurazione d'esempio, se non esiste
          --esporta <cartella>  scrive un file CSV per sensore, da importare in SwissFM Geo
          --rapporto <cartella> --da <aaaa-mm-gg> --a <aaaa-mm-gg>
                              scrive copertura.csv, superamenti.csv, escluse.csv, raffronto.csv e confronto_<codice>.csv per i giorni indicati (ora svizzera, «a» compreso);
                              dalla 0.4.39 anche totali.csv, totali_esclusi.csv, totali_raffronto.csv ed eventi.csv;
                              dalla 0.4.41, se ci sono contatori con un contatore principale o potenze con il loro contatore, anche bilancio.csv, bilancio_raffronto.csv e coerenza.csv;
                              i sensori di prova (finti) non entrano mai in questo rapporto né in --esporta;
                              dalla 0.4.43 il rapporto usa UN'ISTANTANEA: un solo «adesso», le sole letture e i soli scarti registrati fino a quel punto (le letture che arrivano intanto non entrano),
                              e l'impronta della configurazione dei sensori e dei file dei modelli di quel momento; l'istantanea è scritta nella riga «# Istantanea» di ogni file e stampata alla fine.
                              dalla 0.4.43.1 il rapporto scrive anche istantanea.json (formato «istantanea v2», e una riga «# Identità dell'istantanea» in ogni file): oltre all'istante, all'archivio, all'ultima lettura inclusa,
                              alla configurazione e ai file dei modelli, porta la versione del programma e di ogni algoritmo di calcolo usato, la versione dello schema dei dati e l'impronta logica dei dati letti;
                              «--istantanea <percorso di istantanea.json>» controlla anche quelli (un'altra versione del programma o delle sue regole di calcolo, o dati diversi, e il programma lo dice ed esce con 2).
                              NON è coperto, nemmeno da istantanea.json: i dati dei fusi orari del computer (la regola dell'ora svizzera e del cambio dell'ora è quella installata sul computer che fa il rapporto)
          --prova-orologio <aaaa-mm-ggThh:mm:ssZ>  (SOLO con --rapporto, solo per le prove) fa il rapporto come se adesso fosse quell'istante (non nel futuro); scrive un avviso a schermo e in ogni file del rapporto
          --istantanea <testo>  (con --rapporto) rifà il rapporto sulla stessa istantanea di un altro rapporto (il testo della riga «# Istantanea», l'intestazione X-Istantanea della pagina, oppure il percorso del file «istantanea.json» di un rapporto):
                              se archivio, configurazione, file dei modelli e registro degli scarti sono ancora quelli di allora il contenuto è lo stesso; altrimenti (archivio ripristinato o di un altro,
                              configurazione o modello cambiati, nome o contenuto del file di un modello, scarti potati, istante nel futuro o che non va d'accordo con le letture) il programma lo dice, esce con 2 e non scrive nulla;
                              se la configurazione o un file di modello cambia MENTRE il rapporto è in corso (ripetizione o no) esce con 1 e non scrive nulla (la pagina, senza istantanea data, riprova una volta)
          --copia-sicurezza <file>  fa una copia coerente dell'archivio (anche se il programma è acceso e scrive) in un solo file, la controlla (integrità, conteggi, impronta logica)
                              e scrive accanto il file di riferimento <file>.verifica.json; rifiuta sensori.json, l'archivio e i suoi file di servizio, una cartella, un file che esiste e non è una copia
                              fatta da questo programma (nemmeno con --sovrascrivi); non copia l'archivio dei sensori finti (prova.*) né un archivio che contiene letture di sensori finti
          --verifica-copia <file>  controlla una copia: deve avere il suo file di riferimento; file e integrità intatti, è un archivio del Raccoglitore, conteggi e impronta logica uguali a quelli
                              registrati al momento della copia (uscita 0 se va bene, 1 se no). Il riferimento protegge da un guasto, non da chi cambia la copia e il riferimento insieme
          --ripristina <file>  rimette la copia al posto dell'archivio (dopo averla verificata) e gli dà una IDENTITÀ NUOVA; il programma deve essere spento (nessun altro processo deve tenere l'archivio:
                              altrimenti uscita 4 e non si tocca nulla); non sostituisce un archivio che esiste senza --sovrascrivi, e ne tiene prima una copia («…prima-del-ripristino-…»);
                              se l'archivio che c'è è guasto, vuoto o non è del Raccoglitore lo mette da parte COM'È («…guasto-…») e il ripristino va avanti; se l'archivio è un collegamento a un altro file lo rifiuta.
                              Dopo ogni ripristino dice quante copie «prima-del-ripristino» e «guasto» ci sono accanto e quanto spazio occupano: il programma non le cancella mai, si cancellano a mano.
                              Toglie da sé i file provvisori «.ripristino-…» lasciati da un ripristino interrotto (all'avvio e al ripristino successivo). Il file «<archivio>.lock» non va cancellato
          --sovrascrivi       (con --copia-sicurezza o --ripristina) consente di sostituire: con --copia-sicurezza solo una copia precedente di questo programma; con --ripristina l'archivio (copiato prima)
        Il file di configurazione è data/sensori.json (o il percorso nella variabile RACCOGLITORE_CONFIG);
        l'archivio è data/sensori.sqlite (o il percorso nella variabile RACCOGLITORE_DB).
        """;

    public static async Task<int> Main(string[] args)
    {
        try{return await Run(args,TimeProvider.System);}   // v0.4.43.1 (design 26.1): production always uses the system clock; there is no switch to change it
        catch(Exception ex)
        {
            Console.Error.WriteLine("Il Raccoglitore si ferma per un errore imprevisto: "+ex.Message.Replace('\n',' ').Replace('\r',' '));
            if(Environment.GetEnvironmentVariable("RACCOGLITORE_DIAGNOSI")=="1")Console.Error.WriteLine(ex.ToString());   // the trace of the stack only on request, never in the normal sentence
            return 1;
        }
    }

    internal static async Task<int> Run(string[] args,TimeProvider time)
    {
        Console.OutputEncoding=new UTF8Encoding(false);
        string cfgPath=Environment.GetEnvironmentVariable("RACCOGLITORE_CONFIG") is { Length: > 0 } c1?c1:Path.Combine(Directory.GetCurrentDirectory(),"data","sensori.json");
        string dbPath=Environment.GetEnvironmentVariable("RACCOGLITORE_DB") is { Length: > 0 } c2?c2:Path.Combine(Directory.GetCurrentDirectory(),"data","sensori.sqlite");
        bool check=false,example=false,overwrite=false,noBrowser=Environment.GetEnvironmentVariable("RACCOGLITORE_SENZA_BROWSER")=="1";string? export=null,report=null,from=null,to=null,snapshotText=null,backup=null,verifyCopy=null,restore=null,fakeClock=null;
        for(int i=0;i<args.Length;i++)
        {
            switch(args[i])
            {
                case "--controlla":check=true;break;
                case "--esempio":example=true;break;
                case "--senza-browser":noBrowser=true;break;
                case "--esporta":
                    if(i+1>=args.Length){Console.Error.WriteLine("Manca la cartella: scrivere --esporta <cartella>.");return 2;}
                    export=args[++i];break;
                case "--sovrascrivi":overwrite=true;break;
                case "--prova-orologio":
                    if(i+1>=args.Length){Console.Error.WriteLine("Manca l'istante dopo --prova-orologio: scrivere --prova-orologio <aaaa-mm-ggThh:mm:ssZ> (solo con --rapporto, solo per le prove).");return 2;}
                    fakeClock=args[++i];break;
                case "--istantanea" or "--copia-sicurezza" or "--verifica-copia" or "--ripristina":
                    if(i+1>=args.Length){Console.Error.WriteLine("Manca il valore dopo "+args[i]+": scrivere "+args[i]+(args[i]=="--istantanea"?" <testo>.":" <file>.")+" Con --aiuto si vede l'elenco.");return 2;}
                    if(args[i]=="--istantanea")snapshotText=args[++i];else if(args[i]=="--copia-sicurezza")backup=args[++i];else if(args[i]=="--verifica-copia")verifyCopy=args[++i];else restore=args[++i];
                    break;
                case "--rapporto" or "--da" or "--a":
                    if(i+1>=args.Length){Console.Error.WriteLine("Manca il valore dopo "+args[i]+": scrivere --rapporto <cartella> --da <aaaa-mm-gg> --a <aaaa-mm-gg>.");return 2;}
                    if(args[i]=="--rapporto")report=args[++i];else if(args[i]=="--da")from=args[++i];else to=args[++i];
                    break;
                case "--aiuto" or "--help" or "-h":Console.WriteLine(Aiuto);return 0;
                default:Console.Error.WriteLine("Opzione sconosciuta: «"+args[i]+"». Con --aiuto si vede l'elenco.");return 2;
            }
        }
        // v0.4.43.1 (design 26.1) · the clock of a TEST of the report command: only with --rapporto, never in the past-the-real-clock future, always with a warning on the screen and in every file of the report
        if(fakeClock is not null)
        {
            if(report is null){Console.Error.WriteLine("--prova-orologio si usa solo insieme a --rapporto: il programma che raccoglie le letture usa sempre l'ora vera.");return 2;}
            if(!DateTime.TryParseExact(fakeClock,Archivio.Iso,Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var fakeNow)){Console.Error.WriteLine("L'istante di --prova-orologio deve avere la forma aaaa-mm-ggThh:mm:ssZ, per esempio 2026-11-30T10:00:00Z.");return 2;}
            if(fakeNow>time.Utc()){Console.Error.WriteLine("L'istante di --prova-orologio non può essere nel futuro (dopo l'ora vera di questo computer).");return 2;}
            time=new OrologioDiProva(DateTime.SpecifyKind(fakeNow,DateTimeKind.Utc));
            Console.Error.WriteLine("ATTENZIONE: OROLOGIO DI PROVA. Questo rapporto è fatto come se adesso fossero le "+fakeClock+": serve solo per le prove, non è un rapporto di produzione. Lo dice ogni file.");
        }
        if(example)
        {
            if(File.Exists(cfgPath)){Console.WriteLine("Il file esiste già e non è stato modificato: "+cfgPath);return 0;}
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(cfgPath))??".");
            File.WriteAllText(cfgPath,LettoreConfigurazione.Esempio.Replace("\r\n","\n").Replace("\n",Environment.NewLine)+Environment.NewLine,new UTF8Encoding(false));
            Console.WriteLine("Scritto un file d'esempio: "+cfgPath);
            Console.WriteLine("Aprirlo con il Blocco note e scrivere i propri sensori, poi avviare di nuovo il programma.");
            return 0;
        }
        if(export is not null)return Esporta(dbPath,export);
        // v0.4.43 (design 25.3) · backup, verification and restore of the archive: they never read or write the configuration file in a way that changes it, never touch the invented sensors
        if(backup is not null||verifyCopy is not null||restore is not null)return Copie(cfgPath,dbPath,backup,verifyCopy,restore,overwrite,time);
        if(snapshotText is not null&&report is null){Console.Error.WriteLine("--istantanea si usa insieme a --rapporto <cartella> --da <aaaa-mm-gg> --a <aaaa-mm-gg>.");return 2;}
        if(report is not null||from is not null||to is not null)return Rapporta(cfgPath,dbPath,report,from,to,snapshotText,time);

        // v0.4.35 (design 17) · no file at all is not an error when the program is started: it starts with the empty configuration, «da configurare», and the page writes the file at the first
        // change. A file that exists but is not valid still stops the start (nothing is guessed). --controlla keeps saying that the file is missing.
        Configurazione? config;List<string> errors;
        if(!check&&!File.Exists(cfgPath)){config=Configurazione.Vuota;errors=new();}
        else (config,errors)=LettoreConfigurazione.LeggiConModelloOpzionale(cfgPath,!check&&Environment.GetEnvironmentVariable("SWISSFM_EXPERIMENTAL_MISSING_MODEL")=="1");
        if(config is null)
        {
            Console.Error.WriteLine("Il file di configurazione non è valido ("+cfgPath+"):");
            foreach(string e in errors)Console.Error.WriteLine("  - "+e);
            return 2;
        }
        // v0.4.34 (design 15.4; minacce M4, M5) · the two consents to clear text, at start and in --controlla
        var consents=LettoreConfigurazione.ControllaConsensi(config);
        if(consents.Count>0)
        {
            Console.Error.WriteLine("Il file di configurazione non è valido ("+cfgPath+"):");
            foreach(string e in consents)Console.Error.WriteLine("  - "+e);
            return 2;
        }
        if(!check&&config.ElencoModelli.Any(m=>!File.Exists(m.File)))Console.Error.WriteLine("ATTENZIONE: modello energetico assente; acquisizione in modalità degradata sperimentale. Nessuna stima da file mancante.");
        if(check)
        {
            Console.WriteLine("Configurazione valida: "+config.Sensori.Count.ToString(Inv)+(config.Sensori.Count==1?" sensore":" sensori"));
            return 0;
        }

        // v0.4.34 (design 15.5, aspnet 2) · is the port free? Asked BEFORE the archive is opened and before anything connects to the collection point: a second copy
        // must not take the connection away from the one that is already running (same client name). One sentence, exit code 4, no trace of the stack.
        if(!PortaLibera(config.Ascolto))return PortaOccupata(config.Ascolto.Porta);

        // v0.4.43 (SP-5, design 25.12) · the lock ON THE ARCHIVE: held for as long as the program runs. A restore, or a second program with another configuration or port, finds it taken.
        BloccoArchivio? lockFile;
        try{lockFile=BloccoArchivio.Prendi(dbPath);}
        catch(Exception ex){Console.Error.WriteLine("L'archivio non si può aprire ("+dbPath+"): "+ex.Message);return 3;}
        if(lockFile is null){Console.Error.WriteLine("Un altro Raccoglitore sta già usando questo archivio ("+dbPath+"): questa copia si ferma, perché due programmi sullo stesso archivio si guasterebbero a vicenda.");return 4;}
        using var lockHolder=lockFile;
        // v0.4.43 (cycle 2, N-6) · the lock file may have been deleted while another program runs (a second program would then hold a NEW file): SQLite is asked too; N-7: the leftovers of a killed restore go
        if(BloccoArchivio.ArchivioAperto(dbPath)){Console.Error.WriteLine("Un altro programma tiene aperto questo archivio ("+dbPath+"), anche se il file «.lock» non c'è più o non è il suo: questa copia si ferma, perché due programmi sullo stesso archivio si guasterebbero a vicenda.");return 4;}
        if(Copia.TogliResidui(dbPath) is > 0 and int removed)Console.WriteLine("Tolti "+removed.ToString(Inv)+(removed==1?" file provvisorio":" file provvisori")+" lasciati da un ripristino interrotto accanto all'archivio.");
        using var archive=new Archivio(dbPath,config.Sensori,Arrivo.DecidiConOra){Tempo=time};   // v0.4.33: the reason of an exclusion is decided at arrival (v0.4.34: and the uncertain time)
        archive.ConservazioneRicevuteGiorni=config.ConservazioneRicevuteGiorni;   // R0 REV11 · retention of the MQTT delivery receipts (a line of its own: a contract check reads the line above as it is)
        var status=new StatoCollegamento(time);
        try
        {
            archive.Apri();   // creates or migrates the file (v0.4.33: column «motivo», register «scarti») and prunes the register
            status.Ripristina(archive.ContaScarti());   // the counters of the discards restart from the register
        }
        catch(Exception ex){Console.Error.WriteLine("L'archivio non si può aprire ("+dbPath+"): "+ex.Message);return 3;}

        var builder=WebApplication.CreateBuilder(new WebApplicationOptions{Args=Array.Empty<string>()});
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o=>{o.SingleLine=true;o.TimestampFormat="yyyy-MM-dd HH:mm:ss ";o.UseUtcTimestamp=true;});
        builder.Logging.AddFilter("Microsoft.AspNetCore",LogLevel.Warning);
        builder.Services.Configure<HostOptions>(o=>{o.BackgroundServiceExceptionBehavior=BackgroundServiceExceptionBehavior.Ignore;o.ShutdownTimeout=TimeSpan.FromSeconds(10);});
        builder.WebHost.ConfigureKestrel(o=>
        {
            o.AddServerHeader=false;
            o.Limits.MaxRequestBodySize=1024;o.Limits.MaxRequestLineSize=4096;o.Limits.MaxRequestHeadersTotalSize=16384;
            var a=config.Ascolto;
            if(a.Locale)o.ListenLocalhost(a.Porta);
            else o.Listen(IPAddress.Parse(a.Indirizzo),a.Porta);
        });
        // v0.4.35 · the configuration in force (it can change while the program runs: from the page, or by hand in the file) and the service that watches the file every 2 seconds
        var viva=new ConfigurazioneViva(cfgPath,config,archive,null,time);
        // v0.4.40 (design 22.3) · the invented sensors: their own files next to the configuration file, never the real archive. Active at start only if their state file is there.
        using var prova=new SwissFm.Collector.Finti.SensoriDiProva(viva.Cartella,Arrivo.DecidiConOra,null);
        prova.Riprendi(time.Utc());
        builder.Services.AddSingleton(time);builder.Services.AddSingleton(prova);builder.Services.AddHostedService<SwissFm.Collector.Finti.ServizioProva>();
        builder.Services.AddSingleton(viva);builder.Services.AddSingleton(archive);builder.Services.AddSingleton(status);
        builder.Services.AddHostedService<ServizioConfigurazione>();
        builder.Services.AddHostedService<ServizioMqtt>();
        builder.Services.AddHostedService<ServizioStime>();
        builder.Services.AddHostedService<ServizioPotatura>();   // v0.4.33
        var app=builder.Build();
        var log=app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Raccoglitore");
        viva.Log=log;prova.Log=log;
        if(prova.Attivi is not null)log.LogWarning("INVENTED sensors are active: {Sentence}",SwissFm.Analisi.SensoriFinti.FraseBanner);
        // v0.4.41 (design 23.5) · an invented archive of an older method was rebuilt at start: said here, in the log of the program
        if(prova.RifacimentoFallito is string failed)log.LogError("The INVENTED sensors on the disk were made by an older method and their archive could NOT be rebuilt: {Why}. The real archive is not touched",failed);
        if(prova.RifattoDa is string older)log.LogWarning("The INVENTED sensors on the disk were made by an older method ({Old}): their archive was rebuilt with {New} (only the files of the invented sensors); the real archive is not touched",older,SwissFm.Analisi.SensoriFinti.Metodo);
        Web.Configure(app,viva,archive,status,log,prova,time);
        if(!config.Punto.Impostato)log.LogInformation("No collection point is set: the program starts «da configurare» and makes no connection attempt");
        // v0.4.35 (design 17) · the browser is opened on the page only when the program really has the port (this runs after the server started) and never when it is switched off
        string pageUrl="http://localhost:"+config.Ascolto.Porta.ToString(Inv)+"/";
        Console.WriteLine("Pagina del Raccoglitore: "+pageUrl);
        if(ApriBrowserAmmesso(noBrowser,Environment.GetEnvironmentVariable("RACCOGLITORE_SENZA_BROWSER"),OperatingSystem.IsWindows(),OperatingSystem.IsMacOS(),
            Environment.GetEnvironmentVariable("DISPLAY"),Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
            app.Lifetime.ApplicationStarted.Register(()=>ApriBrowser(pageUrl,log));
        log.LogInformation("Raccoglitore {Version}: {Count} sensor(s), page on http://{Host}:{Port}/{Key}, database {Db}",Versione,config.Sensori.Count,
            config.Ascolto.Locale?"localhost":config.Ascolto.Indirizzo,config.Ascolto.Porta,config.Ascolto.Chiave.Length>0?" (key required for /api)":"",Path.GetFullPath(dbPath));
        try{await app.RunAsync();}
        catch(Exception ex) when(IndirizzoOccupato(ex)){return PortaOccupata(config.Ascolto.Porta);}   // the port was taken between the check and the start
        return 0;
    }

    /// <summary>
    /// v0.4.35 (design 17) · Whether the browser may be opened: never with --senza-browser or RACCOGLITORE_SENZA_BROWSER=1 (tests, services), never on Linux without a screen (no DISPLAY and no
    /// WAYLAND_DISPLAY). Pure: everything it needs is passed in.
    /// </summary>
    internal static bool ApriBrowserAmmesso(bool senzaBrowser,string? variabile,bool windows,bool mac,string? display,string? wayland)
    {
        if(senzaBrowser||variabile=="1")return false;
        if(windows||mac)return true;
        return !string.IsNullOrEmpty(display)||!string.IsNullOrEmpty(wayland);
    }
    private static void ApriBrowser(string url,ILogger log)
    {
        try
        {
            var info=OperatingSystem.IsWindows()?new System.Diagnostics.ProcessStartInfo("cmd.exe"):new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsMacOS()?"open":"xdg-open");
            if(OperatingSystem.IsWindows()){info.ArgumentList.Add("/c");info.ArgumentList.Add("start");info.ArgumentList.Add("");info.ArgumentList.Add(url);info.CreateNoWindow=true;}
            else info.ArgumentList.Add(url);
            info.UseShellExecute=false;
            using var p=System.Diagnostics.Process.Start(info);
            log.LogInformation("Opening the page in the browser: {Url}",url);
        }
        catch(Exception ex){log.LogWarning("The browser could not be opened ({Reason}): open {Url} by hand",ex.Message,url);}   // never fatal
    }

    private static int PortaOccupata(int port)
    {
        Console.Error.WriteLine("Non riesco ad ascoltare sulla porta "+port.ToString(Inv)+": la porta è già in uso. Forse il Raccoglitore è già avviato, o un altro programma usa quella porta. "
            +"Questa copia si ferma senza collegarsi al punto di raccolta, così la copia già avviata resta collegata.");
        return 4;
    }
    /// <summary>The error of Kestrel for a port in use: an IOException whose inner exception is «AddressInUse» (the type is not public in every version, so the name is read).</summary>
    private static bool IndirizzoOccupato(Exception? ex)
    {
        for(var e=ex;e is not null;e=e.InnerException)
            if(e.GetType().Name=="AddressInUseException"||e is System.Net.Sockets.SocketException{SocketErrorCode:System.Net.Sockets.SocketError.AddressAlreadyInUse})return true;
        return false;
    }
    /// <summary>v0.4.34 · Tries to take the listening address for a moment (every loopback address for «localhost», as Kestrel does) and gives it back. False only if it is in use.</summary>
    internal static bool PortaLibera(Ascolto a)
    {
        var addresses=new List<IPAddress>();
        if(a.Locale){addresses.Add(IPAddress.Loopback);if(System.Net.Sockets.Socket.OSSupportsIPv6)addresses.Add(IPAddress.IPv6Loopback);}
        else addresses.Add(IPAddress.Parse(a.Indirizzo));
        foreach(var ip in addresses)
        {
            try
            {
                var l=new System.Net.Sockets.TcpListener(ip,a.Porta);
                l.Start();l.Stop();
            }
            catch(System.Net.Sockets.SocketException ex) when(ex.SocketErrorCode==System.Net.Sockets.SocketError.AddressAlreadyInUse)
            {
                return false;
            }
            catch(System.Net.Sockets.SocketException){/* the address is not available on this computer (for example no IPv6): not our business, Kestrel decides */}
        }
        return true;
    }
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

    /// <summary>
    /// v0.4.43 (design 25.3, 25.12, G00-C08) · --copia-sicurezza, --verifica-copia, --ripristina. Exit code 0: done; 1: refused or failed (the sentence says why); 4: another process holds the archive
    /// (a restore needs it free: the lock on the archive, not the port of the page, tells that). The configuration file is never read here and never written; its path is only used to refuse it as a copy.
    /// </summary>
    private static int Copie(string cfgPath,string dbPath,string? backup,string? verifyCopy,string? restore,bool overwrite,TimeProvider time)
    {
        if((backup is null?0:1)+(verifyCopy is null?0:1)+(restore is null?0:1)>1){Console.Error.WriteLine("Una sola operazione alla volta: --copia-sicurezza, --verifica-copia oppure --ripristina.");return 2;}
        EsitoCopia result;
        if(backup is not null)result=Copia.CopiaDiSicurezza(dbPath,backup,overwrite,Versione,time.Utc(),null,cfgPath,SwissFm.Analisi.SensoriFinti.Riservato);
        else if(verifyCopy is not null)result=Copia.Verifica(verifyCopy,cfgPath,dbPath,SwissFm.Analisi.SensoriFinti.Riservato);
        else result=Copia.Ripristina(restore!,dbPath,overwrite,Versione,SwissFm.Analisi.SensoriFinti.Riservato,cfgPath,time.Utc());
        foreach(string line in result.Righe)(result.Riuscito?Console.Out:Console.Error).WriteLine(line);
        return result.Codice;
    }

    /// <summary>v0.4.32 · --rapporto: CSV reports for whole Swiss days, without starting the service.</summary>
    private static int Rapporta(string cfgPath,string dbPath,string? folder,string? from,string? to,string? snapshotText,TimeProvider time)
    {
        if(folder is null||from is null||to is null){Console.Error.WriteLine("Per il rapporto servono tutte e tre le indicazioni: --rapporto <cartella> --da <aaaa-mm-gg> --a <aaaa-mm-gg>.");return 2;}
        if(!DateTime.TryParseExact(from,"yyyy-MM-dd",Inv,DateTimeStyles.None,out var first)){Console.Error.WriteLine("Il valore di --da deve essere una data nella forma aaaa-mm-gg, per esempio 2026-11-01.");return 2;}
        if(!DateTime.TryParseExact(to,"yyyy-MM-dd",Inv,DateTimeStyles.None,out var last)){Console.Error.WriteLine("Il valore di --a deve essere una data nella forma aaaa-mm-gg, per esempio 2026-11-30.");return 2;}
        if(last<first){Console.Error.WriteLine("La data di --a non può venire prima di quella di --da.");return 2;}
        if((last-first).TotalDays+1>ServizioAnalisi.MaxGiorni){Console.Error.WriteLine("Il periodo non può essere più lungo di "+ServizioAnalisi.MaxGiorni.ToString(Inv)+" giorni.");return 2;}
        var tz=Rapporto.FusoSvizzero();
        if(tz is null){Console.Error.WriteLine("Su questo computer non c'è il fuso orario svizzero (Europe/Zurich): il rapporto non si può fare.");return 2;}
        var (config,errors)=LettoreConfigurazione.Leggi(cfgPath);
        if(config is null)
        {
            Console.Error.WriteLine("Il file di configurazione non è valido ("+cfgPath+"):");
            foreach(string e in errors)Console.Error.WriteLine("  - "+e);
            return 2;
        }
        if(!File.Exists(dbPath)){Console.Error.WriteLine("L'archivio non esiste: "+dbPath);return 1;}
        try
        {
            using var archive=new Archivio(dbPath,config.Sensori){Tempo=time};
            // v0.4.43 (design 25.2) · ONE snapshot for the whole report: new (one «adesso», one cut of the archive) or the one given; a text that is not one, or one of another archive, stops here.
            // v0.4.43.1 (design 26.2) · «--istantanea» also takes the path of the «istantanea.json» of an earlier report: then the data, the algorithms and the period must be the same too.
            var registry=new SwissFm.Collector.Modelli.RegistroModelli(config.ElencoModelli,null);   // v0.4.43 cycle 2 (N-5): the same registry for the snapshot and for the report: what is hashed is what is used
            Istantanea? given=null;IdentitaIstantanea? expected=null;
            if(snapshotText is not null)
            {
                if(snapshotText.EndsWith(".json",StringComparison.OrdinalIgnoreCase)&&File.Exists(snapshotText))
                {
                    if(new FileInfo(snapshotText).Length>IdentitaIstantanea.MaxByte){Console.Error.WriteLine("Il file dell'identità dell'istantanea è troppo grande (al più "+IdentitaIstantanea.MaxByte.ToString(Inv)+" byte).");return 2;}
                    expected=IdentitaIstantanea.Analizza(File.ReadAllText(snapshotText),out var whyJson);
                    if(expected is null){Console.Error.WriteLine(whyJson);return 2;}
                }
                else
                {
                    given=Istantanea.Analizza(snapshotText,out var why);
                    if(given is null){Console.Error.WriteLine(why);return 2;}
                }
            }
            RapportoProdotto prod;
            try{prod=ProduzioneRapporto.Produci(config,archive,folder,first,last,tz,time,given,expected,registry,1);}
            catch(RifiutoRapportoException refusal){Console.Error.WriteLine(refusal.Message+" Il rapporto non è stato scritto.");return 2;}
            Console.WriteLine(ProduzioneRapporto.Scrivi(prod,folder));
            Console.WriteLine("Istantanea: "+prod.Istantanea.Testo);
            Console.WriteLine("Identità dell'istantanea (formato "+IdentitaIstantanea.FormatoCorrente+"): "+Path.Combine(folder,"istantanea.json"));
            return 0;
        }
        catch(IstantaneaCambiataException ex){Console.Error.WriteLine(ex.Message);return 1;}
        catch(Exception ex){Console.Error.WriteLine("Il rapporto non è riuscito: "+ex.Message);return 1;}
    }

    /// <summary>One CSV per sensor in the import format of SwissFM Geo, at most 500 rows per file.</summary>
    private static int Esporta(string dbPath,string folder)
    {
        if(!File.Exists(dbPath)){Console.Error.WriteLine("L'archivio non esiste: "+dbPath);return 1;}
        try
        {
            Directory.CreateDirectory(folder);
            using var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath,Mode=SqliteOpenMode.ReadWrite,Pooling=false}.ToString());
            c.Open();
            using var tx=c.BeginTransaction();   // one snapshot: concurrent arrivals cannot invalidate the COUNT used for the file names
            var codes=new List<string>();
            using(var k=Archivio.Cmd(c,tx,"SELECT DISTINCT codice FROM letture ORDER BY codice"))using(var r=k.ExecuteReader())while(r.Read())codes.Add(r.GetString(0));
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int files=0;long rows=0;
            foreach(string code in codes)
            {
                string stem=NomiFile.Univoco(code,used);   // v0.4.34 (minacce B6): safe characters, no reserved Windows names
                long total;
                using(var k=Archivio.Cmd(c,tx,"SELECT COUNT(*) FROM letture WHERE codice=@p0",code))total=(long)(k.ExecuteScalar()??0L);
                long parts=Math.Max(1L,(total+499)/500);
                using(var k=Archivio.Cmd(c,tx,"SELECT id,osservata_utc,valore_milli,qualita FROM letture WHERE codice=@p0 ORDER BY osservata_utc ASC,id ASC",code))
                using(var r=k.ExecuteReader())
                    for(long part=0;part<parts;part++)
                    {
                        string name=parts==1?stem+".csv":stem+"_"+(part+1).ToString("000",Inv)+".csv";
                        using var output=new StreamWriter(Path.Combine(folder,name),false,new UTF8Encoding(false)){NewLine="\n"};
                        output.Write("observed_at_utc;value;quality;source_event_id;evidence_ref\n");
                        for(int i=0;i<500&&r.Read();i++)
                        {
                            output.Write(r.GetString(1)+";"+Archivio.Decimale(r.GetInt64(2))+";"+r.GetString(3)+";raccoglitore-"+r.GetInt64(0).ToString(Inv)+";Raccoglitore dei sensori\n");
                            rows++;
                        }
                        files++;
                    }
            }
            Console.WriteLine("Scritti "+files.ToString(Inv)+" file ("+rows.ToString(Inv)+" letture) nella cartella "+folder);
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine("L'esportazione non è riuscita: "+ex.Message);return 1;}
    }
}
