using Microsoft.Data.Sqlite;
using SwissFm.Application;
using SwissFm.Collector.Acquisizione;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Impostazioni;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SwissFm.Collector.Presentazione;

// v0.4.31 · The local page and the read-only HTTP interface (GET only). /api/* is the contract with SwissFM Geo; the page uses its own
// /pagina/* twins so that the key never has to be written inside the page.
public static class Web
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static readonly JsonSerializerOptions Json=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,PropertyNamingPolicy=null,WriteIndented=false};
    private const string Csp="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'";

    private static byte[] Resource(string name)
    {
        using var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Pagina/"+name)??throw new InvalidOperationException("Missing embedded page file "+name);
        using var m=new MemoryStream();s.CopyTo(m);return m.ToArray();
    }
    internal static async Task Write(HttpContext ctx,int status,object body)
    {
        ctx.Response.StatusCode=status;ctx.Response.ContentType="application/json; charset=utf-8";
        await ctx.Response.Body.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(body,Json));
    }
    internal static Task Error(HttpContext ctx,int status,string sentence)=>Write(ctx,status,new{errore=sentence});
    private static bool KeyOk(string expected,string? given)
    {
        // Constant time whatever the length: both sides are hashed first.
        var a=SHA256.HashData(Encoding.UTF8.GetBytes(expected));var b=SHA256.HashData(Encoding.UTF8.GetBytes(given??""));
        return CryptographicOperations.FixedTimeEquals(a,b);
    }

    /// <summary>v0.4.34 · The paths that are only for the browser of this computer: the page, its files and its twins of the interface.</summary>
    internal static bool ForThisComputer(PathString path)=>path==new PathString("/")||path.StartsWithSegments("/pagina")||path.StartsWithSegments("/assets");

    /// <summary>v0.4.34 · Only a name of the loopback («localhost», 127.0.0.1, [::1], any capitals) with the right port.</summary>
    internal static bool HostAllowed(HostString host,int port)
        =>host.HasValue&&(host.Port??80)==port&&host.Host.ToLowerInvariant() is "localhost" or "127.0.0.1" or "[::1]";

    /// <summary>
    /// v0.4.40 (design 22.3, rule 5) · Whether a request may see the invented sensors: always for the twins of the page (/pagina/*: this computer only), and under /api/* only when
    /// the caller asks for them on purpose with «finti=si». GET /api/letture never looks at this: it reads the real archive only.
    /// </summary>
    internal static bool ConFinti(HttpContext ctx)=>ctx.Request.Path.StartsWithSegments("/pagina")||ctx.Request.Query["finti"].ToString()=="si";
    /// <summary>v0.4.40 (design 22.3, rule 4) · The same answer with the field that says it holds invented data (a field added, none removed).</summary>
    internal static object ConAvvisoFinti(object body)
    {
        var node=JsonSerializer.SerializeToNode(body,Json);
        if(node is System.Text.Json.Nodes.JsonObject o)o["dati_inventati"]=SwissFm.Analisi.SensoriFinti.FraseBanner;
        return node!;
    }
    /// <summary>v0.4.40 (design 22.3, rule 4) · What every state answer says about the invented sensors: whether they are active, how many, the sentence of the banner. Never a reading.</summary>
    internal static object StatoProva(SwissFm.Collector.Finti.SensoriDiProva prova)
    {
        var f=prova.Attivi;
        return new{attivi=f is not null,sensori=f?.Config.Sensori.Count??0,frase=f is null?null:SwissFm.Analisi.SensoriFinti.FraseBanner,avviso=prova.Avviso};
    }

    /// <summary>v0.4.39 (design 21.6) · The most points a reduced series may be asked for, and the most readings read for it (the newest; said in the answer when it happens).</summary>
    public const int MaxPuntiSerie=5000,MaxLettureSerie=200000;
    private static string Svizzero(long n)=>n.ToString("#,0",Inv).Replace(",","’");

    /// <summary>
    /// v0.4.39 (design 21.6) · The series of a sensor for the chart, reduced to at most «max» points by «riduzione v1» (the rule is in the library). The readings that are not rejected
    /// (valid and to verify) are cut in stretches where two of them are more than 2·T apart, and each stretch is reduced alone: «inizio_tratto» marks the first point of a stretch
    /// (the line is not drawn across the hole). The sentence «Grafico ridotto a N punti su M» is decided here, once. Nothing is written; the readings in the archive are never reduced.
    /// </summary>
    internal static object SerieRidotta(Archivio archive,Sensore sensor,int hours,int max,DateTime nowUtc)
    {
        var rows=new List<(string At,long Milli,string Quality)>();
        long rejected=0;bool truncated=false;
        using(var c=archive.Lettura())
        using(var k=Archivio.Cmd(c,null,"SELECT osservata_utc,valore_milli,qualita FROM letture WHERE codice=@p0 AND osservata_utc>=@p1 ORDER BY osservata_utc DESC LIMIT @p2",
            sensor.Codice,nowUtc.AddHours(-hours).ToString(Archivio.Iso,Inv),MaxLettureSerie+1))
        using(var r=k.ExecuteReader())
            while(r.Read())
            {
                if(rows.Count+rejected>=MaxLettureSerie){truncated=true;break;}
                string q=r.GetString(2);
                if(q=="REJECTED")rejected++;else rows.Add((r.GetString(0),r.GetInt64(1),q));
            }
        rows.Reverse();
        var series=rows.Select(x=>(RotteAnalisi.Istante(x.At)!.Value.Ticks,x.Milli)).ToList();
        var reduced=SwissFm.Analisi.Riduzione.PerTratti(series,max,(long)sensor.IntervalloAttesoSecondi*SwissFm.Analisi.Regole.FattoreTolleranza*TimeSpan.TicksPerSecond);
        var starts=new HashSet<int>(reduced.InizioTratto);
        var points=reduced.Indici.Select(i=>new{osservata_utc=rows[i].At,valore=Archivio.Decimale(rows[i].Milli),qualita=rows[i].Quality,inizio_tratto=starts.Contains(i)}).ToList();
        string? sentence=reduced.Ridotto?"Grafico ridotto a "+Svizzero(points.Count)+" punti su "+Svizzero(reduced.PuntiTotali)+": restano il primo, l'ultimo e i picchi; tutte le letture sono nell'archivio."
            +(truncated?" Sono state lette solo le "+Svizzero(MaxLettureSerie)+" letture più recenti.":""):truncated?"Sono state lette solo le "+Svizzero(MaxLettureSerie)+" letture più recenti.":null;
        return new{codice=sensor.Codice,unita=sensor.Unita,punti=points,
            riduzione=new{metodo=reduced.Metodo,ridotto=reduced.Ridotto,punti_mostrati=points.Count,punti_totali=reduced.PuntiTotali,massimo=max,tratti=reduced.Tratti,
                rifiutate=rejected,troncato=truncated,frase=sentence}};
    }

    public static void Configure(WebApplication app,ConfigurazioneViva viva,Archivio archive,StatoCollegamento status,ILogger log,SwissFm.Collector.Finti.SensoriDiProva? prova=null,TimeProvider? time=null)
    {
        time??=TimeProvider.System;   // v0.4.43.1 (design 26.1): the one clock of the page
        // v0.4.35 · listening address, port and key are those the program STARTED with (Kestrel keeps them); everything else is read from the configuration in force at each request
        var started=viva.AscoltoAvviato;
        prova??=new SwissFm.Collector.Finti.SensoriDiProva(viva.Cartella,SwissFm.Collector.Acquisizione.Arrivo.DecidiConOra,log);   // v0.4.40: never active unless the page starts them
        string key=started.Chiave;
        bool local=started.Locale;
        int port=started.Porta;
        byte[] html=Resource("index.html"),js=Resource("pagina.js"),css=Resource("pagina.css"),ajs=Resource("analisi.js"),acss=Resource("analisi.css"),ijs=Resource("impostazioni.js"),icss=Resource("impostazioni.css"),gjs=Resource("grafici.js"),zjs=Resource("zone.js"),cjs=Resource("collegare.js"),ccss=Resource("collegare.css"),gcss=Resource("grafici.css"),fjs=Resource("finti.js"),vjs=Resource("verdetto.js"),vcss=Resource("verdetto.css");
        var token=new Gettone();   // v0.4.35 (design 16.1): random for each start, given only to the page of this computer

        // Last resort: an exception in a page never reaches the process.
        app.Use(async(ctx,next)=>
        {
            try{await next();}
            catch(OperationCanceledException) when(ctx.RequestAborted.IsCancellationRequested){/* v0.4.34 · the page was closed while the program was working: not an error */}
            catch(Exception ex)
            {
                log.LogError(ex,"A request failed: {Path}",ctx.Request.Path.Value);
                if(!ctx.Response.HasStarted)await Error(ctx,500,"Il programma non è riuscito a rispondere. Riprovare fra poco.");
            }
        });
        app.Use(async(ctx,next)=>
        {
            var h=ctx.Response.Headers;
            h["Content-Security-Policy"]=Csp;h["X-Content-Type-Options"]="nosniff";h["X-Frame-Options"]="DENY";
            h["Referrer-Policy"]="no-referrer";h["Cache-Control"]="no-store";
            // Listening on localhost: only a Host of this computer, with the right port, is answered (protects from DNS rebinding).
            // v0.4.34 (minacce B1) · Listening on the network the same rule holds for the page itself («/», «/assets/*», «/pagina/*»): they are only for this computer, and a site
            // that makes its name point to 127.0.0.1 must not read them. The interface under /api keeps any Host (it is reached by address, with the key).
            // v0.4.35 · the family /pagina/configurazione/* answers the Host itself (403 with a sentence, in every case): see RotteConfigurazione.Rifiuta
            if((local||ForThisComputer(ctx.Request.Path))&&!RotteConfigurazione.DellaFamiglia(ctx.Request.Path))
            {
                if(!HostAllowed(ctx.Request.Host,port)){ctx.Response.StatusCode=400;ctx.Response.ContentType="text/plain; charset=utf-8";await ctx.Response.WriteAsync("Indirizzo non ammesso: usare http://localhost:"+port.ToString(Inv)+"/");return;}
            }
            // v0.4.35 (design 16.1) · the only writes are the POSTs of the page under /pagina/configurazione/ (each one checks everything itself); nothing else accepts anything but GET,
            // and a GET never reaches a write route.
            bool write=RotteConfigurazione.EScrittura(ctx.Request.Path);
            if(!HttpMethods.IsGet(ctx.Request.Method)&&!(write&&HttpMethods.IsPost(ctx.Request.Method)))
            {
                ctx.Response.Headers.Allow=write?"POST":"GET";
                await Error(ctx,405,write?"Questa operazione si fa solo con una richiesta di scrittura (POST) dalla pagina.":"Questo programma risponde solo alle richieste di lettura (GET).");return;
            }
            if(write&&HttpMethods.IsGet(ctx.Request.Method)){ctx.Response.Headers.Allow="POST";await Error(ctx,405,"Questa operazione si fa solo con una richiesta di scrittura (POST) dalla pagina.");return;}
            if(ctx.Request.Path.StartsWithSegments("/api")&&key.Length>0&&!KeyOk(key,ctx.Request.Headers["X-Chiave"].ToString()))
            {
                await Error(ctx,401,"Chiave mancante o errata.");return;
            }
            // The page and its twins are only for this computer when a key is set (they are open to whoever can reach them otherwise).
            if(ForThisComputer(ctx.Request.Path)
               &&key.Length>0&&!(ctx.Connection.RemoteIpAddress is { } ip&&System.Net.IPAddress.IsLoopback(ip)))
            {
                await Error(ctx,403,"Questa pagina si vede solo da questo computer.");return;
            }
            await next();
        });

        app.MapGet("/",async ctx=>{ctx.Response.ContentType="text/html; charset=utf-8";await ctx.Response.Body.WriteAsync(html);});
        app.MapGet("/assets/pagina.js",async ctx=>{ctx.Response.ContentType="text/javascript; charset=utf-8";await ctx.Response.Body.WriteAsync(js);});
        app.MapGet("/assets/pagina.css",async ctx=>{ctx.Response.ContentType="text/css; charset=utf-8";await ctx.Response.Body.WriteAsync(css);});
        // v0.4.32 · the «Analisi» view of the page: its own script and style, same rules (no external file, no inline code)
        app.MapGet("/assets/analisi.js",async ctx=>{ctx.Response.ContentType="text/javascript; charset=utf-8";await ctx.Response.Body.WriteAsync(ajs);});
        app.MapGet("/assets/analisi.css",async ctx=>{ctx.Response.ContentType="text/css; charset=utf-8";await ctx.Response.Body.WriteAsync(acss);});
        // v0.4.35 · the view «Impostazioni» / «Primi passi»: its own script and style, same rules
        app.MapGet("/assets/impostazioni.js",async ctx=>{ctx.Response.ContentType="text/javascript; charset=utf-8";await ctx.Response.Body.WriteAsync(ijs);});
        app.MapGet("/assets/impostazioni.css",async ctx=>{ctx.Response.ContentType="text/css; charset=utf-8";await ctx.Response.Body.WriteAsync(icss);});

        // v0.4.40 (design 22.1) · the view «Grafici»: its own script and style, same rules
        app.MapGet("/assets/grafici.js",async ctx=>{ctx.Response.ContentType="text/javascript; charset=utf-8";await ctx.Response.Body.WriteAsync(gjs);});
        app.MapGet("/assets/finti.js",async ctx=>{ctx.Response.ContentType="text/javascript; charset=utf-8";await ctx.Response.Body.WriteAsync(fjs);});   // v0.4.40 (design 22.3)
        app.MapGet("/assets/grafici.css",async ctx=>{ctx.Response.ContentType="text/css; charset=utf-8";await ctx.Response.Body.WriteAsync(gcss);});
        // v0.4.41 (design 23.4, 23.6) · the grouping by zone and the sections of the links between sensors: their own scripts and style, same rules
        app.MapGet("/assets/zone.js",async ctx=>{ctx.Response.ContentType="text/javascript; charset=utf-8";await ctx.Response.Body.WriteAsync(zjs);});
        app.MapGet("/assets/collegare.js",async ctx=>{ctx.Response.ContentType="text/javascript; charset=utf-8";await ctx.Response.Body.WriteAsync(cjs);});
        app.MapGet("/assets/collegare.css",async ctx=>{ctx.Response.ContentType="text/css; charset=utf-8";await ctx.Response.Body.WriteAsync(ccss);});
        // v0.4.42 (design 24.6) · the view «Misure contro modello»: its own script and style, same rules
        app.MapGet("/assets/verdetto.js",async ctx=>{ctx.Response.ContentType="text/javascript; charset=utf-8";await ctx.Response.Body.WriteAsync(vjs);});
        app.MapGet("/assets/verdetto.css",async ctx=>{ctx.Response.ContentType="text/css; charset=utf-8";await ctx.Response.Body.WriteAsync(vcss);});

        async Task Stato(HttpContext ctx)
        {
            var config=viva.Corrente;
            var snap=(dynamic)status.Istantanea();
            var sensors=new List<object>();
            var now=RotteAnalisi.Adesso(time);
            int sending=0,mute=0,never=0;
            // v0.4.40 (design 22.3, rules 4, 5, 8) · the invented sensors come after the real ones, marked «finto», from THEIR archive, only for the page or when asked on purpose;
            // the counts of the line at the top («N sensori trasmettono») are of the real sensors only.
            var finti=ConFinti(ctx)?prova.Attivi:null;
            var sources=config.Sensori.Select(x=>(Sensore:x,Archivio:archive)).ToList();
            if(finti is not null)sources.AddRange(finti.Config.Sensori.Select(x=>(Sensore:x,Archivio:finti.Archivio)));
            using var cReal=archive.Lettura();
            using var cInvented=finti?.Archivio.Lettura();
            foreach(var (s,arch) in sources)
            {
                var c=s.Finto?cInvented!:cReal;
                object? last=null,estimate=null;
                bool hasEstimate=config.Stime.Any(e=>e.CodiceCo2==s.Codice);   // v0.4.38 (design 20.I): «Persone presenti» is shown only for a sensor that has an estimate configured
                DateTime? lastAny=null;
                using(var k=Archivio.Cmd(c,null,"SELECT osservata_utc,valore_milli,qualita,motivo FROM letture WHERE codice=@p0 ORDER BY osservata_utc DESC LIMIT 1",s.Codice))
                using(var r=k.ExecuteReader())if(r.Read()){last=new{osservata_utc=r.GetString(0),valore=Archivio.Decimale(r.GetInt64(1)),qualita=r.GetString(2),motivo=r.IsDBNull(3)?"":r.GetString(3)/* v0.4.36 (design 18.3): why a reading is «da verificare» */};lastAny=RotteAnalisi.Istante(r.GetString(0));}
                if(hasEstimate)
                    using(var k=Archivio.Cmd(c,null,"SELECT osservata_utc,persone FROM stime WHERE codice_co2=@p0 ORDER BY osservata_utc DESC LIMIT 1",s.Codice))
                    using(var r=k.ExecuteReader())if(r.Read())estimate=new{osservata_utc=r.GetString(0),persone=r.GetInt64(1)};
                // v0.4.35 (design 17) · transmitting / mute / never transmitted: the rule is RiepilogoSensori (the tolerance of copertura v1)
                DateTime? lastUsable=lastAny is null?null:arch.UltimaUtilizzabile(c,s.Codice);
                var (state,muteSince)=RiepilogoSensori.Classifica(lastAny,lastUsable,s.IntervalloAttesoSecondi,now);
                var fresh=RiepilogoSensori.Fresco(lastAny,lastUsable,s.IntervalloAttesoSecondi,now);   // v0.4.39 (design 21.4): the same rule, with its word and its sentence
                if(!s.Finto){if(state==RiepilogoSensori.Trasmette)sending++;else if(state==RiepilogoSensori.Muto)mute++;else never++;}
                sensors.Add(new{finto=s.Finto,codice=s.Codice,nome=s.Nome,zona=s.Zona/* v0.4.41 (design 23.4) */,indirizzo=s.Indirizzo,valore=s.Valore,unita=s.Unita,tipo=s.Tipo,ultima=last,stima_occupanti=estimate,stima_configurata=hasEstimate,
                    stato=state,muto_da_utc=muteSince is null?null:RiepilogoSensori.Istante(muteSince.Value),frase=state==RiepilogoSensori.Mai?RiepilogoSensori.FraseMai:null,
                    freschezza=new{stato=fresh.Codice,parola=fresh.Parola,ritardo_secondi=fresh.RitardoSecondi,frase=fresh.Frase,metodo=SwissFm.Analisi.Regole.MetodoFreschezza,gruppo=SwissFm.Analisi.Freschezza.Gruppo(fresh.Stato)/* v0.4.41 (design 23.4) */}});
            }
            var steps=RiepilogoSensori.PrimiPassi(config.Punto.Impostato,config.Sensori.Count,never);   // v0.4.36 (design 18.10)
            int inventedCount=prova.Attivi?.Config.Sensori.Count??0;
            var top=RiepilogoSensori.InAlto(config.Sensori.Count+inventedCount,config.Punto.Impostato,(string)snap.state);   // v0.4.38 (design 20.2)
            // R0 REV11 · the MQTT delivery ledger: receipts kept, their retention, and the messages without identity and without time. From memory (the receiving
            // service reads it every few seconds): this answer never waits for an archive that is busy or cannot be written. The retention is the one in force now.
            var ledger=(status.UltimoRegistroConsegne??new Archivio.StatoRicevute(0,Archivio.LimiteRicevuteOrdinarie,false)) with{ConservazioneGiorni=archive.ConservazioneRicevuteGiorni};
            await Write(ctx,200,new{versione=Program.Versione,collegamento=new{stato=(string)snap.state,frase=(string)snap.sentence,da_configurare=(bool)snap.da_configurare},sensori=sensors,contatori=snap.counters,
                riepilogo=new{sensori=config.Sensori.Count,trasmettono=sending,muti=mute,mai_trasmesso=never},
                punto_impostato=config.Punto.Impostato,avviso_file=viva.AvvisoFile,avviso_riavvio=viva.AvvisoRiavvio,
                primi_passi=new{punto=steps.Punto,sensore=steps.Sensore,lettura=steps.Lettura,in_corso=steps.InCorso},
                in_alto=new{riepilogo=top.Riepilogo,collegamento=top.Collegamento,viste=top.Viste},
                sensori_di_prova=StatoProva(prova),
                consegne_mqtt=new{ricevute=ledger.Usate,limite=ledger.Limite,conservazione_giorni=ledger.ConservazioneGiorni,frase=ledger.Usate>0?ServizioMqtt.FraseRicevute(ledger.Usate,ledger.Limite,ledger.ConservazioneGiorni):null,
                    senza_identita_ne_ora=ledger.SenzaIdentitaNeOra,avviso_senza_identita=ledger.SenzaIdentitaNeOra>0?ServizioMqtt.FraseSenzaIdentitaNeOra(ledger.SenzaIdentitaNeOra):null}});
        }
        async Task Serie(HttpContext ctx)
        {
            string code=ctx.Request.Query["codice"].ToString();
            var sensor=viva.Corrente.Sensori.FirstOrDefault(s=>s.Codice==code);
            var from=archive;
            if(SwissFm.Analisi.SensoriFinti.Riservato(code))   // v0.4.40 (design 22.3, rule 5): an invented sensor, from its own archive, only for the page or when asked on purpose
            {
                var f=ConFinti(ctx)?prova.Attivi:null;
                sensor=f?.Config.Sensori.FirstOrDefault(s=>s.Codice==code);
                if(f is not null)from=f.Archivio;
            }
            if(sensor is null){await Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            int hours=24;
            if(ctx.Request.Query.ContainsKey("ore")&&(!int.TryParse(ctx.Request.Query["ore"],NumberStyles.None,Inv,out hours)||hours is < 1 or > 168)){await Error(ctx,400,"Il numero di ore deve essere un intero da 1 a 168.");return;}
            // v0.4.39 (design 21.6) · «punti»: the chart asks for at most this many points. Without the parameter the answer is the one of before (the newest 2'000 readings, as they are).
            if(ctx.Request.Query.ContainsKey("punti"))
            {
                if(!int.TryParse(ctx.Request.Query["punti"],NumberStyles.None,Inv,out int max)||max is < 2 or > MaxPuntiSerie){await Error(ctx,400,"Il numero di punti deve essere un intero da 2 a "+MaxPuntiSerie.ToString(Inv)+".");return;}
                await Write(ctx,200,SerieRidotta(from,sensor,hours,max,time.Utc()));
                return;
            }
            var points=new List<object>();
            using var c=from.Lettura();
            using(var k=Archivio.Cmd(c,null,"SELECT osservata_utc,valore_milli,qualita FROM letture WHERE codice=@p0 AND osservata_utc>=@p1 ORDER BY osservata_utc DESC LIMIT 2000",
                code,time.Utc().AddHours(-hours).ToString(Archivio.Iso,Inv)))
            using(var r=k.ExecuteReader())while(r.Read())points.Add(new{osservata_utc=r.GetString(0),valore=Archivio.Decimale(r.GetInt64(1)),qualita=r.GetString(2)});
            points.Reverse();
            await Write(ctx,200,new{codice=code,unita=sensor.Unita,punti=points});
        }
        app.MapGet("/api/stato",Stato);
        app.MapGet("/api/serie",Serie);
        app.MapGet("/pagina/stato",Stato);
        app.MapGet("/pagina/serie",Serie);
        // v0.4.33 · the models are read from their files now (a problem was already refused at start by the configuration check); a changed file is read again on a request
        // v0.4.35 · the sensors and the models are those in force at each request (the configuration can change while the program runs)
        RotteAnalisi.Configure(app,()=>viva.Corrente,new ServizioAnalisi(archive,null,Rapporto.FusoSvizzero()){FonteModelli=()=>viva.Modelli},()=>RotteAnalisi.Adesso(time),null,archive,prova);   // v0.4.32
        RotteConfigurazione.Configure(app,viva,port,token,log,null,prova,time);   // v0.4.35 (design 16)
        RotteGrafici.Configure(app,viva,archive,prova,()=>RotteAnalisi.Adesso(time),Rapporto.FusoSvizzero());   // v0.4.40 (design 22.1)

        // THE CONTRACT with SwissFM Geo: do not change names or order.
        app.MapGet("/api/letture",async ctx=>
        {
            var q=ctx.Request.Query;
            long after=0;int limit=500;string? since=null;
            if(q.ContainsKey("dopo")&&!long.TryParse(q["dopo"],NumberStyles.None,Inv,out after)){await Error(ctx,400,"Il valore di «dopo» deve essere un numero intero, zero o più.");return;}
            if(q.ContainsKey("limite")&&(!int.TryParse(q["limite"],NumberStyles.None,Inv,out limit)||limit is < 1 or > 1000)){await Error(ctx,400,"Il valore di «limite» deve essere un intero da 1 a 1000.");return;}
            if(q.ContainsKey("da"))
            {
                if(!DateTimeOffset.TryParse(q["da"],Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var d)){await Error(ctx,400,"Il valore di «da» deve essere una data e ora UTC, per esempio 2026-11-30T10:00:00Z.");return;}
                since=d.UtcDateTime.ToString(Archivio.Iso,Inv);
            }
            var rows=new List<object>();long lastId=after;bool more=false;
            bool checkpoint=q["checkpoint"]=="1";
            using var c=archive.Lettura();
            using var tx=checkpoint?c.BeginTransaction(deferred:true):null;
            long highWater=0;string? anchor=null;string? pinnedId=null;
            if(checkpoint)
            {
                using(var k=Archivio.Cmd(c,tx,"SELECT valore FROM archivio_meta WHERE chiave='archivio_id'"))pinnedId=k.ExecuteScalar() as string;
                using(var k=Archivio.Cmd(c,tx,"SELECT COALESCE(MAX(id),0) FROM letture"))highWater=Convert.ToInt64(k.ExecuteScalar(),Inv);
                if(after==0)anchor="";
                else
                {
                    using var k=Archivio.Cmd(c,tx,"SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture WHERE id=@p0",after);
                    using var r=k.ExecuteReader();
                    if(r.Read())anchor=CollectorPageContract.Fingerprint(r.GetInt64(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetInt64(4),r.GetString(5),r.GetString(6),r.GetString(7));
                }
            }
            using(var k=Archivio.Cmd(c,tx,"SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture WHERE id>@p0 AND (@p1 IS NULL OR osservata_utc>=@p1) ORDER BY id ASC LIMIT @p2",
                after,since,limit+1))
            using(var r=k.ExecuteReader())
                while(r.Read())
                {
                    if(rows.Count==limit){more=true;break;}
                    lastId=r.GetInt64(0);
                    rows.Add(new{id=lastId,indirizzo=r.GetString(1),valore_chiave=r.GetString(2),osservata_utc=r.GetString(3),valore=Archivio.Decimale(r.GetInt64(4)),qualita=r.GetString(5),motivo=r.GetString(6),ora_fonte=r.GetString(7)});
                }
            tx?.Commit();
            if(checkpoint)await Write(ctx,200,new{letture=rows,ultimo_id=lastId,altre=more,archivio_id=pinnedId,ancora_sha256=anchor,massimo_id=highWater});
            else await Write(ctx,200,new{letture=rows,ultimo_id=lastId,altre=more,archivio_id=archive.Identificativo});
        });
    }
}
