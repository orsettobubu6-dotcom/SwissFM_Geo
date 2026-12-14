using SwissFm.Collector.ArchivioDati;
using System.Globalization;
using System.IO.Compression;

namespace SwissFm.Collector.Presentazione;

// v0.4.32 · The three read-only analysis routes (GET). /api/analisi/* sits under /api, so the key rule of the other routes applies to it;
// /pagina/analisi/* are the twins for the page (same rule as /pagina/*). Both are registered by Web.Configure.
public static class RotteAnalisi
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private const string Esempio="2026-11-30T10:00:00Z";
    private static readonly DateTime Inizio=new(2000,1,1,0,0,0,DateTimeKind.Utc);

    public static DateTime Adesso()=>Adesso(TimeProvider.System);
    /// <summary>v0.4.43.1 (design 26.1) · «adesso» of a report or of a request, cut to the second, from the clock the caller holds.</summary>
    public static DateTime Adesso(TimeProvider time)=>time.UtcAlSecondo();

    /// <summary>«aaaa-mm-ggThh:mm:ssZ» exactly (UTC), or null.</summary>
    public static DateTime? Istante(string? text)
    {
        if(text is null||!DateTime.TryParseExact(text,Archivio.Iso,Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var t))return null;
        return DateTime.SpecifyKind(t,DateTimeKind.Utc);
    }

    /// <summary>Reads «da» and «a»; on a problem the sentence is returned and nothing is thrown.</summary>
    public static string? Periodo(IQueryCollection q,out DateTime da,out DateTime a)
    {
        da=a=default;
        foreach(string name in new[]{"da","a"})
            if(!q.ContainsKey(name)||q[name].ToString().Length==0)return "Manca il parametro «"+name+"»: scrivere una data e ora UTC, per esempio "+Esempio+".";
        var d=Istante(q["da"].ToString());
        if(d is null)return "Il valore di «da» deve essere una data e ora UTC nella forma aaaa-mm-ggThh:mm:ssZ, per esempio "+Esempio+".";
        var e=Istante(q["a"].ToString());
        if(e is null)return "Il valore di «a» deve essere una data e ora UTC nella forma aaaa-mm-ggThh:mm:ssZ, per esempio "+Esempio+".";
        // v0.4.34 (aspnet 6) · the archive cannot hold a date before 2000 (Archivio.Earliest): a request about such a period is refused, it must never become a 500
        if(d.Value<Inizio)return "L'inizio del periodo («da») è troppo vecchio: l'archivio non contiene date prima del 01.01.2000.";
        if(e<=d)return "L'inizio del periodo («da») deve venire prima della fine («a»).";
        if(e.Value-d.Value>TimeSpan.FromDays(ServizioAnalisi.MaxGiorni))return "Il periodo non può essere più lungo di "+ServizioAnalisi.MaxGiorni.ToString(Inv)+" giorni.";
        da=d.Value;a=e.Value;return null;
    }

    internal static string Swiss(long n)=>n.ToString("#,0",Inv).Replace(",","’");

    public static void Configure(WebApplication app,Func<Configurazione> configuration,ServizioAnalisi service,Func<DateTime> now,LimiteAnalisi? limiter=null,Archivio? archive=null,SwissFm.Collector.Finti.SensoriDiProva? prova=null)
    {   // v0.4.35: the configuration is read at every request (it can change while the program runs)
        limiter??=new LimiteAnalisi();
        var time=new OrologioDaFunzione(now);   // v0.4.43.1 (design 26.1): the clock of the routes is the one given to Configure, seen as a TimeProvider
        // v0.4.40 (design 22.3, rules 4 and 5) · the invented sensors live in their own archive. The twins of the page (/pagina/*, this computer only) always see them, marked;
        // under /api/* they do not exist unless the request says «finti=si» (asked by code: 404; in a list: absent). The rule is one: Web.ConFinti.
        SwissFm.Collector.Finti.FintiAttivi? Finti(HttpContext ctx)=>prova is not null&&Web.ConFinti(ctx)?prova.Attivi:null;
        ServizioAnalisi Di(SwissFm.Collector.Finti.FintiAttivi f)=>new(f.Archivio,f.Modelli,service.Fuso);
        (Sensore? Sensore,ServizioAnalisi Servizio) Trova(HttpContext ctx,Configurazione config,string code)
        {
            if(!SwissFm.Analisi.SensoriFinti.Riservato(code))return (config.Sensori.FirstOrDefault(s=>s.Codice==code),service);
            var f=Finti(ctx);
            return f is null?(null,service):(f.Config.Sensori.FirstOrDefault(s=>s.Codice==code),Di(f));
        }
        List<(Sensore Sensore,ServizioAnalisi Servizio)> Tutti(HttpContext ctx,Configurazione config)
        {
            var list=config.Sensori.Select(x=>(x,service)).ToList();
            if(Finti(ctx) is { } f){var sf=Di(f);list.AddRange(f.Config.Sensori.Select(x=>(x,sf)));}
            return list;
        }
        // an answer that holds invented data says so (field added, none removed)
        Task Rispondi(HttpContext ctx,bool finti,object body)=>finti?Web.Write(ctx,200,Web.ConAvvisoFinti(body)):Web.Write(ctx,200,body);
        // v0.4.34 (design 15.3) · every heavy route runs under the limit: one at a time, eight wait, then 503 with a sentence and «Retry-After». The request that is abandoned
        // (RequestAborted) stops at the next block read from the archive; a period with too many readings is refused with a sentence (400), never loaded.
        async Task Pesante(HttpContext ctx,Func<CancellationToken,Task> body)
        {
            var ct=ctx.RequestAborted;
            bool entered;
            try{entered=await limiter.Entra(ct);}
            catch(OperationCanceledException){return;}
            if(!entered)
            {
                ctx.Response.Headers["Retry-After"]=LimiteAnalisi.SecondiRiprova.ToString(Inv);
                await Web.Error(ctx,503,"Il programma sta già facendo altre analisi: riprovare fra qualche secondo.");
                return;
            }
            try{await body(ct);}
            catch(OperationCanceledException) when(ct.IsCancellationRequested){/* the page was closed: nothing to answer */}
            catch(TroppeLettureException)
            {
                await Web.Error(ctx,400,"Il periodo scelto contiene troppe letture: un'analisi ne può usare al massimo "+Swiss(Archivio.MaxLettureAnalisi)+". Scegliere un periodo più corto.");
            }
            finally{limiter.Esci();}
        }
        async Task Copertura(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["codice"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del sensore.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            var (sensor,svc)=Trova(ctx,config,code);
            if(sensor is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            await Pesante(ctx,async ct=>{var r=svc.Analizza(sensor,da,a,now(),null,ct);await Rispondi(ctx,sensor.Finto,RispostaAnalisi.CoperturaSensore(sensor,r.Copertura));});
        }
        async Task Superamenti(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["codice"].ToString(),limitCode=q["soglia"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del sensore.");return;}
            if(limitCode.Length==0){await Web.Error(ctx,400,"Manca il parametro «soglia»: scrivere il codice della soglia.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            var (sensor,svc)=Trova(ctx,config,code);
            if(sensor is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            var t=sensor.ElencoSoglie.FirstOrDefault(x=>x.Codice==limitCode);
            if(t is null){await Web.Error(ctx,404,"Soglia non trovata per questo sensore: controllare il codice della soglia.");return;}
            await Pesante(ctx,async ct=>{var r=svc.Analizza(sensor,da,a,now(),limitCode,ct);await Rispondi(ctx,sensor.Finto,RispostaAnalisi.Superamenti(sensor,t,r.Soglie[0].Risultato));});
        }
        async Task Riepilogo(HttpContext ctx)
        {
            var config=configuration();
            if(Periodo(ctx.Request.Query,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            await Pesante(ctx,async ct=>
            {
                var adesso=now();
                var all=new List<AnalisiSensore>();
                foreach(var (s,sv) in Tutti(ctx,config))all.Add(sv.Analizza(s,da,a,adesso,null,ct));
                await Rispondi(ctx,all.Any(x=>x.Sensore.Finto),RispostaAnalisi.Riepilogo(da,a,adesso,all));
            });
        }
        // ---------------- v0.4.33 ----------------
        string NoZone="Su questo computer non c'è il fuso orario svizzero (Europe/Zurich): le analisi per giorno non si possono fare.";
        async Task Escluse(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["codice"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del sensore.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            var (sensor,svc)=Trova(ctx,config,code);
            if(sensor is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            if(service.Fuso is null){await Web.Error(ctx,500,NoZone);return;}
            await Pesante(ctx,async ct=>await Rispondi(ctx,sensor.Finto,RispostaAnalisi.Escluse(sensor,svc.Escluse(sensor,da,a,now(),ct))));
        }
        // v0.4.34 (prestazioni 2) · ONE request for all the sensors and the discards: the view «Letture escluse» used to make one request for each sensor
        async Task EscluseRiepilogo(HttpContext ctx)
        {
            var config=configuration();
            if(Periodo(ctx.Request.Query,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            if(service.Fuso is null){await Web.Error(ctx,500,NoZone);return;}
            await Pesante(ctx,async ct=>
            {
                var adesso=now();
                var each=new List<object>();
                bool invented=false;
                foreach(var (s,sv) in Tutti(ctx,config)){each.Add(RispostaAnalisi.Escluse(s,sv.Escluse(s,da,a,adesso,ct)));invented|=s.Finto;}
                await Rispondi(ctx,invented,RispostaAnalisi.EscluseRiepilogo(da,a,each,service.Scarti(da,a,adesso,ct)));
            });
        }
        async Task Raffronto(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["codice"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del sensore.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            var (sensor,svc)=Trova(ctx,config,code);
            if(sensor is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            await Pesante(ctx,async ct=>await Rispondi(ctx,sensor.Finto,RispostaAnalisi.Raffronto(svc.Raffronta(sensor,da,a,now(),null,ct))));
        }
        async Task Confronto(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["modello"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «modello»: scrivere il codice del modello.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            var model=config.ElencoModelli.FirstOrDefault(m=>m.Codice==code);
            var svc=service;var owner=config;
            if(SwissFm.Analisi.SensoriFinti.Riservato(code))   // v0.4.40: the invented model, with the invented sensors and their archive
            {
                var f=Finti(ctx);
                model=f?.Config.ElencoModelli.FirstOrDefault(m=>m.Codice==code);
                if(f is not null){svc=Di(f);owner=f.Config;}
            }
            if(model is null){await Web.Error(ctx,404,"Modello non trovato: controllare il codice.");return;}
            if(service.Fuso is null){await Web.Error(ctx,500,NoZone);return;}
            await Pesante(ctx,async ct=>
            {
                var (r,error)=svc.Confronta(model,owner,da,a,now(),ct);
                await Rispondi(ctx,SwissFm.Analisi.SensoriFinti.Riservato(model.Codice),r is null?RispostaAnalisi.ConfrontoNonDisponibile(model,da,a,error??"Il confronto non è disponibile."):RispostaAnalisi.Confronto(model,r));
            });
        }
        // v0.4.42 (design 24.6) · «Misure contro modello»: the verdict «verdetto v1» of a model on a period, read-only, same rules as «confronto» (key under /api, heavy-work limit, the invented
        // model only for the page or with «finti=si»). «formato=csv» gives the table as a CSV file (same route: no new route). Nothing is written.
        async Task Verdetto_(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["modello"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «modello»: scrivere il codice del modello.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            string format=q.ContainsKey("formato")?q["formato"].ToString():"json";
            if(format is not ("json" or "csv")){await Web.Error(ctx,400,"Il valore di «formato» deve essere «json» oppure «csv».");return;}
            // v0.4.43.1 (design 26.3): «metodo» chooses the named version of the verdict; the default is «verdetto v2», «v1» gives the numbers of v0.4.42 unchanged
            string metodo=q.ContainsKey("metodo")?q["metodo"].ToString():"v2";
            if(metodo is not ("v1" or "v2")){await Web.Error(ctx,400,"Il valore di «metodo» deve essere «v1» oppure «v2».");return;}
            var versione=metodo=="v1"?SwissFm.Analisi.VersioneVerdetto.V1:SwissFm.Analisi.VersioneVerdetto.V2;
            // v0.4.43.3 (design 28): «qualificazione» chooses the rule that limits a good total because of a badly measured month; the default is «v2», «v1» reproduces the 0.4.43.2 qualification. It changes no number and no word of the verdict.
            string qualif=q.ContainsKey("qualificazione")?q["qualificazione"].ToString():"v2";
            if(qualif is not ("v1" or "v2")){await Web.Error(ctx,400,"Il valore di «qualificazione» deve essere «v1» oppure «v2».");return;}
            var regola=qualif=="v1"?SwissFm.Analisi.RegolaQualificazione.V1:SwissFm.Analisi.RegolaQualificazione.V2;
            var model=config.ElencoModelli.FirstOrDefault(m=>m.Codice==code);
            var svc=service;var owner=config;
            if(SwissFm.Analisi.SensoriFinti.Riservato(code))   // the invented model, with the invented sensors and their archive (rule of v0.4.40)
            {
                var f=Finti(ctx);
                model=f?.Config.ElencoModelli.FirstOrDefault(m=>m.Codice==code);
                if(f is not null){svc=Di(f);owner=f.Config;}
            }
            if(model is null){await Web.Error(ctx,404,"Modello non trovato: controllare il codice.");return;}
            if(service.Fuso is null){await Web.Error(ctx,500,NoZone);return;}
            bool invented=SwissFm.Analisi.SensoriFinti.Riservato(model.Codice);
            await Pesante(ctx,async ct=>
            {
                var adesso=now();
                var (r,error)=svc.Confronta(model,owner,da,a,adesso,ct);
                if(r is null)
                {
                    if(format=="csv"){await RispostaVerdetto.ScriviCsv(ctx,RispostaVerdetto.CsvNonDisponibile(model,da,a,adesso,error??"il confronto non è disponibile.",invented,versione==SwissFm.Analisi.VersioneVerdetto.V1?SwissFm.Analisi.Verdetto.Metodo:SwissFm.Analisi.Verdetto.MetodoV2),model.Codice);return;}   // v0.4.42 (SP-4): 200 and a CSV with the reason, like the JSON
                    await Rispondi(ctx,invented,RispostaVerdetto.NonDisponibile(model,da,a,error??"il confronto non è disponibile.",versione==SwissFm.Analisi.VersioneVerdetto.V1?SwissFm.Analisi.Verdetto.Metodo:SwissFm.Analisi.Verdetto.MetodoV2));return;
                }
                var v=SwissFm.Analisi.Verdetto.Calcola(r.OreSoloValide,da,a,adesso,service.Fuso,versione,regola);
                if(format=="csv"){await RispostaVerdetto.ScriviCsv(ctx,RispostaVerdetto.Csv(model,v,adesso,invented),model.Codice);return;}
                await Rispondi(ctx,invented,RispostaVerdetto.Json(model,r,v));
            });
        }
        app.MapGet("/api/verdetto",Verdetto_);
        app.MapGet("/pagina/verdetto",Verdetto_);
        async Task Scarti(HttpContext ctx)
        {
            if(Periodo(ctx.Request.Query,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            if(service.Fuso is null){await Web.Error(ctx,500,NoZone);return;}
            await Pesante(ctx,async ct=>await Web.Write(ctx,200,RispostaAnalisi.Scarti(service.Scarti(da,a,now(),ct))));
        }
        // The contents of the discarded messages are only here (never in the twins for the page); with a key set, /api/* always asks for it.
        async Task ElencoScarti(HttpContext ctx)
        {
            var q=ctx.Request.Query;
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            int limit=50;
            if(q.ContainsKey("limite")&&(!int.TryParse(q["limite"],NumberStyles.None,Inv,out limit)||limit is < 1 or > 200)){await Web.Error(ctx,400,"Il valore di «limite» deve essere un intero da 1 a 200.");return;}
            var adesso=now();var cut=a<adesso?a:adesso;
            await Web.Write(ctx,200,RispostaAnalisi.ElencoScarti(da,a,limit,cut>da?service.Archivio.ElencoScarti(da,cut,limit):new()));
        }
        async Task Modelli(HttpContext ctx)
        {
            var f=Finti(ctx);
            await Rispondi(ctx,f is not null,RispostaAnalisi.Modelli(f is null?configuration().ElencoModelli:configuration().ElencoModelli.Concat(f.Config.ElencoModelli)));
        }
        // ---------------- v0.4.39 (design 21.3, 21.5) · two more read-only routes: totals per day or month, silences. Same rules as the others (key under /api, heavy-work limit). ----------------
        async Task Totali(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["codice"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del sensore.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            string step=q.ContainsKey("passo")?q["passo"].ToString():"giorno";
            if(step is not ("giorno" or "mese")){await Web.Error(ctx,400,"Il valore di «passo» deve essere «giorno» oppure «mese».");return;}
            var (sensor,svc)=Trova(ctx,config,code);
            if(sensor is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            if(service.Fuso is null){await Web.Error(ctx,500,NoZone);return;}
            await Pesante(ctx,async ct=>await Rispondi(ctx,sensor.Finto,RispostaAnalisi.Totali(svc.Totali(sensor,da,a,now(),step=="mese"?SwissFm.Analisi.PassoPeriodo.Mese:SwissFm.Analisi.PassoPeriodo.Giorno,ct),"Europe/Zurich")));
        }
        async Task Silenzio(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["codice"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del sensore.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            var (sensor,svc)=Trova(ctx,config,code);
            if(sensor is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            await Pesante(ctx,async ct=>{var r=svc.Analizza(sensor,da,a,now(),"",ct);await Rispondi(ctx,sensor.Finto,RispostaAnalisi.SilenzioSensore(sensor,r.Silenzio!));});
        }
        // ---------------- v0.4.41 (design 23.2, 23.3, 23.6) · three more read-only routes: the tree of the counters, the balance of a main counter, the coherence of a power
        // sensor with its counter. Same rules as the others (key under /api, heavy-work limit, invented sensors only for the page or with «finti=si»). ----------------
        (IReadOnlyList<Sensore> Sensori,ServizioAnalisi Servizio) Insieme(HttpContext ctx,Configurazione config,Sensore s)
        {
            if(s.Finto&&Finti(ctx) is { } f)return (f.Config.Sensori,Di(f));
            return (config.Sensori,service);
        }
        bool Passo(HttpContext ctx,out SwissFm.Analisi.PassoPeriodo step)
        {
            string v=ctx.Request.Query.ContainsKey("passo")?ctx.Request.Query["passo"].ToString():"giorno";
            step=v=="mese"?SwissFm.Analisi.PassoPeriodo.Mese:SwissFm.Analisi.PassoPeriodo.Giorno;
            return v is "giorno" or "mese";
        }
        // v0.4.41 (design 23.10, point 10) · «da» and «a» are NOT read here, on purpose: this route says the structure and the balance of the LAST WHOLE DAY only; for any other period there is «bilancio».
        async Task Albero_(HttpContext ctx)
        {
            var config=configuration();
            await Pesante(ctx,async ct=>
            {
                var adesso=now();
                var (nodes,pairs)=Collegare.Struttura(config.Sensori,service.Fuso is null?null:service,adesso,ct);
                bool invented=false;
                if(Finti(ctx) is { } f)
                {
                    var (n2,p2)=Collegare.Struttura(f.Config.Sensori,service.Fuso is null?null:Di(f),adesso,ct);
                    nodes.AddRange(n2);pairs.AddRange(p2);invented=true;
                }
                await Rispondi(ctx,invented,Collegare.RispostaAlbero(nodes,pairs,adesso,service.Fuso));
            });
        }
        async Task Bilancio(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["codice"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del contatore principale.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            if(!Passo(ctx,out var step)){await Web.Error(ctx,400,"Il valore di «passo» deve essere «giorno» oppure «mese».");return;}
            var (sensor,_)=Trova(ctx,config,code);
            if(sensor is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            var (all,svc)=Insieme(ctx,config,sensor);
            if(!sensor.Contatore||Collegare.Figli(all,sensor).Count==0){await Web.Error(ctx,400,"Il sensore «"+sensor.Codice+"» non è un contatore principale: nessun contatore lo indica come «Contatore principale», quindi non ha un bilancio.");return;}
            if(service.Fuso is null){await Web.Error(ctx,500,NoZone);return;}
            await Pesante(ctx,async ct=>await Rispondi(ctx,sensor.Finto,Collegare.RispostaBilancio(Collegare.Bilancio(svc,all,sensor,da,a,now(),step,ct),"Europe/Zurich")));
        }
        async Task Coerenza(HttpContext ctx)
        {
            var config=configuration();
            var q=ctx.Request.Query;
            string code=q["codice"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del sensore di potenza.");return;}
            if(Periodo(q,out var da,out var a) is { } why){await Web.Error(ctx,400,why);return;}
            if(!Passo(ctx,out var step)){await Web.Error(ctx,400,"Il valore di «passo» deve essere «giorno» oppure «mese».");return;}
            var (sensor,_)=Trova(ctx,config,code);
            if(sensor is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            var (all,svc)=Insieme(ctx,config,sensor);
            var meter=sensor.ContatoreAssociato is null?null:all.FirstOrDefault(x=>x.Codice==sensor.ContatoreAssociato);
            if(meter is null){await Web.Error(ctx,400,"Il sensore «"+sensor.Codice+"» non ha un contatore dello stesso circuito: indicarlo nelle «Altre impostazioni» della potenza.");return;}
            if(service.Fuso is null){await Web.Error(ctx,500,NoZone);return;}
            await Pesante(ctx,async ct=>await Rispondi(ctx,sensor.Finto,Collegare.RispostaCoerenza(Collegare.Coerenza(svc,sensor,meter,da,a,now(),step,ct),"Europe/Zurich")));
        }
        app.MapGet("/api/analisi/albero",Albero_);
        app.MapGet("/pagina/analisi/albero",Albero_);
        app.MapGet("/api/analisi/bilancio",Bilancio);
        app.MapGet("/pagina/analisi/bilancio",Bilancio);
        app.MapGet("/api/analisi/coerenza",Coerenza);
        app.MapGet("/pagina/analisi/coerenza",Coerenza);
        app.MapGet("/api/analisi/totali",Totali);
        app.MapGet("/pagina/analisi/totali",Totali);
        app.MapGet("/api/analisi/silenzio",Silenzio);
        app.MapGet("/pagina/analisi/silenzio",Silenzio);
        app.MapGet("/api/analisi/escluse",Escluse);
        app.MapGet("/api/analisi/escluse/riepilogo",EscluseRiepilogo);
        app.MapGet("/pagina/analisi/escluse/riepilogo",EscluseRiepilogo);
        app.MapGet("/api/analisi/raffronto",Raffronto);
        app.MapGet("/api/analisi/confronto",Confronto);
        app.MapGet("/api/analisi/scarti",Scarti);
        app.MapGet("/api/analisi/scarti/elenco",ElencoScarti);
        app.MapGet("/api/analisi/modelli",Modelli);
        app.MapGet("/pagina/analisi/escluse",Escluse);
        app.MapGet("/pagina/analisi/raffronto",Raffronto);
        app.MapGet("/pagina/analisi/confronto",Confronto);
        app.MapGet("/pagina/analisi/scarti",Scarti);
        app.MapGet("/pagina/analisi/modelli",Modelli);
        app.MapGet("/api/analisi/copertura",Copertura);
        // v0.4.35 (design 17) · «Scarica il rapporto»: the CSV files of Rapporto made in memory and packed in a zip. A GET, it changes nothing; same period limit; under the heavy-work limit.
        async Task Rapporto_(HttpContext ctx)
        {
            var q=ctx.Request.Query;
            if(!DateTime.TryParseExact(q["da"].ToString(),"yyyy-MM-dd",Inv,DateTimeStyles.None,out var primo)){await Web.Error(ctx,400,"Il valore di «da» deve essere un giorno nella forma aaaa-mm-gg, per esempio 2026-11-01.");return;}
            if(!DateTime.TryParseExact(q["a"].ToString(),"yyyy-MM-dd",Inv,DateTimeStyles.None,out var ultimo)){await Web.Error(ctx,400,"Il valore di «a» deve essere un giorno nella forma aaaa-mm-gg, per esempio 2026-11-30.");return;}
            if(ultimo<primo){await Web.Error(ctx,400,"L'ultimo giorno non può venire prima del primo.");return;}
            if((ultimo-primo).TotalDays+1>ServizioAnalisi.MaxGiorni){await Web.Error(ctx,400,"Il periodo non può essere più lungo di "+ServizioAnalisi.MaxGiorni.ToString(Inv)+" giorni.");return;}
            if(primo<Inizio){await Web.Error(ctx,400,"Il primo giorno è troppo vecchio: l'archivio non contiene date prima del 01.01.2000.");return;}
            if(service.Fuso is null||archive is null){await Web.Error(ctx,500,NoZone);return;}
            // v0.4.40 (design 22.3, rule 5) · the report NEVER holds an invented sensor. Their report is another file, asked on purpose («finti=si»): clearly named, every
            // CSV with a name that starts with FINTO_ and a first line that says what it is.
            bool invented=q["finti"].ToString()=="si";
            var fi=invented?prova?.Attivi:null;
            if(invented&&fi is null){await Web.Error(ctx,404,"Non ci sono sensori finti attivi: non c'è nessun rapporto dei sensori finti.");return;}
            // v0.4.43 (design 25.2) · ONE snapshot for the whole zip: a new one (one «adesso», one cut of the archive) or the one given in «istantanea» (the text of the «# Istantanea» line
            // of another report: the page, the command and a file can be compared on the same snapshot). A text that is not one: 400; one of another archive: 409.
            var target=fi is null?archive:fi.Archivio;
            SwissFm.Collector.ArchivioDati.Istantanea? given=null;
            if(q.ContainsKey("istantanea"))
            {
                given=SwissFm.Collector.ArchivioDati.Istantanea.Analizza(q["istantanea"].ToString(),out var why);
                if(given is null){await Web.Error(ctx,400,why!);return;}
            }
            var cfgNow=fi is null?configuration():fi.Config;   // ONE configuration for the whole report: the snapshot, the files and the final check all use this one
            await Pesante(ctx,async ct=>
            {
                // v0.4.43 (cycle 2, N-5) · the registry of the models of this report (the one that serves the page; the invented sensors have their own): the fingerprint is the hash of the bytes it read
                var registry=(fi is null?service.Modelli:fi.Modelli)??new SwissFm.Collector.Modelli.RegistroModelli(cfgNow.ElencoModelli,null);
                // v0.4.43.1 (design 26.2) · the report is made by ProduzioneRapporto, the SAME function the command line uses: one snapshot (new or the given one), the same retry rule, the same refusals
                RapportoProdotto prod;
                try{prod=ProduzioneRapporto.Produci(cfgNow,target,"il file zip",primo,ultimo,service.Fuso,time,given,null,registry,2,ct);}
                catch(RifiutoRapportoException refusal){await Web.Error(ctx,refusal.Stato,refusal.Message);return;}
                catch(IstantaneaCambiataException ex){await Web.Error(ctx,409,ex.Message);return;}
                var snap=prod.Istantanea;
                var files=prod.File;
                if(fi is not null)files=files.Select(f=>("FINTO_"+f.Nome,"# "+SwissFm.Analisi.SensoriFinti.FraseRapporto+"\n"+f.Testo)).ToList();
                files=files.Append((fi is null?"istantanea.json":"FINTO_istantanea.json",prod.Identita.Json(fi is not null))).ToList();   // v0.4.43.1: the identity «istantanea v2»
                using var ms=new MemoryStream();
                using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true))
                    foreach(var (name,text) in files)
                    {
                        var entry=zip.CreateEntry(name,CompressionLevel.Optimal);
                        entry.LastWriteTime=new DateTimeOffset(snap.AdessoUtc);   // v0.4.43.1: the date of the entry is the instant of the snapshot, never the wall clock: one cause less of a different zip
                        using var w=entry.Open();
                        var bytes=new System.Text.UTF8Encoding(false).GetBytes(text);
                        w.Write(bytes,0,bytes.Length);
                    }
                ctx.Response.StatusCode=200;
                ctx.Response.ContentType="application/zip";
                ctx.Response.Headers["Content-Disposition"]="attachment; filename=\"rapporto-"+(fi is null?"":"SENSORI-FINTI-")+primo.ToString("yyyyMMdd",Inv)+"-"+ultimo.ToString("yyyyMMdd",Inv)+".zip\"";
                ctx.Response.Headers["Cache-Control"]="no-store";
                ctx.Response.Headers["X-Istantanea"]=snap.Testo;   // v0.4.43 · the snapshot, to ask for the same one again
                ctx.Response.ContentLength=ms.Length;
                ms.Position=0;
                await ms.CopyToAsync(ctx.Response.Body,ct);
            });
        }
        app.MapGet("/pagina/rapporto",Rapporto_);
        app.MapGet("/api/analisi/superamenti",Superamenti);
        app.MapGet("/api/analisi/riepilogo",Riepilogo);
        app.MapGet("/pagina/analisi/copertura",Copertura);
        app.MapGet("/pagina/analisi/superamenti",Superamenti);
        app.MapGet("/pagina/analisi/riepilogo",Riepilogo);
    }
}
