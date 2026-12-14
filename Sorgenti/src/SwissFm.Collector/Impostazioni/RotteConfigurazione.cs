using Microsoft.AspNetCore.Http.Features;
using SwissFm.Application;
using SwissFm.Collector.Presentazione;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SwissFm.Collector.Impostazioni;

/// <summary>v0.4.35 (design 16.1) · The anti-forgery token: random for each start of the program, given only to the page of this computer (never in a route under /api), compared in constant time.</summary>
public sealed class Gettone
{
    private readonly byte[] hash;
    public string Valore{get;}
    public Gettone()
    {
        Valore=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+','-').Replace('/','_').TrimEnd('=');
        hash=SHA256.HashData(Encoding.UTF8.GetBytes(Valore));
    }
    /// <summary>Constant time whatever the length (both sides are hashed first, as for the key of the interface).</summary>
    public bool Valido(string? given)=>CryptographicOperations.FixedTimeEquals(hash,SHA256.HashData(Encoding.UTF8.GetBytes(given??"")));
}

/// <summary>
/// v0.4.35 (design 16), v0.4.36 (design 18.4: «Ascolta tutto»), v0.4.38 (design 20.1 «Registra entrambi», 20.3 «Avvia con Windows», 20.G the check of an address) · The routes with which the page changes the configuration. They live ONLY under /pagina/configurazione/ (never under /api/*: the key of the interface never gives the right to
/// write), every write is a POST with a JSON body of at most 64 KiB, and every route answers only if ALL of this holds: the connection comes from this computer (loopback), the Host is a name of the
/// loopback with the right port, Origin and Sec-Fetch-Site say «this same page», the anti-forgery token is right, and the Content-Type is application/json (a form of another site cannot write).
/// The decision is one pure function (<see cref="Rifiuta"/>) so that it can be tried without a network.
/// </summary>
public static class RotteConfigurazione
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public const int MaxCorpo=64*1024;
    public const string Radice="/pagina/configurazione";
    public const string IntestazioneGettone="X-Gettone";
    /// <summary>v0.4.43.3 (RR-27) · OPTIONAL header of the four writes that change the configuration file: the fingerprint of the configuration the page read. Absent: the write goes as before.</summary>
    public const string IntestazioneImpronta="X-Impronta-Configurazione";
    private static readonly string[] Scritture={"/pagina/configurazione/punto","/pagina/configurazione/sensore","/pagina/configurazione/sensore/togli","/pagina/configurazione/prova-collegamento","/pagina/configurazione/prova-indirizzo",
        "/pagina/configurazione/ascolta-tutto",   // v0.4.36 (design 18.4): the sixth one; it changes nothing but opens a connection for 30 seconds, so it has the same protections
        "/pagina/configurazione/sensori",           // v0.4.38 (design 20.1): the seventh, «Registra entrambi»: several sensors of one address with ONE writing, all or none
        "/pagina/configurazione/avvio-automatico",  // v0.4.38 (design 20.3): the eighth, «Avvia con Windows»: only on/off comes from the request
        "/pagina/configurazione/sensori-finti/avvia",   // v0.4.40 (design 22.3, rule 9): the ninth, «Prova con sensori finti»: nothing comes from the request
        "/pagina/configurazione/sensori-finti/togli"};  // v0.4.40 (design 22.3, rule 9): the tenth, «Togli i sensori finti»: only the confirmation comes from the request

    /// <summary>True for the paths that change something (the only ones where a POST is accepted at all).</summary>
    public static bool EScrittura(PathString path)=>Scritture.Any(p=>path==new PathString(p));
    /// <summary>True for the paths of this family (the reading of the configuration and the writes): they need the same-origin rules.</summary>
    public static bool DellaFamiglia(PathString path)=>path.StartsWithSegments(Radice);

    /// <summary>
    /// The pure decision: null when the request may go on, otherwise the status and the sentence of the refusal. «scrittura» false is the reading of the configuration (no token, no body): it still
    /// needs a connection from this computer, a Host of the loopback and, if the browser says where the request comes from, that it is this page.
    /// </summary>
    public static (int Stato,string Frase)? Rifiuta(IPAddress? remoto,HostString host,int port,string? origin,string? fetchSite,string? gettone,Gettone atteso,string? contentType,bool scrittura)
    {
        if(remoto is null||!IPAddress.IsLoopback(remoto))return (403,"Questa operazione si può fare solo da questo computer.");
        if(!Web.HostAllowed(host,port))return (403,"Indirizzo non ammesso: usare http://localhost:"+port.ToString(Inv)+"/.");
        // Origin: required for a write and must be exactly the page itself; for a reading it is often absent (same-origin GET) but if present it must match
        bool originOk=origin is not null&&string.Equals(origin,"http://"+host.Value,StringComparison.OrdinalIgnoreCase);
        if(scrittura?!originOk:origin is not null&&!originOk)return (403,"La richiesta non viene dalla pagina del programma: per sicurezza non è stata eseguita.");
        // Sec-Fetch-Site: for a write it must be there and say «same-origin»; for a reading, if it is there, «same-origin» or «none» (the address typed by hand)
        if(scrittura?fetchSite!="same-origin":fetchSite is not null&&fetchSite is not ("same-origin" or "none"))return (403,"La richiesta non viene dalla pagina del programma: per sicurezza non è stata eseguita.");
        if(scrittura)
        {
            if(!atteso.Valido(gettone))return (403,"Il gettone di sicurezza della pagina manca o non è valido: ricaricare la pagina e riprovare.");
            string type=(contentType??"").Split(';')[0].Trim();
            if(!string.Equals(type,"application/json",StringComparison.OrdinalIgnoreCase))return (415,"La richiesta deve essere in formato JSON (Content-Type application/json).");
        }
        return null;
    }

    private static async Task<JsonObject?> Corpo(HttpContext ctx)
    {
        if(ctx.Request.ContentLength>MaxCorpo){await Web.Error(ctx,413,"La richiesta è troppo grande (al massimo 64 KiB).");return null;}
        var feature=ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if(feature is { IsReadOnly: false })feature.MaxRequestBodySize=MaxCorpo;
        using var ms=new MemoryStream();
        var buffer=new byte[8192];
        try
        {
            int n;
            while((n=await ctx.Request.Body.ReadAsync(buffer,ctx.RequestAborted))>0)
            {
                if(ms.Length+n>MaxCorpo){await Web.Error(ctx,413,"La richiesta è troppo grande (al massimo 64 KiB).");return null;}
                ms.Write(buffer,0,n);
            }
        }
        catch(BadHttpRequestException){await Web.Error(ctx,413,"La richiesta è troppo grande (al massimo 64 KiB).");return null;}
        try
        {
            var node=JsonNode.Parse(ms.ToArray(),null,new JsonDocumentOptions{MaxDepth=16});
            if(node is JsonObject o)return o;
        }
        catch(JsonException){/* below */}
        await Web.Error(ctx,400,"Il corpo della richiesta deve essere un testo JSON scritto correttamente (un blocco fra { e }).");
        return null;
    }

    private static Task Esito(HttpContext ctx,EsitoModifica e,Func<object> ok,ConfigurazioneViva? viva=null)
        =>e.Riuscita?Web.Write(ctx,200,ok())
            :e.Conflitto&&viva is not null
                // v0.4.43.3 (RR-27) · a conflict: the same fields as every refusal, plus the configuration as it is NOW and its fingerprint, so that the page can show both versions
                ?Web.Write(ctx,e.Stato,new{errore=e.Errore,campo=e.Campo,frase=e.Frase,errori=e.Errori,conflitto=true,impronta_attuale=ImprontaDopo(e,viva),configurazione=VistaDopo(e,viva)})
                :Web.Write(ctx,e.Stato,new{errore=e.Errore,campo=e.Campo,frase=e.Frase,errori=e.Errori});
    /// <summary>v0.4.43.3 correction cycle 1 (H-8) · The configuration and the fingerprint an answer shows are the ones taken inside the critical section of the write (<see cref="EsitoModifica.Dopo"/>), never two separate readings.</summary>
    private static object VistaDopo(EsitoModifica e,ConfigurazioneViva viva)=>ModificheConfigurazione.Vista(e.Dopo?.Config??viva.Corrente);
    private static string ImprontaDopo(EsitoModifica e,ConfigurazioneViva viva)=>e.Dopo?.Impronta??viva.ImprontaConfigurazione();
    /// <summary>v0.4.43.3 (RR-27) · The precondition of a write: the header, or null when the client did not send it.</summary>
    private static string? Impronta(HttpContext ctx)=>ctx.Request.Headers.TryGetValue(IntestazioneImpronta,out var h)&&h.Count>0?h[0]??"":null;

    private static int PortaDi(JsonObject o,out string? why)
    {
        why=null;
        if(o["porta"] is JsonValue v)
        {
            if(v.TryGetValue<int>(out var i)&&i is >=1 and <=65535)return i;
            if(v.TryGetValue<string>(out var s)&&int.TryParse(s.Trim(),NumberStyles.None,Inv,out i)&&i is >=1 and <=65535)return i;
        }
        else if(o["porta"] is null)return 1883;
        why="La porta deve essere un numero intero da 1 a 65535.";return 0;
    }
    private static string Testo(JsonObject o,string name)=>o[name] is JsonValue v&&v.TryGetValue<string>(out var s)?s:"";

    /// <summary>v0.4.38 (design 20.D, 20.A, 20.B) · What the page is told about a message that was read: as before, plus the values in words, the short summary and nothing else.</summary>
    private static object Letto(Prove.ComeLetto r)=>new{leggibile=r.Leggibile,valore=r.Valore,ora_del_sensore=r.OraDelSensore,nomi_valori=r.NomiValori,frase=r.Frase,
        valori=r.Valori.Select(v=>new{nome=v.Nome,testo=v.Testo,numero=v.Numero}).ToList(),riassunto=r.Riassunto};

    /// <summary>
    /// v0.4.38 (design 20.3) · Pure: what the request of «Avvia con Windows» asks: true (on), false (off), or null when the body is anything but exactly { "attivo": true|false }.
    /// No path and no name can come from the request: any other field is a refusal.
    /// </summary>
    public static bool? RichiestaAvvio(JsonObject body)
        =>body.Count==1&&body["attivo"] is JsonValue v&&v.GetValueKind() is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False?v.GetValue<bool>():null;

    /// <summary>v0.4.40 (design 22.3, rule 9) · Pure: the body of «Prova con sensori finti» must be exactly {} (nothing comes from the request).</summary>
    public static bool RichiestaAvviaFinti(JsonObject body)=>body.Count==0;
    /// <summary>v0.4.40 (design 22.3, rule 9) · Pure: the body of «Togli i sensori finti» must be exactly { "conferma": true }: the confirmation given in the page, and nothing else.</summary>
    public static bool RichiestaTogliFinti(JsonObject body)
        =>body.Count==1&&body["conferma"] is JsonValue v&&v.GetValueKind()==System.Text.Json.JsonValueKind.True;

    public static void Configure(WebApplication app,ConfigurazioneViva viva,int port,Gettone token,ILogger log,AvvioAutomatico? autostart=null,SwissFm.Collector.Finti.SensoriDiProva? prova=null,TimeProvider? time=null)
    {
        int inventedBusy=0;
        autostart??=AvvioAutomatico.DiQuestoComputer();   // v0.4.38 (design 20.3)
        int autostartBusy=0;
        int testConnection=0,testAddress=0;   // one test at a time each: 1 = running

        // a refusal is answered with its sentence; the body is never read before the checks pass
        async Task<bool> Ammesso(HttpContext ctx,bool write)
        {
            var h=ctx.Request.Headers;
            var no=Rifiuta(ctx.Connection.RemoteIpAddress,ctx.Request.Host,port,h.Origin.Count>0?h.Origin.ToString():null,h["Sec-Fetch-Site"].Count>0?h["Sec-Fetch-Site"].ToString():null,
                h[IntestazioneGettone].Count>0?h[IntestazioneGettone].ToString():null,token,ctx.Request.ContentType,write);
            if(no is null)return true;
            await Web.Error(ctx,no.Value.Stato,no.Value.Frase);
            return false;
        }

        // ---- the configuration for the page (never a password or a key) and the token ----
        app.MapGet(Radice,async ctx=>
        {
            if(!await Ammesso(ctx,false))return;
            await Web.Write(ctx,200,new{gettone=token.Valore,configurazione=ModificheConfigurazione.Vista(viva.Corrente),avviso_file=viva.AvvisoFile,avviso_riavvio=viva.AvvisoRiavvio,versione=viva.Versione,
                impronta=viva.ImprontaConfigurazione(),   // v0.4.43.3 (RR-27): the fingerprint of the configuration that is being shown
                avvio_automatico=VistaAvvio(autostart.Stato())});   // v0.4.38 (design 20.3): read from the disk at each reading; never a path
        });
        // v0.4.38 (design 20.G) · whether an address typed in the form is one the program accepts: the rule and its sentence are those of the file (a reading: nothing changes, nothing is opened)
        app.MapGet(Radice+"/controlla-indirizzo",async ctx=>
        {
            if(!await Ammesso(ctx,false))return;
            string typed=ctx.Request.Query["indirizzo"].ToString();
            if(typed.Length>400)typed=typed[..400];
            string? sentence=null,proposed=null;
            if(typed.Trim().Length>0)
            {
                try
                {
                    string topic=LiveTelemetryService.Topic(typed);
                    // v0.4.38 (design 20.B) · the name the program would propose for this address (and for the name of the value, when one is chosen and valid)
                    string value=ctx.Request.Query["valore"].ToString();
                    try{value=LiveTelemetryService.ValueKey(value.Length>80?"":value);}catch(ArgumentException){value="";}
                    proposed=Prove.ProponiNome(topic,value);
                }
                catch(ArgumentException ex){sentence=ex.Message;}
            }
            await Web.Write(ctx,200,new{valido=sentence is null,frase=sentence,nome_proposto=proposed});
        });
        // the code proposed from a name (a reading, like the view: no state changes)
        app.MapGet(Radice+"/codice",async ctx=>
        {
            if(!await Ammesso(ctx,false))return;
            string name=ctx.Request.Query["nome"].ToString();
            if(name.Length>200)name=name[..200];
            await Web.Write(ctx,200,new{codice=ModificheConfigurazione.ProponiCodice(name,viva.Corrente.Sensori.Select(s=>s.Codice))});
        });

        // ---- the collection point ----
        app.MapPost(Radice+"/punto",async ctx=>
        {
            if(!await Ammesso(ctx,true))return;
            var body=await Corpo(ctx);if(body is null)return;
            var e=viva.Modifica(root=>ModificheConfigurazione.ImpostaPunto(root,body),impronta:Impronta(ctx));
            await Esito(ctx,e,()=>new{ok=true,configurazione=VistaDopo(e,viva),avviso_riavvio=viva.AvvisoRiavvio,impronta=ImprontaDopo(e,viva)},viva);
        });

        // ---- the sensors ----
        app.MapPost(Radice+"/sensore",async ctx=>
        {
            if(!await Ammesso(ctx,true))return;
            var body=await Corpo(ctx);if(body is null)return;
            bool isNew=body["nuovo"] is JsonValue nv&&nv.TryGetValue<bool>(out var b)&&b;
            string code="";
            var e=viva.Modifica(root=>ModificheConfigurazione.ImpostaSensore(root,body,isNew,out code),root=>ModificheConfigurazione.PosizioneSensore(root,code,isNew),impronta:Impronta(ctx));
            await Esito(ctx,e,()=>new{ok=true,codice=code,configurazione=VistaDopo(e,viva),impronta=ImprontaDopo(e,viva)},viva);
        });
        // v0.4.38 (design 20.1) · «Registra entrambi»: from 1 to 8 sensors of one address in ONE change: one validation of the whole file, one dated copy, one writing, one line in the
        // register. If one of them is not valid nothing is written, and the answer names the field of its row.
        app.MapPost(Radice+"/sensori",async ctx=>
        {
            if(!await Ammesso(ctx,true))return;
            var body=await Corpo(ctx);if(body is null)return;
            var codes=new List<string>();
            var e=viva.Modifica(root=>ModificheConfigurazione.AggiungiSensori(root,body,out codes),null,
                (root,sentence)=>ModificheConfigurazione.AssociaInsieme(sentence,(root["sensori"] as JsonArray)?.Count??0,codes.Count),Impronta(ctx));
            await Esito(ctx,e,()=>new{ok=true,codici=codes,configurazione=VistaDopo(e,viva),impronta=ImprontaDopo(e,viva)},viva);
        });
        app.MapPost(Radice+"/sensore/togli",async ctx=>
        {
            if(!await Ammesso(ctx,true))return;
            var body=await Corpo(ctx);if(body is null)return;
            string code=Testo(body,"codice").Trim();
            var e=viva.Modifica(root=>ModificheConfigurazione.TogliSensore(root,code),impronta:Impronta(ctx));
            await Esito(ctx,e,()=>new{ok=true,configurazione=VistaDopo(e,viva),impronta=ImprontaDopo(e,viva)},viva);
        });

        // ---- «Prova il collegamento»: a temporary connection with the data in the form; the password is never kept, never written, never logged ----
        app.MapPost(Radice+"/prova-collegamento",async ctx=>
        {
            if(!await Ammesso(ctx,true))return;
            var body=await Corpo(ctx);if(body is null)return;
            string host=Testo(body,"indirizzo").Trim();
            if(host.Length==0){await Web.Write(ctx,400,new{errore="Scrivere l'indirizzo del punto di raccolta.",campo="indirizzo",frase="Scrivere l'indirizzo del punto di raccolta."});return;}
            int doorPort=PortaDi(body,out var why);
            if(why is not null){await Web.Write(ctx,400,new{errore=why,campo="porta",frase=why});return;}
            bool tls=body["tls"] is JsonValue tv&&tv.TryGetValue<bool>(out var t)&&t;
            var saved=viva.Corrente.Punto;
            string password=Testo(body,"password");
            bool useSaved=body["usa_password_salvata"] is JsonValue uv&&uv.TryGetValue<bool>(out var u)&&u;
            if(useSaved)
            {
                // the saved password goes only to the collection point it was saved for: another address, port or TLS means typing it again
                if(!(string.Equals(host,saved.Indirizzo,StringComparison.OrdinalIgnoreCase)&&doorPort==saved.Porta&&tls==saved.Tls))
                {
                    const string s="Per provare un indirizzo, una porta o un TLS diversi da quelli salvati bisogna scrivere di nuovo la password.";
                    await Web.Write(ctx,400,new{errore=s,campo="password",frase=s});return;
                }
                password=saved.Password;
            }
            var point=new PuntoDiRaccolta(host,doorPort,Testo(body,"utente").Trim(),password,tls,saved.NomeCliente);
            var consents=LettoreConfigurazione.ControllaConsensi(viva.Corrente with{Punto=point}).Where(x=>x.Contains("punto_di_raccolta.tls",StringComparison.Ordinal)).ToList();
            if(consents.Count>0)
            {
                var (field,sentence)=ModificheConfigurazione.Associa(consents[0],null);
                await Web.Write(ctx,400,new{errore=consents[0],campo=field,frase=sentence});return;
            }
            if(Interlocked.CompareExchange(ref testConnection,1,0)!=0){await Web.Error(ctx,409,"Un'altra prova del collegamento è già in corso: attendere che finisca (al massimo 10 secondi).");return;}
            try
            {
                var r=await Prove.ProvaCollegamento(point,ctx.RequestAborted);
                await Web.Write(ctx,200,new{esito=r.Categoria,riuscita=r.Riuscita,frase=r.Frase,frase_breve=r.Breve});   // v0.4.38 (design 20.H): the short sentence first
            }
            finally{Interlocked.Exchange(ref testConnection,0);}
        });

        // ---- «Prova» of the address of a sensor: listens to ONE exact address for at most 30 seconds, writes nothing anywhere ----
        app.MapPost(Radice+"/prova-indirizzo",async ctx=>
        {
            if(!await Ammesso(ctx,true))return;
            var body=await Corpo(ctx);if(body is null)return;
            string topic,key;
            try{topic=LiveTelemetryService.Topic(Testo(body,"indirizzo"));}
            catch(ArgumentException ex){await Web.Write(ctx,400,new{errore="Campo «indirizzo»: "+ex.Message,campo="indirizzo",frase=ex.Message});return;}
            try{key=LiveTelemetryService.ValueKey(Testo(body,"valore"));}
            catch(ArgumentException ex){await Web.Write(ctx,400,new{errore="Campo «valore»: "+ex.Message,campo="valore",frase=ex.Message});return;}
            var point=viva.Corrente.Punto;
            if(!point.Impostato){const string s="Prima bisogna impostare il punto di raccolta (primo passo): senza di quello non si può ascoltare l'indirizzo di un sensore.";await Web.Write(ctx,400,new{errore=s,campo=(string?)null,frase=s});return;}
            if(Interlocked.CompareExchange(ref testAddress,1,0)!=0){await Web.Error(ctx,409,"Un'altra prova dell'indirizzo è già in corso: attendere che finisca (al massimo 30 secondi), oppure chiuderla.");return;}
            try
            {
                var r=await Prove.ProvaIndirizzo(point,topic,key,ctx.RequestAborted);
                // v0.4.36 · the kind of measure the name of a value (or the address) lets one guess: only a proposal for the form
                var (forAddress,byName)=Prove.Proposte(topic,r.Letto?.NomiValori??Array.Empty<string>());
                var (nameForAddress,namesByName)=Prove.NomiPerSensori(topic,r.Letto?.NomiValori??Array.Empty<string>());   // v0.4.38 (design 20.B): the proposed names
                await Web.Write(ctx,200,new{esito=r.Esito,frase=r.Frase,frase_breve=r.Breve,contenuto=r.Contenuto,ritenuto=r.Ritenuto,
                    letto=r.Letto is null?null:Letto(r.Letto),
                    tipo_proposto=forAddress,tipi_proposti=byName,nome_proposto=nameForAddress,nomi_proposti=namesByName,massimo_insieme=Prove.MaxInsieme});
            }
            catch(OperationCanceledException) when(ctx.RequestAborted.IsCancellationRequested){/* the page left: nothing to answer, the slot is freed below */}
            finally{Interlocked.Exchange(ref testAddress,0);}
        });

        // ---- v0.4.36 (design 18.4) · «Ascolta tutto per 30 secondi»: every address of the SAVED collection point, for 30 seconds; writes nothing anywhere. The request carries no address
        // and no password: only the saved point is used. One listening at a time: it shares its place with «Prova» of the address. ----
        app.MapPost(Radice+"/ascolta-tutto",async ctx=>
        {
            if(!await Ammesso(ctx,true))return;
            var body=await Corpo(ctx);if(body is null)return;
            var point=viva.Corrente.Punto;
            if(!point.Impostato){const string s="Prima bisogna impostare il punto di raccolta (primo passo): senza di quello non si può ascoltare.";await Web.Write(ctx,400,new{errore=s,campo=(string?)null,frase=s});return;}
            if(Interlocked.CompareExchange(ref testAddress,1,0)!=0){await Web.Error(ctx,409,"Un altro ascolto è già in corso: attendere che finisca (al massimo 30 secondi), oppure annullarlo.");return;}
            try
            {
                var r=await Prove.AscoltaTutto(point,ctx.RequestAborted);
                await Web.Write(ctx,200,new{esito=r.Esito,frase=r.Frase,frase_breve=r.Breve,secondi=(int)Prove.TempoMassimoAscolto.TotalSeconds,altri=r.Altri,ignorati=r.Ignorati,massimo=Prove.ElencoAscolto.MaxIndirizzi,
                    indirizzi=r.Indirizzi.Select(a=>
                    {
                        var (forAddress,byName)=Prove.Proposte(a.Indirizzo,a.Letto.NomiValori);
                        var (nameForAddress,namesByName)=Prove.NomiPerSensori(a.Indirizzo,a.Letto.NomiValori);
                        return new{indirizzo=a.Indirizzo,messaggi=a.Messaggi,esito=Prove.EsitoAscolto.Messaggio,frase=a.Frase,contenuto=a.Contenuto,ritenuto=a.Ritenuto,
                            letto=Letto(a.Letto),
                            tipo_proposto=forAddress,tipi_proposti=byName,nome_proposto=nameForAddress,nomi_proposti=namesByName,massimo_insieme=Prove.MaxInsieme};
                    }).ToList()});
            }
            catch(OperationCanceledException) when(ctx.RequestAborted.IsCancellationRequested){/* the page left or pressed «Annulla»: nothing to answer, the place is freed below */}
            finally{Interlocked.Exchange(ref testAddress,0);}
        });

        // ---- v0.4.40 (design 22.3, rules 1, 6, 9) · the invented sensors: start and removal. Every protection of the other writes; NOTHING but the confirmation comes from the
        // request (no path, no name, no number); one at a time. Neither writes sensori.json, the real file of the readings or the register of the changes: the invented sensors live in their own files. ----
        if(prova is not null)
        {
            app.MapPost(Radice+"/sensori-finti/avvia",async ctx=>
            {
                if(!await Ammesso(ctx,true))return;
                var body=await Corpo(ctx);if(body is null)return;
                if(!RichiestaAvviaFinti(body)){await Web.Error(ctx,400,"Questa richiesta non porta nessun dato: i sensori finti sono decisi dal programma.");return;}
                if(Interlocked.CompareExchange(ref inventedBusy,1,0)!=0){await Web.Error(ctx,409,"Un altro cambiamento dei sensori finti è in corso: riprovare fra un momento.");return;}
                try
                {
                    var (done,status,sentence)=prova.Avvia((time??TimeProvider.System).Utc());
                    if(!done){await Web.Write(ctx,status,new{errore=sentence,frase=sentence,sensori_di_prova=Web.StatoProva(prova)});return;}
                    await Web.Write(ctx,200,new{ok=true,frase=sentence,sensori_di_prova=Web.StatoProva(prova)});
                }
                finally{Interlocked.Exchange(ref inventedBusy,0);}
            });
            app.MapPost(Radice+"/sensori-finti/togli",async ctx=>
            {
                if(!await Ammesso(ctx,true))return;
                var body=await Corpo(ctx);if(body is null)return;
                if(!RichiestaTogliFinti(body)){await Web.Error(ctx,400,"Per togliere i sensori finti la richiesta deve portare soltanto la conferma data nella pagina: nient'altro è accettato.");return;}
                if(Interlocked.CompareExchange(ref inventedBusy,1,0)!=0){await Web.Error(ctx,409,"Un altro cambiamento dei sensori finti è in corso: riprovare fra un momento.");return;}
                try
                {
                    var (done,status,sentence)=prova.Togli();
                    if(!done){await Web.Write(ctx,status,new{errore=sentence,frase=sentence,sensori_di_prova=Web.StatoProva(prova)});return;}
                    await Web.Write(ctx,200,new{ok=true,frase=sentence,sensori_di_prova=Web.StatoProva(prova)});
                }
                finally{Interlocked.Exchange(ref inventedBusy,0);}
            });
        }

        // ---- v0.4.38 (design 20.3) · «Avvia con Windows»: ONLY on/off comes from the request; the folder, the name of the file and the executable are decided by the program.
        // On another system the answer is «not available here» (409). One request at a time. A line goes in the register of the changes (no path in it). ----
        app.MapPost(Radice+"/avvio-automatico",async ctx=>
        {
            if(!await Ammesso(ctx,true))return;
            var body=await Corpo(ctx);if(body is null)return;
            if(RichiestaAvvio(body) is not bool on){await Web.Error(ctx,400,"La richiesta deve dire soltanto se l'avvio automatico va attivato o tolto (sì o no): nient'altro è accettato.");return;}
            var now=autostart.Stato();
            if(!now.Disponibile){await Web.Write(ctx,409,new{errore=now.Frase,frase=now.Frase,avvio_automatico=VistaAvvio(now)});return;}
            if(Interlocked.CompareExchange(ref autostartBusy,1,0)!=0){await Web.Error(ctx,409,"Un altro cambiamento dell'avvio automatico è in corso: riprovare fra un momento.");return;}
            try
            {
                var (done,state,why)=autostart.Imposta(on);
                if(!done){await Web.Write(ctx,500,new{errore=why,frase=why,avvio_automatico=VistaAvvio(state)});return;}
                viva.Annota(on?"Avvio con Windows attivato dalla pagina":"Avvio con Windows disattivato dalla pagina");
                await Web.Write(ctx,200,new{ok=true,avvio_automatico=VistaAvvio(state)});
            }
            finally{Interlocked.Exchange(ref autostartBusy,0);}
        });
    }

    private static object VistaAvvio(StatoAvvio s)=>new{disponibile=s.Disponibile,attivo=s.Attivo,frase=s.Frase};
}
