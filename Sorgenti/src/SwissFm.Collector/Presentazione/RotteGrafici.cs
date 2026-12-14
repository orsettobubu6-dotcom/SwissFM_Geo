using Microsoft.Data.Sqlite;
using SwissFm.Analisi;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Finti;
using SwissFm.Collector.Impostazioni;
using SwissFm.Collector.Modelli;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SwissFm.Collector.Presentazione;

/// <summary>
/// v0.4.40 (design 22.1, 22.2) · The view «Grafici»: one tile for each sensor, all on the same time axis, and the read routes the page asks every few seconds.
/// GET /pagina/grafici (twin /api/grafici, with the key): without «dopo» the first drawing (every tile, reduced by «riduzione v1»; a counter as steps of consumption per hour,
/// «gradini v1»; the hourly steps of the model where the sensor has one, «curva del modello v1»); with «dopo=cursor» only what arrived after that answer.
/// GET /pagina/grafici/dettaglio (twin /api/grafici/dettaglio): the enlarged tile of one sensor (statistics of the window, coverage, difference from the model).
/// Read only: nothing is written, no reading is changed. The rules are in the library (Tessera, Riduzione, Contatore, Copertura, ConfrontoModello, Freschezza): here they are called.
/// The invented sensors enter under /pagina always and under /api only with «finti=si» (design 22.3, rule 5).
/// </summary>
public static class RotteGrafici
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static readonly string[] ColonnePunti={"secondi_unix","valore_milli","qualita (0 valida, 1 da verificare)","inizio_tratto (0/1)"};
    private static readonly string[] ColonneGradini={"da_secondi_unix","a_secondi_unix","consumo_all_ora_milli"};
    private static readonly string[] ColonneModello={"ora_secondi_unix","valore_milli (null: il modello non ha un valore)"};
    private const string NotaModelloInsieme="Il modello di questo sensore riguarda più sensori insieme: il confronto è nella vista «Misurato e previsto».";

    private sealed record Fonte(Sensore Sensore,Archivio Archivio,Configurazione Config,RegistroModelli? Modelli);
    private sealed record Riga(long Id,DateTime Utc,long Milli,string Qualita);

    private static long Unix(DateTime t)=>(t.Ticks-DateTime.UnixEpoch.Ticks)/TimeSpan.TicksPerSecond;
    private static string Svizzero(long n)=>n.ToString("#,0",Inv).Replace(",","’");

    /// <summary>The seconds of a period code, or null («15m», «1h», «6h», «24h», «7g»).</summary>
    public static (string Codice,int Secondi,string Nome)? Periodo(string? code)
    {
        foreach(var p in Tessera.Periodi)if(p.Codice==code)return p;
        return null;
    }

    /// <summary>The signature of what the tiles are made of: when it changes the page draws everything again.</summary>
    private static string Firma(IEnumerable<Fonte> all)
    {
        var sb=new StringBuilder();
        foreach(var f in all)
        {
            var s=f.Sensore;
            sb.Append(s.Codice).Append('|').Append(s.Nome).Append('|').Append(s.Unita).Append('|').Append(s.Tipo).Append('|').Append(s.IntervalloAttesoSecondi.ToString(Inv)).Append('|')
                .Append(s.LimiteOrarioMinMilli?.ToString(Inv)).Append('|').Append(s.LimiteOrarioMaxMilli?.ToString(Inv))
                .Append("|z:").Append(s.Zona).Append("|p:").Append(s.Padre);   // v0.4.41 (design 23.4, 23.6): the zone groups the tiles, the tree gives the enlarged tile its line
            foreach(var t in s.ElencoSoglie)sb.Append('|').Append(t.Codice).Append(':').Append(t.Nome).Append(':').Append(t.Confronto).Append(':').Append(t.ValoreMilli.ToString(Inv));
            foreach(var m in f.Config.ElencoModelli.Where(m=>m.Sensori.Contains(s.Codice)))sb.Append("|m:").Append(m.Codice).Append(':').Append(m.Nome).Append(':').Append(m.Sensori.Count.ToString(Inv)).Append(':').Append(m.Formato);
            sb.Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    private static List<Riga> Leggi(SqliteConnection c,SqliteTransaction tx,string code,DateTime from,long afterId=0)
    {
        var rows=new List<Riga>();
        using var k=Archivio.Cmd(c,tx,"SELECT id,osservata_utc,valore_milli,qualita FROM letture WHERE codice=@p0 AND osservata_utc>=@p1 AND id>@p2 ORDER BY osservata_utc ASC",code,from.ToString(Archivio.Iso,Inv),afterId);
        using var r=k.ExecuteReader();
        while(r.Read())rows.Add(new Riga(r.GetInt64(0),RotteAnalisi.Istante(r.GetString(1))!.Value,r.GetInt64(2),r.GetString(3)));
        return rows;
    }
    private static QualitaLettura Q(string q)=>q switch{"VALID"=>QualitaLettura.Valida,"SUSPECT"=>QualitaLettura.DaVerificare,_=>QualitaLettura.Rifiutata};

    /// <summary>The latest reading and the freshness of a sensor («freschezza v1»: the rule is RiepilogoSensori.Fresco, as in «Adesso»).</summary>
    private static (object? Ultima,object Freschezza) Adesso(SqliteConnection c,SqliteTransaction tx,Archivio archive,Sensore s,DateTime now)
    {
        object? last=null;DateTime? lastAny=null,lastUsable=null;
        using(var k=Archivio.Cmd(c,tx,"SELECT osservata_utc,valore_milli,qualita,motivo FROM letture WHERE codice=@p0 ORDER BY osservata_utc DESC LIMIT 1",s.Codice))
        using(var r=k.ExecuteReader())if(r.Read()){last=new{osservata_utc=r.GetString(0),valore=Archivio.Decimale(r.GetInt64(1)),qualita=r.GetString(2),motivo=r.IsDBNull(3)?"":r.GetString(3)};lastAny=RotteAnalisi.Istante(r.GetString(0));}
        if(lastAny is not null)
            using(var k=Archivio.Cmd(c,tx,"SELECT osservata_utc FROM letture WHERE codice=@p0 AND qualita<>'REJECTED' ORDER BY osservata_utc DESC LIMIT 1",s.Codice))
            using(var r=k.ExecuteReader())if(r.Read())lastUsable=RotteAnalisi.Istante(r.GetString(0));
        var f=RiepilogoSensori.Fresco(lastAny,lastUsable,s.IntervalloAttesoSecondi,now);
        return (last,new{stato=f.Codice,parola=f.Parola,frase=f.Frase,metodo=Regole.MetodoFreschezza,gruppo=Freschezza.Gruppo(f.Stato)/* v0.4.41 (design 23.4) */});
    }

    /// <summary>The model whose ONLY sensor is this one (its curve can be drawn over the measures), or a note when the sensor is in a model with other sensors.</summary>
    private static (Modello? Modello,string? Nota) ModelloDi(Fonte f)
    {
        var mine=f.Config.ElencoModelli.Where(m=>m.Sensori.Contains(f.Sensore.Codice)).ToList();
        var alone=mine.FirstOrDefault(m=>m.Sensori.Count==1);
        return alone is not null?(alone,null):mine.Count>0?(null,NotaModelloInsieme):(null,null);
    }

    /// <summary>«curva del modello v1» for the answer: the hourly steps of the model that touch the window, in the unit of the tile (kWh per hour, kW or W).</summary>
    private static object? Curva(Fonte f,DateTime da,DateTime a,TimeZoneInfo? fuso)
    {
        var (m,note)=ModelloDi(f);
        if(m is null)return note is null?null:new{disegnata=false,nota=note};
        var (model,error)=f.Modelli is null?(null,"Il confronto non è disponibile."):f.Modelli.Ottieni(m);
        var head=new{codice=m.Codice,nome=m.Nome,formato=m.Formato,formato_frase=m.FraseFormato};
        if(model is null||(model.Legale&&fuso is null))return new{disegnata=false,nota=error??"Il modello non si può usare ora.",modello=head};
        decimal factor=f.Sensore.Unita=="W"?1000m:1m;
        var curve=Tessera.CurvaModello(h=>model.Valore(h,fuso),da,a,factor);
        return new{disegnata=true,nota=(string?)null,modello=head,metodo=Tessera.MetodoCurva,famiglia=Famiglie.Raffronto,etichetta_famiglia="raffronto",etichetta=Tessera.EtichettaModello,
            unita=f.Sensore.Contatore?f.Sensore.Unita+"/h":f.Sensore.Unita,
            curva=curve.Select(x=>new long?[]{Unix(x.OraUtc),x.Valore is decimal v?(long)Math.Round(v*1000m,0,MidpointRounding.AwayFromZero):null}).ToList()};
    }

    private static object Soglie(Sensore s)=>s.ElencoSoglie.Select(t=>new{codice=t.Codice,nome=t.Nome,confronto=t.Confronto,valore_milli=t.ValoreMilli,valore=Archivio.Decimale(t.ValoreMilli)}).ToList();

    /// <summary>One tile («tessera v1»). Returns the object for the answer and what the enlarged tile needs more (the valid readings of the window).</summary>
    private static Dictionary<string,object?> Tile(Fonte f,SqliteConnection c,SqliteTransaction tx,DateTime da,DateTime now,int max,TimeZoneInfo? fuso,out List<(DateTime Utc,long Milli)> valid)
    {
        var s=f.Sensore;
        long tolerance=(long)s.IntervalloAttesoSecondi*Regole.FattoreTolleranza;
        // a counter needs the reading before the window (the first «from» of its increments): 2·T earlier is enough, an older one would be a hole anyway
        var rows=Leggi(c,tx,s.Codice,s.Contatore?da.AddSeconds(-tolerance-1):da);
        var (last,fresh)=Adesso(c,tx,f.Archivio,s,now);
        long nValid=0,nSuspect=0,nRejected=0;
        valid=new();
        foreach(var r in rows)
        {
            if(r.Utc<da)continue;
            if(r.Qualita=="VALID"){nValid++;valid.Add((r.Utc,r.Milli));}else if(r.Qualita=="SUSPECT")nSuspect++;else nRejected++;
        }
        var tile=new Dictionary<string,object?>
        {
            ["codice"]=s.Codice,["nome"]=s.Nome,["finto"]=s.Finto,["zona"]=s.Zona,["unita"]=s.Unita,["tipo"]=s.Tipo,["intervallo_atteso_secondi"]=s.IntervalloAttesoSecondi,
            ["ultima"]=last,["freschezza"]=fresh,["soglie"]=Soglie(s),
            ["conteggi"]=new{valide=nValid,da_verificare=nSuspect,rifiutate=nRejected}
        };
        if(s.Contatore)
        {
            var g=Tessera.Gradini(rows.Select(r=>new Lettura(r.Utc,r.Milli,Q(r.Qualita))).ToList(),s.IntervalloAttesoSecondi,s.LimitiOrari,da,now,max);
            tile["disegno"]="gradini";tile["unita_disegno"]=s.Unita+"/h";
            tile["gradini"]=g.Gradini.Select(x=>new[]{Unix(x.DaUtc),Unix(x.AUtc),x.MilliAllOra}).ToList();
            tile["riduzione"]=new{metodo=g.Metodo,ridotto=g.Ridotto,punti_mostrati=g.Gradini.Count,punti_totali=g.GradiniTotali,massimo=max,
                frase=g.Ridotto?"Grafico ridotto a "+Svizzero(g.Gradini.Count)+" punti su "+Svizzero(g.GradiniTotali)+": ogni gradino è il consumo medio di più aumenti consecutivi; tutte le letture sono nell'archivio.":null};
            tile["non_disegnati"]=new{su_un_buco=g.SuBuco,cali=g.Cali,fuori_limite=g.FuoriLimite,dopo_un_calo=g.DopoCalo};
        }
        else
        {
            var usable=rows.Where(r=>r.Qualita!="REJECTED").ToList();
            var reduced=Riduzione.PerTratti(usable.Select(r=>(r.Utc.Ticks,r.Milli)).ToList(),max,tolerance*TimeSpan.TicksPerSecond);
            var starts=new HashSet<int>(reduced.InizioTratto);
            var points=reduced.Indici.Select(i=>new[]{Unix(usable[i].Utc),usable[i].Milli,usable[i].Qualita=="VALID"?0L:1L,starts.Contains(i)?1L:0L}).ToList();
            tile["disegno"]="linea";tile["unita_disegno"]=s.Unita;
            tile["punti"]=points;
            tile["riduzione"]=new{metodo=reduced.Metodo,ridotto=reduced.Ridotto,punti_mostrati=points.Count,punti_totali=reduced.PuntiTotali,massimo=max,tratti=reduced.Tratti,
                frase=reduced.Ridotto?"Grafico ridotto a "+Svizzero(points.Count)+" punti su "+Svizzero(reduced.PuntiTotali)+": restano il primo, l'ultimo e i picchi; tutte le letture sono nell'archivio.":null};
        }
        tile["modello"]=Curva(f,da,now,fuso);
        return tile;
    }

    private sealed record Cursore(string Reale,long RealeMax,string Prova,long ProvaMax,string Firma,string Periodo)
    {
        public override string ToString()=>string.Join('~',"c1",Reale,RealeMax.ToString(Inv),Prova,ProvaMax.ToString(Inv),Firma,Periodo);
        public static Cursore? Leggi(string? text)
        {
            var p=(text??"").Split('~');
            if(p.Length!=7||p[0]!="c1"||!long.TryParse(p[2],NumberStyles.None,Inv,out long a)||!long.TryParse(p[4],NumberStyles.None,Inv,out long b))return null;
            return new Cursore(p[1],a,p[3],b,p[5],p[6]);
        }
    }

    public static void Configure(WebApplication app,ConfigurazioneViva viva,Archivio archive,SensoriDiProva prova,Func<DateTime> now,TimeZoneInfo? fuso)
    {
        List<Fonte> Fonti(HttpContext ctx,out FintiAttivi? finti)
        {
            var config=viva.Corrente;
            var list=config.Sensori.Select(s=>new Fonte(s,archive,config,viva.Modelli)).ToList();
            finti=Web.ConFinti(ctx)?prova.Attivi:null;
            if(finti is { } f)list.AddRange(f.Config.Sensori.Select(s=>new Fonte(s,f.Archivio,f.Config,f.Modelli)));
            return list;
        }
        object StatoProva()=>Web.StatoProva(prova);

        async Task Grafici(HttpContext ctx)
        {
            var q=ctx.Request.Query;
            var period=Periodo(q.ContainsKey("periodo")?q["periodo"].ToString():Tessera.PeriodoPredefinito);
            if(period is null){await Web.Error(ctx,400,"Il valore di «periodo» deve essere uno fra 15m, 1h, 6h, 24h e 7g.");return;}
            int max=Tessera.PuntiPredefiniti;
            if(q.ContainsKey("punti")&&(!int.TryParse(q["punti"],NumberStyles.None,Inv,out max)||max<Tessera.PuntiMinimi||max>Tessera.PuntiMassimi))
            {await Web.Error(ctx,400,"Il numero di punti deve essere un intero da "+Tessera.PuntiMinimi.ToString(Inv)+" a "+Tessera.PuntiMassimi.ToString(Inv)+".");return;}
            var adesso=now();var da=adesso.AddSeconds(-period.Value.Secondi);
            var sources=Fonti(ctx,out var finti);
            string firma=Firma(sources);
            // one read transaction for each archive: the cursor and the tiles see the same readings
            using var cr=archive.Lettura();using var txr=cr.BeginTransaction();
            SqliteConnection? cp=null;SqliteTransaction? txp=null;
            try
            {
                if(finti is not null){cp=finti.Archivio.Lettura();txp=cp.BeginTransaction();}
                long Max(SqliteConnection c,SqliteTransaction tx){using var k=Archivio.Cmd(c,tx,"SELECT COALESCE(MAX(id),0) FROM letture");return Convert.ToInt64(k.ExecuteScalar(),Inv);}
                var cursor=new Cursore(archive.Identificativo,Max(cr,txr),finti?.Archivio.Identificativo??"0",cp is null?0:Max(cp,txp!),firma,period.Value.Codice);
                var head=new Dictionary<string,object?>
                {
                    ["versione"]=Program.Versione,["metodo"]=Tessera.Metodo,["periodo"]=period.Value.Codice,["periodo_nome"]=period.Value.Nome,
                    ["da_utc"]=RispostaAnalisi.Istante(da),["a_utc"]=RispostaAnalisi.Istante(adesso),["da_secondi"]=Unix(da),["a_secondi"]=Unix(adesso),
                    ["ogni_secondi"]=Tessera.OgniSecondi,["cursore"]=cursor.ToString(),["firma"]=firma,["sensori_di_prova"]=StatoProva()
                };
                if(finti is not null)head["dati_inventati"]=SensoriFinti.FraseBanner;
                if(!q.ContainsKey("dopo"))
                {
                    head["colonne_punti"]=ColonnePunti;head["colonne_gradini"]=ColonneGradini;head["colonne_modello"]=ColonneModello;
                    var tiles=new List<object>();
                    foreach(var f in sources)
                    {
                        ctx.RequestAborted.ThrowIfCancellationRequested();
                        bool inv=f.Sensore.Finto;
                        tiles.Add(Tile(f,inv?cp!:cr,inv?txp!:txr,da,adesso,max,fuso,out _));
                    }
                    head["ricarica"]=false;head["tessere"]=tiles;
                    await Web.Write(ctx,200,head);
                    return;
                }
                // ---- the update: only what arrived after the cursor ----
                var old=Cursore.Leggi(q["dopo"].ToString());
                if(old is null||old.Reale!=cursor.Reale||old.Prova!=cursor.Prova||old.Firma!=firma||old.Periodo!=cursor.Periodo||old.RealeMax>cursor.RealeMax||old.ProvaMax>cursor.ProvaMax)
                {head["ricarica"]=true;head["tessere"]=Array.Empty<object>();await Web.Write(ctx,200,head);return;}
                var updates=new List<object>();bool reload=false;
                foreach(var f in sources)
                {
                    var s=f.Sensore;bool inv=s.Finto;
                    var c=inv?cp!:cr;var tx=inv?txp!:txr;long after=inv?old.ProvaMax:old.RealeMax;
                    var (last,fresh)=Adesso(c,tx,f.Archivio,s,adesso);
                    var u=new Dictionary<string,object?>{["codice"]=s.Codice,["ultima"]=last,["freschezza"]=fresh};
                    var fresh_rows=Leggi(c,tx,s.Codice,da,after);
                    if(fresh_rows.Count>0)
                    {
                        // the newest reading the page already has: a reading that arrived late with an older instant changes the drawing in the middle, so everything is drawn again
                        DateTime? before=null,beforeUsable=null;
                        using(var k=Archivio.Cmd(c,tx,"SELECT MAX(osservata_utc) FROM letture WHERE codice=@p0 AND id<=@p1",s.Codice,after)){if(k.ExecuteScalar() is string t)before=RotteAnalisi.Istante(t);}
                        if(before is DateTime b&&fresh_rows[0].Utc<=b){reload=true;break;}
                        long tolerance=(long)s.IntervalloAttesoSecondi*Regole.FattoreTolleranza;
                        u["conteggi_nuovi"]=new{valide=fresh_rows.Count(r=>r.Qualita=="VALID"),da_verificare=fresh_rows.Count(r=>r.Qualita=="SUSPECT"),rifiutate=fresh_rows.Count(r=>r.Qualita=="REJECTED")};
                        if(s.Contatore)
                        {
                            var from=fresh_rows[0].Utc.AddSeconds(-tolerance-1);
                            var around=Leggi(c,tx,s.Codice,from);
                            var g=Tessera.Gradini(around.Select(r=>new Lettura(r.Utc,r.Milli,Q(r.Qualita))).ToList(),s.IntervalloAttesoSecondi,s.LimitiOrari,from,adesso,int.MaxValue);
                            u["gradini_nuovi"]=g.Gradini.Where(x=>x.AUtc>=fresh_rows[0].Utc).Select(x=>new[]{Unix(x.DaUtc),Unix(x.AUtc),x.MilliAllOra}).ToList();
                        }
                        else
                        {
                            using(var k=Archivio.Cmd(c,tx,"SELECT MAX(osservata_utc) FROM letture WHERE codice=@p0 AND id<=@p1 AND qualita<>'REJECTED'",s.Codice,after)){if(k.ExecuteScalar() is string t)beforeUsable=RotteAnalisi.Istante(t);}
                            var pts=new List<long[]>();DateTime? prev=beforeUsable;
                            foreach(var r in fresh_rows)
                            {
                                if(r.Qualita=="REJECTED")continue;
                                bool start=prev is null||(r.Utc-prev.Value).TotalSeconds>tolerance;
                                pts.Add(new[]{Unix(r.Utc),r.Milli,r.Qualita=="VALID"?0L:1L,start?1L:0L});
                                prev=r.Utc;
                            }
                            u["punti_nuovi"]=pts;
                        }
                    }
                    updates.Add(u);
                }
                if(reload){head["ricarica"]=true;head["tessere"]=Array.Empty<object>();await Web.Write(ctx,200,head);return;}
                head["ricarica"]=false;head["tessere"]=updates;
                await Web.Write(ctx,200,head);
            }
            finally{txp?.Dispose();cp?.Dispose();}
        }

        async Task Dettaglio(HttpContext ctx)
        {
            var q=ctx.Request.Query;
            string code=q["codice"].ToString();
            if(code.Length==0){await Web.Error(ctx,400,"Manca il parametro «codice»: scrivere il codice del sensore.");return;}
            var period=Periodo(q.ContainsKey("periodo")?q["periodo"].ToString():Tessera.PeriodoPredefinito);
            if(period is null){await Web.Error(ctx,400,"Il valore di «periodo» deve essere uno fra 15m, 1h, 6h, 24h e 7g.");return;}
            var f=Fonti(ctx,out _).FirstOrDefault(x=>x.Sensore.Codice==code);
            if(f is null){await Web.Error(ctx,404,"Sensore non trovato: controllare il codice.");return;}
            var s=f.Sensore;
            var adesso=now();var da=adesso.AddSeconds(-period.Value.Secondi);
            Dictionary<string,object?> tile;List<(DateTime Utc,long Milli)> valid;
            using(var c=f.Archivio.Lettura())using(var tx=c.BeginTransaction())tile=Tile(f,c,tx,da,adesso,Tessera.PuntiMassimi,fuso,out valid);
            var st=Tessera.Statistiche(valid,da,adesso);
            var service=new ServizioAnalisi(f.Archivio,f.Modelli,fuso);
            var cov=service.Analizza(s,da,adesso,adesso,"",ctx.RequestAborted).Copertura;
            object? difference=null;
            var (m,_)=ModelloDi(f);
            if(m is not null&&fuso is not null)
            {
                var (r,error)=service.Confronta(m,f.Config,da,adesso,adesso,ctx.RequestAborted);
                difference=r is null?RispostaAnalisi.ConfrontoNonDisponibile(m,da,adesso,error??"Il confronto non è disponibile."):RispostaAnalisi.Confronto(m,r);
            }
            var body=new Dictionary<string,object?>
            {
                ["versione"]=Program.Versione,["metodo"]=Tessera.Metodo,["periodo"]=period.Value.Codice,["periodo_nome"]=period.Value.Nome,
                ["da_utc"]=RispostaAnalisi.Istante(da),["a_utc"]=RispostaAnalisi.Istante(adesso),["da_secondi"]=Unix(da),["a_secondi"]=Unix(adesso),
                ["colonne_punti"]=ColonnePunti,["colonne_gradini"]=ColonneGradini,["colonne_modello"]=ColonneModello,
                ["tessera"]=tile,
                ["statistiche"]=new{famiglia=Famiglie.DatiCerti,etichetta="dati certi",metodo=Regole.MetodoMinMediaMax,letture_valide=st.Letture,
                    minimo=st.MinMilli is long mn?Archivio.Decimale(mn):null,media=st.Media?.ToString(Inv),massimo=st.MaxMilli is long mx?Archivio.Decimale(mx):null,
                    nota=s.Contatore?"Per un contatore sono i valori dell'indice; il consumo è nei gradini e nei totali.":null},
                ["copertura"]=RispostaAnalisi.Copertura(cov,false),
                ["confronto"]=difference,
                // v0.4.41 (design 23.6) · for a main counter: the rest of the last whole day («bilancio v1»), or its sentence; null for any other sensor
                ["bilancio"]=Collegare.RestoPerTessera(service,f.Config.Sensori,s,adesso,ctx.RequestAborted)
            };
            if(s.Finto)body["dati_inventati"]=SensoriFinti.FraseBanner;
            await Web.Write(ctx,200,body);
        }
        app.MapGet("/pagina/grafici",Grafici);
        app.MapGet("/api/grafici",Grafici);
        app.MapGet("/pagina/grafici/dettaglio",Dettaglio);
        app.MapGet("/api/grafici/dettaglio",Dettaglio);
    }
}
