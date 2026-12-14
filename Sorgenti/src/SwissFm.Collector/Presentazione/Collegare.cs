using SwissFm.Analisi;
using SwissFm.Collector.ArchivioDati;
using System.Globalization;

namespace SwissFm.Collector.Presentazione;

/// <summary>v0.4.41 (design 23.2) · The balance of one main counter for whole calendar periods: with the valid readings («dati certi») and with all of them («raffronto»).</summary>
public sealed record BilancioSensore(Sensore Principale,IReadOnlyList<Sensore> Figli,PassoPeriodo Passo,RisultatoBilancio Valide,RisultatoBilancio Tutte);
/// <summary>v0.4.41 (design 23.3) · The comparison of a power sensor with the energy counter of the same circuit.</summary>
public sealed record CoerenzaSensori(Sensore Potenza,Sensore Contatore,PassoPeriodo Passo,RisultatoCoerenza Risultato);

/// <summary>
/// v0.4.41 (design 23.2, 23.3, 23.6) · Layer «Presentazione» of the links between sensors: reads the archive through <see cref="ServizioAnalisi"/>, calls the library
/// («bilancio v1», «coerenza v1», «albero v1») and writes the answers and the rows of the report. It decides nothing: the rules, the tolerances and the sentences of the
/// findings are in the library. Computed when read, never stored.
/// </summary>
public static class Collegare
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public const string RegolaBilancio="Bilancio: consumo certo del contatore principale meno la somma dei suoi sottocontatori diretti = resto (non attribuito), con la sua quota del principale. "
        +"Se il principale o anche un solo sottocontatore non è calcolabile nel periodo, il bilancio è «non calcolabile» e la colonna «causa» dice quale: il resto non si calcola mai da dati parziali "
        +"e un totale mancante non vale mai zero. Un resto negativo oltre la tolleranza (0.5 unità più il 2 % del principale) è il rilievo SOTTOCONTATORI_SUPERANO e resta scritto negativo. "
        +"Ogni contatore è calcolabile con la sua regola (totali v1): la colonna «copertura_minima_pct» dice la copertura più bassa fra i contatori della riga.";
    public const string RegolaCoerenza="Coerenza: energia dalla potenza (letture valide; fra due letture distanti al più il doppio dell'intervallo atteso vale la prima; un buco non si attraversa) "
        +"contro il consumo certo del contatore dello stesso circuito nello stesso periodo. Esito: coerenti entro la tolleranza scritta nella riga, da controllare oltre, non calcolabile "
        +"se la potenza copre meno del 50 % del periodo o il contatore non è calcolabile. È un rilievo: non cambia la qualità di nessuna lettura.";

    private static string D(long milli)=>Archivio.Decimale(milli);
    private static string? M(long? milli)=>milli is long m?Archivio.Decimale(m):null;
    private static string Pct(decimal p)=>p.ToString("0.0",Inv);
    private static string Istante(DateTime t)=>RispostaAnalisi.Istante(t);

    /// <summary>The direct sub-counters of a counter, in the order of the configuration.</summary>
    public static IReadOnlyList<Sensore> Figli(IReadOnlyList<Sensore> sensors,Sensore parent)=>sensors.Where(x=>x.Contatore&&x.Padre==parent.Codice).ToList();
    /// <summary>The power sensors that have an associated counter, with it.</summary>
    public static IReadOnlyList<(Sensore Potenza,Sensore Contatore)> Coppie(IReadOnlyList<Sensore> sensors)
        =>sensors.Where(x=>x.ContatoreAssociato is not null).Select(x=>(x,sensors.FirstOrDefault(c=>c.Codice==x.ContatoreAssociato))).Where(x=>x.Item2 is not null).Select(x=>(x.x,x.Item2!)).ToList();

    public static BilancioSensore Bilancio(ServizioAnalisi service,IReadOnlyList<Sensore> sensors,Sensore parent,DateTime da,DateTime a,DateTime adesso,PassoPeriodo passo,CancellationToken ct=default)
    {
        var kids=Figli(sensors,parent);
        var main=service.Totali(parent,da,a,adesso,passo,ct);
        var each=kids.Select(k=>(Sensore:k,Totali:service.Totali(k,da,a,adesso,passo,ct))).ToList();
        return new BilancioSensore(parent,kids,passo,
            SwissFm.Analisi.Bilancio.Calcola(parent.Codice,main.Valide!,each.Select(x=>(x.Sensore.Codice,x.Totali.Valide!)).ToList(),parent.RestoMassimoPct,service.Fuso),
            SwissFm.Analisi.Bilancio.Calcola(parent.Codice,main.Tutte!,each.Select(x=>(x.Sensore.Codice,x.Totali.Tutte!)).ToList(),parent.RestoMassimoPct,service.Fuso));
    }

    public static CoerenzaSensori Coerenza(ServizioAnalisi service,Sensore power,Sensore meter,DateTime da,DateTime a,DateTime adesso,PassoPeriodo passo,CancellationToken ct=default)
    {
        var totals=service.Totali(meter,da,a,adesso,passo,ct);
        var readings=totals.Periodi.Count==0?new List<Lettura>():service.Letture(power.Codice,totals.Periodi[0].DaUtc,totals.Periodi[^1].AUtc,adesso,ct);
        return new CoerenzaSensori(power,meter,passo,SwissFm.Analisi.Coerenza.Calcola(readings,power.Unita=="W",power.IntervalloAttesoSecondi,totals.Valide!,meter.IntervalloAttesoSecondi,totals.Periodi,adesso,service.Fuso));
    }

    /// <summary>The last WHOLE calendar day before now, in the Swiss zone: [midnight of yesterday, midnight of today).</summary>
    public static (DateTime DaUtc,DateTime AUtc) UltimoGiornoIntero(DateTime adesso,TimeZoneInfo fuso)
    {
        var today=TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(adesso,DateTimeKind.Utc),fuso).Date;
        return (Periodi.MezzanotteUtc(today.AddDays(-1),fuso),Periodi.MezzanotteUtc(today,fuso));
    }

    // ---------------- the sentences of one row of a balance (the words are the library's; the numbers are written here once, for the page and for the report) ----------------
    private static List<object> Rilievi(BilancioPeriodo p)
    {
        var list=new List<object>();
        if(p.SuperanoIlPrincipale)list.Add(new{codice="SOTTOCONTATORI_SUPERANO",frase=SwissFm.Analisi.Bilancio.FraseSuperano});
        if(p.RestoAlto)list.Add(new{codice="RESTO_ALTO",frase=SwissFm.Analisi.Bilancio.FraseRestoAlto});
        return list;
    }
    private static string CodiciRilievi(BilancioPeriodo p)=>string.Join(" ",new[]{p.SuperanoIlPrincipale?"SOTTOCONTATORI_SUPERANO":null,p.RestoAlto?"RESTO_ALTO":null}.Where(x=>x is not null));
    public static List<string> Note(BilancioPeriodo p,Func<string,string> nome)
    {
        var notes=new List<string>();
        if(p.EntroTolleranza)notes.Add(SwissFm.Analisi.Bilancio.FraseEntroTolleranza);
        if(p.Calcolabile&&p.CoperturaIncompleta&&p.CoperturaMinimaPct is decimal low)notes.Add("Copertura più bassa "+Pct(low)+" % («"+nome(p.CoperturaMinimaDi!)+"»): "+SwissFm.Analisi.Bilancio.FraseCopertura+".");
        int cross=p.Principale.ACavallo+p.Figli.Sum(v=>v.ACavallo),excluded=p.Principale.Esclusi+p.Figli.Sum(v=>v.Esclusi);
        if(cross>0)notes.Add((cross==1?"1 aumento a cavallo di un buco e del confine del periodo non è":cross.ToString(Inv)+" aumenti a cavallo di un buco e del confine del periodo non sono")+" in questi totali.");
        if(excluded>0)notes.Add((excluded==1?"1 aumento escluso o calo":excluded.ToString(Inv)+" aumenti esclusi o cali")+" fra i contatori di questo periodo (vedi i totali di ciascuno).");
        return notes;
    }
    /// <summary>«main»: the consumption of the main counter when the balance is computable (the share of a sub-counter is written only then); null otherwise and for the main counter itself.</summary>
    private static object Voce(VoceBilancio v,Func<string,string> nome,long? main=null)=>new{codice=v.Codice,nome=nome(v.Codice),calcolabile=v.Calcolabile,parziale=v.Parziale,totale=M(v.TotaleMilli),
        totale_parziale=v.Parziale?D(v.TrovatoMilli):null,quota_pct=main is long m&&v.TotaleMilli is long t?SwissFm.Analisi.Bilancio.Quota(t,m):null,
        copertura_pct=v.CoperturaPct,motivo=v.Motivo,a_cavallo=v.ACavallo,aumenti_esclusi=v.Esclusi};
    public static object Periodo(BilancioPeriodo p,Func<string,string> nome)=>new{periodo=p.Periodo,da_utc=Istante(p.DaUtc),a_utc=Istante(p.AUtc),calcolabile=p.Calcolabile,motivo=p.Motivo,
        cause=p.Cause.Select(c=>new{codice=c,nome=nome(c)}).ToList(),principale=Voce(p.Principale,nome),sottocontatori=p.Figli.Select(v=>Voce(v,nome,p.Calcolabile?p.Principale.TotaleMilli:null)).ToList(),
        somma_sottocontatori=M(p.SommaFigliMilli),resto=M(p.RestoMilli),quota_pct=p.QuotaPct,tolleranza=M(p.TolleranzaMilli),rilievi=Rilievi(p),note=Note(p,nome),
        copertura_minima_pct=p.CoperturaMinimaPct,copertura_minima_di=p.CoperturaMinimaDi};

    private static Func<string,string> Nomi(BilancioSensore x)
    {
        var names=x.Figli.Append(x.Principale).ToDictionary(s=>s.Codice,s=>s.Nome,StringComparer.Ordinal);
        return code=>names.TryGetValue(code,out var n)?n:code;
    }
    private static object Chi(Sensore s)=>new{codice=s.Codice,nome=s.Nome,unita=s.Unita,finto=s.Finto,intervallo_atteso_secondi=s.IntervalloAttesoSecondi};

    /// <summary>The balance of one main counter: «dati certi» and, next to it and labelled, the twin with all the readings («raffronto»).</summary>
    public static object RispostaBilancio(BilancioSensore x,string fuso)
    {
        var nome=Nomi(x);var s=x.Principale;
        return new{
            famiglia=Famiglie.DatiCerti,etichetta="dati certi",metodo=x.Valide.Metodo,metodo_totali=Regole.MetodoTotali,metodo_albero=Albero.Metodo,codice=s.Codice,nome=s.Nome,unita=s.Unita,finto=s.Finto,
            passo=x.Passo==PassoPeriodo.Mese?"mese":"giorno",fuso,principale=Chi(s),sottocontatori=x.Figli.Select(Chi).ToList(),
            resto_massimo_percento=s.RestoMassimoPct,
            tolleranza=new{assoluta=D(SwissFm.Analisi.Bilancio.TolleranzaAssolutaMilli),percento=SwissFm.Analisi.Bilancio.TolleranzaPercento,copertura_minima_pct=Regole.CoperturaMinimaPct,copertura_buona_pct=Regole.CoperturaBuonaPct},
            periodi=x.Valide.Periodi.Select(p=>Periodo(p,nome)).ToList(),
            raffronto=new{
                famiglia=Famiglie.Raffronto,metodo=Regole.MetodoRaffronto,etichette=new{solo_valide="solo valide",tutte="tutte le letture",effetto="effetto delle escluse"},
                periodi=x.Valide.Periodi.Zip(x.Tutte.Periodi,(a,b)=>new{periodo=a.Periodo,
                    solo_valide=new{calcolabile=a.Calcolabile,resto=M(a.RestoMilli),quota_pct=a.QuotaPct},
                    tutte=new{calcolabile=b.Calcolabile,resto=M(b.RestoMilli),quota_pct=b.QuotaPct,cause=b.Cause,rilievi=Rilievi(b)},
                    effetto=new{calcolabile=a.Calcolabile&&b.Calcolabile,motivo=a.Calcolabile&&b.Calcolabile?null:Raffronto.FrasePrudenza,resto=M(Raffronto.EffettoMilli(a.RestoMilli,b.RestoMilli))}}).ToList()}};
    }

    private static object PeriodoCoerenza(CoerenzaPeriodo p)=>new{periodo=p.Periodo,da_utc=Istante(p.DaUtc),a_utc=Istante(p.AUtc),esito=SwissFm.Analisi.Coerenza.Codice(p.Esito),parola=SwissFm.Analisi.Coerenza.Parola(p.Esito),
        motivo=p.Motivo,energia_potenza=M(p.PotenzaMilli),energia_potenza_parziale=p.PotenzaMilli is null&&p.TempoIntegratoSecondi>0?D(p.PotenzaTrovataMilli):null,energia_contatore=M(p.ContatoreMilli),
        differenza=M(p.DifferenzaMilli),differenza_pct=p.DifferenzaPct,copertura_potenza_pct=p.CoperturaPotenzaPct,tempo_integrato_secondi=p.TempoIntegratoSecondi,tempo_periodo_secondi=p.TempoPeriodoSecondi,
        buchi=p.Buchi,copertura_contatore_pct=p.CoperturaContatorePct,tolleranza_pct=p.TolleranzaPct,tolleranza=M(p.TolleranzaMilli)};

    public static object RispostaCoerenza(CoerenzaSensori x,string fuso)=>new{
        famiglia=Famiglie.Raffronto,etichetta="raffronto",metodo=x.Risultato.Metodo,metodo_totali=Regole.MetodoTotali,potenza=Chi(x.Potenza),contatore=Chi(x.Contatore),finto=x.Potenza.Finto,
        passo=x.Passo==PassoPeriodo.Mese?"mese":"giorno",fuso,
        regola=new{strumenti_pct=SwissFm.Analisi.Coerenza.StrumentiPct,fattore_forma=SwissFm.Analisi.Coerenza.FattoreForma,soglia_assoluta_kwh=D(SwissFm.Analisi.Coerenza.SogliaAssolutaMilli),
            copertura_minima_pct=Regole.CoperturaMinimaPct,tolleranza_letture=Regole.FattoreTolleranza},
        @base=new{letture_valide_potenza=x.Risultato.LettureValidePotenza},
        periodi=x.Risultato.Periodi.Select(PeriodoCoerenza).ToList()};

    /// <summary>
    /// The trees and the pairs of ONE configuration (the real one, or the invented one): every counter of a tree in display order with its level; for a counter that has
    /// sub-counters the balance of the last whole day (valid readings). «service» null: the structure only.
    /// </summary>
    public static (List<object> Nodi,List<object> Coppie) Struttura(IReadOnlyList<Sensore> sensors,ServizioAnalisi? service,DateTime adesso,CancellationToken ct=default)
    {
        var parents=Collegamenti.Padri(sensors);
        var by=sensors.ToDictionary(s=>s.Codice,s=>s,StringComparer.Ordinal);
        var nodes=new List<object>();
        (DateTime DaUtc,DateTime AUtc)? day=service?.Fuso is { } zone?UltimoGiornoIntero(adesso,zone):null;
        foreach(var n in Albero.Ordina(parents,sensors.Select(s=>s.Codice).ToList()))
        {
            var s=by[n.Codice];
            object? balance=null;
            if(n.Figli>0&&service is not null&&day is { } d)
            {
                var b=Bilancio(service,sensors,s,d.DaUtc,d.AUtc,adesso,PassoPeriodo.Giorno,ct);
                if(b.Valide.Periodi.Count>0)balance=Periodo(b.Valide.Periodi[0],Nomi(b));
            }
            nodes.Add(new{codice=s.Codice,nome=s.Nome,unita=s.Unita,finto=s.Finto,zona=s.Zona,livello=n.Livello,padre=n.Padre,sottocontatori=n.Figli,resto_massimo_percento=s.RestoMassimoPct,bilancio=balance});
        }
        var pairs=Coppie(sensors).Select(x=>(object)new{potenza=Chi(x.Potenza),contatore=Chi(x.Contatore),finto=x.Potenza.Finto}).ToList();
        return (nodes,pairs);
    }
    public static object RispostaAlbero(List<object> nodes,List<object> pairs,DateTime adesso,TimeZoneInfo? fuso)
    {
        (DateTime DaUtc,DateTime AUtc)? day=fuso is null?null:UltimoGiornoIntero(adesso,fuso);
        return new{metodo=Albero.Metodo,metodo_bilancio=SwissFm.Analisi.Bilancio.Metodo,metodo_coerenza=SwissFm.Analisi.Coerenza.Metodo,famiglia=Famiglie.DatiCerti,etichetta="dati certi",livelli_massimi=Albero.ProfonditaMassima,
            ultimo_giorno_intero=day is { } d?new{da_utc=Istante(d.DaUtc),a_utc=Istante(d.AUtc),periodo=TimeZoneInfo.ConvertTimeFromUtc(d.DaUtc,fuso!).ToString("yyyy-MM-dd",Inv)}:null,
            contatori=nodes,coppie=pairs};
    }

    /// <summary>What the enlarged tile of a main counter says: the rest of the last whole day, or its sentence (design 23.6). Null for a counter without sub-counters.</summary>
    public static object? RestoPerTessera(ServizioAnalisi service,IReadOnlyList<Sensore> sensors,Sensore s,DateTime adesso,CancellationToken ct=default)
    {
        if(!s.Contatore||service.Fuso is not { } zone||Figli(sensors,s).Count==0)return null;
        var d=UltimoGiornoIntero(adesso,zone);
        return ConGuardia(s.Unita,TimeZoneInfo.ConvertTimeFromUtc(d.DaUtc,zone).ToString("yyyy-MM-dd",Inv),()=>
        {
            var b=Bilancio(service,sensors,s,d.DaUtc,d.AUtc,adesso,PassoPeriodo.Giorno,ct);
            if(b.Valide.Periodi.Count==0)return null;
            return new{famiglia=Famiglie.DatiCerti,etichetta="dati certi",metodo=b.Valide.Metodo,unita=s.Unita,giorno=Periodo(b.Valide.Periodi[0],Nomi(b))};
        });
    }
    /// <summary>
    /// v0.4.41 (design 23.10, point 7) · The guard of the heavy analysis for the enlarged tile: an archive too large for one analysis gives the plain sentence of the tile, never an
    /// error of the program (a 500). Any other error is not hidden. PURE seam: «calcolo» is whatever computes the rest.
    /// </summary>
    public static object? ConGuardia(string unita,string periodo,Func<object?> calcolo)
    {
        try{return calcolo();}
        catch(TroppeLettureException)
        {
            return new{famiglia=Famiglie.DatiCerti,etichetta="dati certi",metodo=SwissFm.Analisi.Bilancio.Metodo,unita,
                giorno=(object)new{periodo,calcolabile=false,motivo=FraseTroppeLetture,rilievi=Array.Empty<object>()}};
        }
    }
    /// <summary>The sentence of the enlarged tile when the last whole day holds more readings than one analysis may load.</summary>
    public static readonly string FraseTroppeLetture="Il giorno contiene troppe letture: un'analisi ne può usare al massimo "+RotteAnalisi.Swiss(Archivio.MaxLettureAnalisi)+" per contatore. Il bilancio non si calcola.";

    // ---------------- the report: three more files, only when the configuration has links (design 23.6) ----------------
    private static string Riga(params string?[] cells)=>string.Join(";",cells.Select(Rapporto.CellaSicura));
    private static string Nc(string? v)=>v??Rapporto.NonCalcolabile;
    private static string PctO(decimal? p)=>p is decimal d?Pct(d):Rapporto.NonCalcolabile;

    /// <summary>Appends the rows of bilancio.csv and bilancio_raffronto.csv for every main counter, and of coerenza.csv for every pair: the days of the period and the whole months it touches.</summary>
    public static void RigheRapporto(ServizioAnalisi service,IReadOnlyList<Sensore> sensors,DateTime da,DateTime a,DateTime adesso,List<string> bil,List<string> bra,List<string> coe,CancellationToken ct)
    {
        bil.Add(Riga("principale","nome","unita","passo","periodo","riga","codice","nome_voce","stato","consumo","quota_del_principale_pct","copertura_pct","tolleranza","rilievi","causa","copertura_minima_pct","nota"));
        bra.Add(Riga("principale","nome","unita","passo","periodo","misura","solo_valide","tutte_le_letture","effetto_delle_escluse"));
        coe.Add(Riga("potenza","nome_potenza","contatore","nome_contatore","passo","periodo","esito","energia_dalla_potenza_kwh","energia_dal_contatore_kwh","differenza_kwh","differenza_pct","copertura_potenza_pct","tolleranza_pct","tolleranza_kwh","buchi_potenza","nota"));
        var parents=Collegamenti.Padri(sensors);
        var by=sensors.ToDictionary(s=>s.Codice,s=>s,StringComparer.Ordinal);
        foreach(var n in Albero.Ordina(parents,sensors.Select(s=>s.Codice).ToList()).Where(n=>n.Figli>0))
        {
            var s=by[n.Codice];
            foreach(var step in new[]{PassoPeriodo.Giorno,PassoPeriodo.Mese})
            {
                string stepName=step==PassoPeriodo.Mese?"mese":"giorno";
                var x=Bilancio(service,sensors,s,da,a,adesso,step,ct);var nome=Nomi(x);
                for(int k=0;k<x.Valide.Periodi.Count;k++)
                {
                    var p=x.Valide.Periodi[k];var q=x.Tutte.Periodi[k];
                    string State(VoceBilancio v)=>v.Calcolabile?"calcolabile":v.Parziale?"parziale":Rapporto.NonCalcolabile;
                    string Value(VoceBilancio v)=>v.Calcolabile?Nc(M(v.TotaleMilli)):v.Parziale?D(v.TrovatoMilli):Rapporto.NonCalcolabile;
                    string Share(VoceBilancio v)=>p.Calcolabile&&SwissFm.Analisi.Bilancio.Quota(v.TotaleMilli!.Value,p.Principale.TotaleMilli!.Value) is decimal sh?Pct(sh):"";
                    bil.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,p.Periodo,"principale",p.Principale.Codice,nome(p.Principale.Codice),State(p.Principale),Value(p.Principale),"",PctO(p.Principale.CoperturaPct),"","","","",p.Principale.Motivo??""));
                    foreach(var v in p.Figli)bil.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,p.Periodo,"sottocontatore",v.Codice,nome(v.Codice),State(v),Value(v),Share(v),PctO(v.CoperturaPct),"","","","",v.Motivo??""));
                    bil.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,p.Periodo,"resto","","Resto (non attribuito)",p.Calcolabile?"calcolabile":Rapporto.NonCalcolabile,Nc(M(p.RestoMilli)),p.QuotaPct is decimal sq?Pct(sq):p.Calcolabile?"":Rapporto.NonCalcolabile,"",
                        p.TolleranzaMilli is long t?D(t):"",CodiciRilievi(p),string.Join(" ",p.Cause),PctO(p.CoperturaMinimaPct),p.Calcolabile?string.Join(" ",Note(p,nome)):p.Motivo??""));
                    bra.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,p.Periodo,"resto",Nc(M(p.RestoMilli)),Nc(M(q.RestoMilli)),Nc(M(Raffronto.EffettoMilli(p.RestoMilli,q.RestoMilli)))));
                    bra.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,p.Periodo,"quota_del_resto_pct",p.QuotaPct is decimal a1?Pct(a1):Rapporto.NonCalcolabile,q.QuotaPct is decimal a2?Pct(a2):Rapporto.NonCalcolabile,""));
                    bra.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,p.Periodo,"rilievi",CodiciRilievi(p),CodiciRilievi(q),""));
                }
            }
        }
        foreach(var (power,meter) in Coppie(sensors))
            foreach(var step in new[]{PassoPeriodo.Giorno,PassoPeriodo.Mese})
            {
                var x=Coerenza(service,power,meter,da,a,adesso,step,ct);
                foreach(var p in x.Risultato.Periodi)
                    coe.Add(Riga(power.Codice,power.Nome,meter.Codice,meter.Nome,step==PassoPeriodo.Mese?"mese":"giorno",p.Periodo,SwissFm.Analisi.Coerenza.Parola(p.Esito),
                        p.PotenzaMilli is long e?D(e):p.TempoIntegratoSecondi>0?"parziale: "+D(p.PotenzaTrovataMilli):Rapporto.NonCalcolabile,Nc(M(p.ContatoreMilli)),Nc(M(p.DifferenzaMilli)),
                        p.DifferenzaPct is decimal dp?Pct(dp):p.Esito==EsitoCoerenza.NonCalcolabile?Rapporto.NonCalcolabile:"",PctO(p.CoperturaPotenzaPct),PctO(p.TolleranzaPct),Nc(M(p.TolleranzaMilli)),p.Buchi.ToString(Inv),p.Motivo??""));
            }
    }
}
