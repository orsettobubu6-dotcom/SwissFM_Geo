using SwissFm.Analisi;
using SwissFm.Collector.ArchivioDati;
using System.Globalization;

namespace SwissFm.Collector.Presentazione;

// v0.4.32 · The JSON shapes of the analysis routes: Italian snake_case names, UTC instants, durations in seconds, values as decimal strings.
// Nothing is calculated here: every number comes from the library.
public static class RispostaAnalisi
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public static string Istante(DateTime t)=>t.ToString(Archivio.Iso,Inv);
    private static string? Istante(DateTime? t)=>t is null?null:Istante(t.Value);

    // v0.4.34 (design 15.1) · every basis also says how many readings have the instant of ARRIVAL (not the clock of the sensor) and how many have an unrecorded source (written before v0.4.34)
    public static object Base(Base b)=>new{da_utc=Istante(b.DaUtc),a_utc=Istante(b.AUtc),letture_valide=b.LettureValide,copertura_pct=b.CoperturaPct,metodo=b.Metodo,
        letture_ora_arrivo=b.Ora.Arrivo,letture_ora_non_registrata=b.Ora.NonRegistrata};
    private static object Letture(RisultatoCopertura c)=>new{valide=c.LettureValide,da_verificare=c.Escluse.DaVerificare,rifiutate=c.Escluse.Rifiutate,quota_escluse_pct=c.QuotaEscluse};
    private static object Muto(RisultatoCopertura c)=>new{muto=c.Muto,da_utc=Istante(c.MutoDaUtc),ultima_lettura_valida_utc=Istante(c.UltimaValidaUtc)};
    private static object Buco(Buco b)=>new{inizio_utc=Istante(b.InizioUtc),fine_utc=Istante(b.FineUtc),durata_secondi=b.DurataSecondi};

    /// <summary>The coverage part of an answer, as an ordered object (the list of holes only when asked).</summary>
    public static Dictionary<string,object?> Copertura(RisultatoCopertura c,bool conElencoBuchi)
    {
        var holes=new Dictionary<string,object?>{["numero"]=c.Calcolabile?c.NumeroBuchi:null,["durata_totale_secondi"]=c.Calcolabile?c.DurataTotaleBuchiSecondi:null};
        if(conElencoBuchi)holes["piu_lunghi"]=c.BuchiPiuLunghi.Select(Buco).ToList();
        return new Dictionary<string,object?>
        {
            ["famiglia"]=Famiglie.DatiCerti,   // v0.4.33
            ["base"]=Base(c.Base),["calcolabile"]=c.Calcolabile,["motivo"]=c.Motivo,["metodo"]=c.Metodo,
            ["periodo_utile_secondi"]=c.PeriodoUtileSecondi,["tempo_coperto_secondi"]=c.Calcolabile?c.TempoCopertoSecondi:null,
            ["classe"]=c.Classe is null?null:Regole.NomeClasse(c.Classe.Value),
            ["buchi"]=holes,["letture"]=Letture(c),["sensore_muto"]=Muto(c)
        };
    }

    private static object Totali(RisultatoSuperamenti r)=>new{episodi=r.TotaleEpisodi,tempo_oltre_soglia_secondi=r.TempoOltreSogliaSecondi};
    private static object Episodio(Episodio e)=>new{inizio_utc=Istante(e.InizioUtc),fine_utc=Istante(e.FineUtc),durata_secondi=e.DurataSecondi,
        estremo=e.EstremoMilli is long m?Archivio.Decimale(m):null,letture=e.Letture,chiuso_da_buco=e.ChiusoDaBuco,in_corso=e.InCorso};
    private static object Soglia(Soglia t)=>new{codice=t.Codice,nome=t.Nome,confronto=t.Confronto,valore=Archivio.Decimale(t.ValoreMilli),durata_minima_minuti=t.DurataMinimaMinuti,pausa_minuti=t.PausaMinuti};

    // ---------------- v0.4.39 (design 21.5) · events («superamenti v2») and silences («silenzio v1»): fields ADDED to the answers, none taken away ----------------
    private static object Evento(Evento e)=>new{inizio_utc=Istante(e.InizioUtc),fine_utc=Istante(e.FineUtc),durata_secondi=e.DurataSecondi,tempo_oltre_soglia_secondi=e.TempoOltreSogliaSecondi,
        episodi=e.Episodi,estremo=e.EstremoMilli is long m?Archivio.Decimale(m):null,chiuso_da_buco=e.ChiusoDaBuco,in_corso=e.InCorso};
    /// <summary>The events of a threshold. «conElenco» false: only the numbers (for the summary of all the sensors).</summary>
    public static Dictionary<string,object?> Eventi(RisultatoEventi r,bool conElenco)
    {
        var d=new Dictionary<string,object?>{["famiglia"]=Famiglie.DatiCerti,["metodo"]=r.Metodo,["pausa_minuti"]=r.PausaMinuti,["calcolabile"]=r.Calcolabile,["parziale"]=r.Parziale,["motivo"]=r.Motivo,
            ["numero"]=r.TotaleEventi,["trovati"]=r.Eventi.Count,["tempo_oltre_soglia_secondi"]=r.TempoOltreSogliaSecondi};
        if(conElenco)d["elenco"]=r.Eventi.Select(Evento).ToList();
        return d;
    }
    public static Dictionary<string,object?> Silenzio(RisultatoSilenzio r,bool conElenco)
    {
        var d=new Dictionary<string,object?>{["famiglia"]=Famiglie.DatiCerti,["metodo"]=r.Metodo,["calcolabile"]=r.Calcolabile,["motivo"]=r.Motivo,
            ["dopo_secondi"]=r.SogliaSecondi,["dopo_predefinito"]=r.SogliaPredefinita,["da_utc"]=Istante(r.DaUtc),["a_utc"]=Istante(r.AUtc),
            ["numero"]=r.Calcolabile?r.Numero:null,["durata_totale_secondi"]=r.Calcolabile?r.DurataTotaleSecondi:null};
        if(conElenco){d["elenco"]=r.Elenco.Select(x=>new{inizio_utc=Istante(x.InizioUtc),fine_utc=Istante(x.FineUtc),durata_secondi=x.DurataSecondi,in_corso=x.InCorso}).ToList();d["elenco_completo"]=r.Elenco.Count==r.Numero;}
        return d;
    }
    public static object SilenzioSensore(Sensore s,RisultatoSilenzio r)
    {
        var body=new Dictionary<string,object?>{["codice"]=s.Codice,["nome"]=s.Nome,["unita"]=s.Unita,["intervallo_atteso_secondi"]=s.IntervalloAttesoSecondi};
        foreach(var kv in Silenzio(r,true))body[kv.Key]=kv.Value;
        return body;
    }

    // ---------------- v0.4.39 (design 21.3) · totals per day and per month ----------------
    private static string? M(long? milli)=>milli is long m?Archivio.Decimale(m):null;
    private static object NonContato(AumentoNonContato a)=>new{motivo=a.Motivo,da_utc=Istante(a.DaUtc),a_utc=Istante(a.AUtc),da_valore=Archivio.Decimale(a.DaMilli),a_valore=Archivio.Decimale(a.AMilli),aumento=Archivio.Decimale(a.Milli)};
    private static object NumeroSomma(int n,long sum)=>new{numero=n,somma=Archivio.Decimale(sum)};

    /// <summary>
    /// The three families in ONE answer, each with its label: «dati certi» (the totals of the valid readings, with what could not be attributed reported apart), «letture escluse»
    /// (the increments that are not counted, with their reason), «raffronto» (the same totals with all the readings, side by side, and the difference).
    /// </summary>
    public static object Totali(TotaliSensore x,string fuso)
    {
        var s=x.Sensore;
        string step=x.Passo==PassoPeriodo.Mese?"mese":"giorno";
        var labels=new{solo_valide="solo valide",tutte="tutte le letture",effetto="effetto delle escluse"};
        if(x.Valide is { } v&&x.Tutte is { } t)
        {
            return new{
                famiglia=Famiglie.DatiCerti,etichetta="dati certi",codice=s.Codice,nome=s.Nome,unita=s.Unita,tipo="CONTATORE",passo=step,fuso,metodo=v.Metodo,
                @base=new{letture_valide=v.LettureUsate,intervallo_atteso_secondi=s.IntervalloAttesoSecondi,limite_orario_min=M(s.LimiteOrarioMinMilli),limite_orario_max=M(s.LimiteOrarioMaxMilli),
                    metodo=v.Metodo,metodo_aumenti=Regole.MetodoContatore,copertura_minima_pct=Regole.CoperturaMinimaPct},
                periodi=v.Periodi.Select(p=>new{periodo=p.Periodo,da_utc=Istante(p.DaUtc),a_utc=Istante(p.AUtc),secondi=Regole_Secondi(p.DaUtc,p.AUtc),calcolabile=p.Calcolabile,parziale=p.Parziale,motivo=p.Motivo,
                    copertura_pct=p.CoperturaPct,totale=M(p.TotaleMilli),totale_parziale=p.Parziale?M(p.TrovatoMilli):null,aumenti_contati=p.AumentiContati,
                    a_cavallo=NumeroSomma(p.ACavallo,p.ACavalloMilli)}).ToList(),
                a_cavallo=v.NonContati.Where(a=>a.Motivo==MotiviEsclusione.IncrementoACavallo).Select(NonContato).ToList(),
                aumenti_esclusi=new{
                    famiglia=Famiglie.Escluse,etichetta="aumenti esclusi",metodo=Regole.MetodoContatore,
                    per_motivo=new Dictionary<string,object>{
                        [MotiviEsclusione.IncrementoFuoriLimite]=NumeroSomma(v.Periodi.Sum(p=>p.FuoriLimite),v.Periodi.Sum(p=>p.FuoriLimiteMilli)),
                        [MotiviEsclusione.IncrementoDopoCalo]=NumeroSomma(v.Periodi.Sum(p=>p.DopoCalo),v.Periodi.Sum(p=>p.DopoCaloMilli)),
                        [MotiviEsclusione.IndiceInCalo]=new{numero=v.Periodi.Sum(p=>p.Cali)}},
                    per_periodo=v.Periodi.Where(p=>p.FuoriLimite+p.DopoCalo+p.Cali>0).Select(p=>new{periodo=p.Periodo,fuori_limite=NumeroSomma(p.FuoriLimite,p.FuoriLimiteMilli),
                        dopo_calo=NumeroSomma(p.DopoCalo,p.DopoCaloMilli),cali=p.Cali}).ToList(),
                    elenco=v.NonContati.Where(a=>a.Motivo!=MotiviEsclusione.IncrementoACavallo).Select(NonContato).ToList(),elenco_completo=v.NonContati.Count==v.NonContatiTotale},
                raffronto=new{
                    famiglia=Famiglie.Raffronto,metodo=Regole.MetodoRaffronto,etichette=labels,letture_usate=new{solo_valide=v.LettureUsate,tutte=t.LettureUsate},
                    periodi=v.Periodi.Zip(t.Periodi,(a,b)=>new{periodo=a.Periodo,
                        solo_valide=new{calcolabile=a.Calcolabile,totale=M(a.TotaleMilli),copertura_pct=a.CoperturaPct},
                        tutte=new{calcolabile=b.Calcolabile,totale=M(b.TotaleMilli),copertura_pct=b.CoperturaPct,cali=b.Cali,fuori_limite=NumeroSomma(b.FuoriLimite,b.FuoriLimiteMilli),a_cavallo=NumeroSomma(b.ACavallo,b.ACavalloMilli)},
                        effetto=new{calcolabile=a.Calcolabile&&b.Calcolabile,motivo=a.Calcolabile&&b.Calcolabile?null:SwissFm.Analisi.Raffronto.FrasePrudenza,
                            totale=M(SwissFm.Analisi.Raffronto.EffettoMilli(a.TotaleMilli,b.TotaleMilli))}}).ToList(),
                    non_contati_tutte=t.NonContati.Select(NonContato).ToList(),non_contati_tutte_completo=t.NonContati.Count==t.NonContatiTotale}};
        }
        var sv=x.StatValide!;var st=x.StatTutte!;
        return new{
            famiglia=Famiglie.DatiCerti,etichetta="dati certi",codice=s.Codice,nome=s.Nome,unita=s.Unita,tipo="VALORE",passo=step,fuso,metodo=sv.Metodo,
            @base=new{letture_valide=sv.LettureUsate,intervallo_atteso_secondi=s.IntervalloAttesoSecondi,metodo=sv.Metodo,metodo_copertura=Regole.MetodoCopertura,copertura_minima_pct=Regole.CoperturaMinimaPct},
            periodi=sv.Periodi.Select(p=>new{periodo=p.Periodo,da_utc=Istante(p.DaUtc),a_utc=Istante(p.AUtc),secondi=Regole_Secondi(p.DaUtc,p.AUtc),calcolabile=p.Calcolabile,parziale=p.Parziale,motivo=p.Motivo,
                copertura_pct=p.CoperturaPct,letture=p.Letture,minimo=M(p.MinimoMilli),media=M(p.MediaMilli),massimo=M(p.MassimoMilli),
                minimo_trovato=p.Parziale?M(p.MinimoTrovatoMilli):null,massimo_trovato=p.Parziale?M(p.MassimoTrovatoMilli):null}).ToList(),
            raffronto=new{
                famiglia=Famiglie.Raffronto,metodo=Regole.MetodoRaffronto,etichette=labels,letture_usate=new{solo_valide=sv.LettureUsate,tutte=st.LettureUsate},
                periodi=sv.Periodi.Zip(st.Periodi,(a,b)=>new{periodo=a.Periodo,
                    solo_valide=new{calcolabile=a.Calcolabile,letture=a.Letture,minimo=M(a.MinimoMilli),media=M(a.MediaMilli),massimo=M(a.MassimoMilli),copertura_pct=a.CoperturaPct},
                    tutte=new{calcolabile=b.Calcolabile,letture=b.Letture,minimo=M(b.MinimoMilli),media=M(b.MediaMilli),massimo=M(b.MassimoMilli),copertura_pct=b.CoperturaPct},
                    effetto=new{calcolabile=a.Calcolabile&&b.Calcolabile,motivo=a.Calcolabile&&b.Calcolabile?null:SwissFm.Analisi.Raffronto.FrasePrudenza,
                        media=M(SwissFm.Analisi.Raffronto.EffettoMilli(a.MediaMilli,b.MediaMilli))}}).ToList()}};
    }
    private static long Regole_Secondi(DateTime from,DateTime to)=>(to.Ticks-from.Ticks)/TimeSpan.TicksPerSecond;

    public static object Superamenti(Sensore s,Soglia t,RisultatoSuperamenti r)=>new{
        famiglia=Famiglie.DatiCerti,codice=s.Codice,unita=s.Unita,soglia=Soglia(t),@base=Base(r.Base),calcolabile=r.Calcolabile,parziale=r.Parziale,motivo=r.Motivo,metodo=r.Metodo,
        totali=Totali(r),episodi_brevi=r.EpisodiBrevi,episodi=r.Episodi.Select(Episodio).ToList(),
        eventi=Eventi(SwissFm.Analisi.Eventi.Calcola(r,t.PausaMinuti),true)};   // v0.4.39 (design 21.5): «superamenti v2» next to v1, which is unchanged

        public static object Riepilogo(DateTime da,DateTime a,DateTime adesso,IEnumerable<AnalisiSensore> all)=>new{
        famiglia=Famiglie.DatiCerti,periodo=new{da_utc=Istante(da),a_utc=Istante(a)},adesso_utc=Istante(adesso),
        sensori=all.Select(x=>new{
            codice=x.Sensore.Codice,nome=x.Sensore.Nome,locale=x.Sensore.Locale,unita=x.Sensore.Unita,intervallo_atteso_secondi=x.Sensore.IntervalloAttesoSecondi,
            copertura=Copertura(x.Copertura,false),
            soglie=x.Soglie.Select(y=>new{
                famiglia=Famiglie.DatiCerti,codice=y.Soglia.Codice,nome=y.Soglia.Nome,confronto=y.Soglia.Confronto,valore=Archivio.Decimale(y.Soglia.ValoreMilli),durata_minima_minuti=y.Soglia.DurataMinimaMinuti,
                @base=Base(y.Risultato.Base),calcolabile=y.Risultato.Calcolabile,parziale=y.Risultato.Parziale,motivo=y.Risultato.Motivo,metodo=y.Risultato.Metodo,
                totali=Totali(y.Risultato),episodi_brevi=y.Risultato.EpisodiBrevi,episodi_trovati=y.Risultato.Episodi.Count,
                pausa_minuti=y.Soglia.PausaMinuti,eventi=Eventi(SwissFm.Analisi.Eventi.Calcola(y.Risultato,y.Soglia.PausaMinuti),false)}).ToList(),   // v0.4.39 (design 21.5)
            contatore=x.Sensore.Contatore,silenzio=x.Silenzio is null?null:Silenzio(x.Silenzio,false)}).ToList()};

    public static Dictionary<string,object?> CoperturaSensore(Sensore s,RisultatoCopertura c)
    {
        var body=new Dictionary<string,object?>{["codice"]=s.Codice,["nome"]=s.Nome,["locale"]=s.Locale,["unita"]=s.Unita,["intervallo_atteso_secondi"]=s.IntervalloAttesoSecondi};
        foreach(var kv in Copertura(c,true))body[kv.Key]=kv.Value;
        return body;
    }

    // ---------------- v0.4.33 ----------------
    /// <summary>kWh as a decimal string with a point and at most three decimals, rounded half away from zero ("812.5", "0").</summary>
    public static string Kwh(decimal d)
    {
        decimal r=Math.Round(d,3,MidpointRounding.AwayFromZero);
        return r==0?"0":r.ToString("0.###",Inv);
    }
    private static string? Kwh(decimal? d)=>d is null?null:Kwh(d.Value);
    private static string? Milli(long? m)=>m is null?null:Archivio.Decimale(m.Value);

    public static string NomeFile(string name)=>Path.GetFileName(name);

    private static Dictionary<string,long> Mappa(IEnumerable<(string Motivo,long N)> list){var d=new Dictionary<string,long>();foreach(var (m,n) in list)d[m]=n;return d;}

    public static Dictionary<string,object?> Escluse(Sensore s,RisultatoEscluse r)
    {
        bool ok=r.Calcolabile;
        return new Dictionary<string,object?>
        {
            ["famiglia"]=Famiglie.Escluse,["etichetta"]="letture escluse",["codice"]=s.Codice,["nome"]=s.Nome,["unita"]=s.Unita,
            ["metodo"]=r.Metodo,["calcolabile"]=ok,["motivo"]=r.Motivo,
            ["base"]=new{da_utc=Istante(r.Base.DaUtc),a_utc=Istante(r.Base.AUtc),letture_totali=ok?r.Base.LettureTotali:(long?)null,letture_valide=ok?r.Base.LettureValide:(long?)null,
                letture_escluse=ok?r.Base.LettureEscluse:(long?)null,metodo=r.Base.Metodo,letture_ora_arrivo=r.Base.Ora.Arrivo,letture_ora_non_registrata=r.Base.Ora.NonRegistrata},
            ["letture"]=new{totali=ok?r.LettureTotali:(long?)null,valide=ok?r.LettureValide:(long?)null,escluse=ok?r.Escluse:(long?)null,da_verificare=ok?r.DaVerificare:(long?)null,
                rifiutate=ok?r.Rifiutate:(long?)null,quota_escluse_pct=r.QuotaEscluse},
            ["per_motivo"]=ok?Mappa(r.PerMotivo):null,
            ["per_giorno"]=ok?r.PerGiorno.Select(g=>new{giorno=g.Giorno,escluse=g.Escluse,da_verificare=g.DaVerificare,rifiutate=g.Rifiutate}).ToList():null,
            ["per_ora"]=ok?r.PerOra.Select((n,i)=>new{ora=i,escluse=n}).ToList():null,
            ["serie_piu_lunga"]=ok&&r.SeriePiuLunga is { } x?new{numero=x.Numero,inizio_utc=Istante(x.InizioUtc),fine_utc=Istante(x.FineUtc)}:null,
            ["valori"]=ok&&r.MinimoMilli is not null?new{minimo=Milli(r.MinimoMilli),massimo=Milli(r.MassimoMilli),mediano=Milli(r.MedianoMilli),metodo_mediano="rango più vicino"}:null
        };
    }

    /// <summary>v0.4.34 (prestazioni 2) · All the sensors and the discards in one answer: the same shapes as the single routes.</summary>
    public static object EscluseRiepilogo(DateTime da,DateTime a,IEnumerable<object> sensori,RisultatoScarti scarti)=>new{
        famiglia=Famiglie.Escluse,periodo=new{da_utc=Istante(da),a_utc=Istante(a)},sensori=sensori.ToList(),scarti=Scarti(scarti)};

    public static object Scarti(RisultatoScarti r)=>new{
        famiglia=Famiglie.Escluse,etichetta="messaggi scartati",metodo=r.Metodo,@base=new{da_utc=Istante(r.DaUtc),a_utc=Istante(r.AUtc),metodo=r.Metodo},
        totale=r.Totale,per_motivo=Mappa(r.PerMotivo),per_giorno=r.PerGiorno.Select(g=>new{giorno=g.Giorno,totale=g.Totale,per_motivo=Mappa(g.PerMotivo)}).ToList()};

    public static object ElencoScarti(DateTime da,DateTime a,int limit,IEnumerable<RigaScarto> rows)=>new{
        famiglia=Famiglie.Escluse,periodo=new{da_utc=Istante(da),a_utc=Istante(a)},limite=limit,
        scarti=rows.Select(x=>new{id=x.Id,ricevuto_utc=Istante(x.RicevutoUtc),indirizzo=x.Indirizzo,motivo=x.Motivo,contenuto=x.Contenuto}).ToList()};

    // «tutte le letture»: the number of readings used is every reading, so the field is not called «letture_valide»
    private static object BaseTutte(RisultatoCopertura c)=>new{da_utc=Istante(c.Base.DaUtc),a_utc=Istante(c.Base.AUtc),letture_usate=c.Base.LettureValide,copertura_pct=c.Base.CoperturaPct,metodo=c.Base.Metodo,
        letture_ora_arrivo=c.Base.Ora.Arrivo,letture_ora_non_registrata=c.Base.Ora.NonRegistrata};
    private static object CoperturaRaffronto(RisultatoCopertura c,bool tutte)=>new{
        @base=tutte?BaseTutte(c):Base(c.Base),calcolabile=c.Calcolabile,motivo=c.Motivo,classe=c.Classe is null?null:Regole.NomeClasse(c.Classe.Value),
        periodo_utile_secondi=c.PeriodoUtileSecondi,tempo_coperto_secondi=c.Calcolabile?c.TempoCopertoSecondi:(long?)null,
        buchi=new{numero=c.Calcolabile?c.NumeroBuchi:(int?)null,durata_totale_secondi=c.Calcolabile?c.DurataTotaleBuchiSecondi:(long?)null}};
    private static object SogliaRaffronto(RisultatoSuperamenti r,bool tutte)=>new{
        @base=tutte?new{da_utc=Istante(r.Base.DaUtc),a_utc=Istante(r.Base.AUtc),letture_usate=r.Base.LettureValide,copertura_pct=r.Base.CoperturaPct,metodo=r.Base.Metodo,
            letture_ora_arrivo=r.Base.Ora.Arrivo,letture_ora_non_registrata=r.Base.Ora.NonRegistrata}:(object)Base(r.Base),
        calcolabile=r.Calcolabile,parziale=r.Parziale,motivo=r.Motivo,totali=Totali(r),episodi_brevi=r.EpisodiBrevi,episodi_trovati=r.Episodi.Count};

    public static object Raffronto(RaffrontoSensore x)=>new{
        famiglia=Famiglie.Raffronto,codice=x.Sensore.Codice,nome=x.Sensore.Nome,unita=x.Sensore.Unita,metodo=Regole.MetodoRaffronto,
        etichette=new{solo_valide="solo valide",tutte="tutte le letture",effetto="effetto delle escluse"},
        copertura=new{
            solo_valide=CoperturaRaffronto(x.Copertura.SoloValide,false),tutte=CoperturaRaffronto(x.Copertura.Tutte,true),
            effetto=new{calcolabile=x.Copertura.Effetto.Calcolabile,motivo=x.Copertura.Effetto.Motivo,punti=x.Copertura.Effetto.Punti,tempo_coperto_secondi=x.Copertura.Effetto.TempoCopertoSecondi}},
        soglie=x.Soglie.Select(y=>new{
            soglia=Soglia(y.Soglia),solo_valide=SogliaRaffronto(y.Risultato.SoloValide,false),tutte=SogliaRaffronto(y.Risultato.Tutte,true),
            effetto=new{calcolabile=y.Risultato.Effetto.Calcolabile,motivo=y.Risultato.Effetto.Motivo,episodi=y.Risultato.Effetto.Episodi,tempo_oltre_soglia_secondi=y.Risultato.Effetto.TempoOltreSogliaSecondi}}).ToList()};

    public static object ModelloDescrizione(Modello m)=>new{
        codice=m.Codice,nome=m.Nome,colonna=m.Colonna,ora_del_modello=m.Legale?"legale":"solare",tipo=m.Contatore?"CONTATORE":"POTENZA",sensori=m.Sensori,file=NomeFile(m.FileScritto),
        formato=m.Formato,formato_frase=m.FraseFormato,finto=SwissFm.Analisi.SensoriFinti.Riservato(m.Codice)};   // v0.4.40 (design 22.2, 22.3): fields added, none removed
    public static object Modelli(IEnumerable<Modello> all)=>new{famiglia=Famiglie.Raffronto,modelli=all.Select(ModelloDescrizione).ToList(),limiti=Regole.LimitiConfronto};

    private static object? TotaliC(TotaliConfronto? t)=>t is null?null:new{misurato_kwh=Kwh(t.MisuratoKwh),modello_kwh=Kwh(t.ModelloKwh),scarto_kwh=Kwh(t.ScartoKwh),scarto_pct=t.ScartoPct};
    private static object Stat(StatisticheScarto s)=>new{ore=s.Ore,media_kwh=Kwh(s.Media),mediana_kwh=Kwh(s.Mediana),p10_kwh=Kwh(s.P10),p90_kwh=Kwh(s.P90),ore_sopra_il_modello=s.OreSopra,ore_sotto_il_modello=s.OreSotto,ore_uguali=s.OreUguali};
    private static object SerieC(SerieConfronto s)=>new{
        etichetta=s.Etichetta,ore_del_periodo=s.OreDelPeriodo,ore_usate=s.OreUsate,calcolabile=s.Calcolabile,parziale=s.Parziale,motivo=s.Motivo,
        totale=TotaliC(s.Totale),totale_parziale=TotaliC(s.TotaleParziale),
        per_giorno=s.PerGiorno.Select(g=>new{giorno=g.Giorno,ore_del_giorno=g.OreDelGiorno,ore_usate=g.OreUsate,calcolabile=g.Calcolabile,motivo=g.Motivo,totale=TotaliC(g.Totale),totale_parziale=TotaliC(g.Parziale),ore_con_escluse=g.OreConEscluse}).ToList(),
        scarto_orario=new{definizione="misurato meno modello, per ogni ora usata; percentili con il metodo del rango più vicino (nessuna interpolazione); la mediana è il 50° percentile",
            ore_usate=Stat(s.Scarto.OreUsate),ore_senza_escluse=Stat(s.Scarto.OreSenzaEscluse),ore_con_escluse=Stat(s.Scarto.OreConEscluse)}};

    public static object Confronto(Modello m,RisultatoConfronto r)=>new{
        famiglia=Famiglie.Raffronto,modello=ModelloDescrizione(m),metodo=r.Metodo,
        @base=new{da_utc=Istante(r.Base.DaUtc),a_utc=Istante(r.Base.AUtc),ore_del_periodo=r.Base.OreDelPeriodo,ore_usate=r.Base.OreUsate,quota_ore_pct=r.Base.QuotaOrePct,ora_del_modello=r.Base.OraLegale?"legale":"solare",metodo=r.Base.Metodo,
            letture_ora_arrivo=r.Base.Ora.Arrivo,letture_ora_non_registrata=r.Base.Ora.NonRegistrata},
        calcolabile=true,motivo=(string?)null,
        etichette=new{solo_valide="solo valide",tutte="tutte le letture",effetto="effetto delle escluse"},
        solo_valide=SerieC(r.SoloValide),tutte_le_letture=SerieC(r.Tutte),
        effetto_delle_escluse=new{calcolabile=r.Effetto.Calcolabile,motivo=r.Effetto.Motivo,ore_usate=r.Effetto.OreUsate,scarto_kwh=Kwh(r.Effetto.ScartoKwh),scarto_pct_punti=r.Effetto.ScartoPctPunti},
        ore_con_escluse=r.OreConEscluse,limiti=r.Limiti};

    /// <summary>A model whose file cannot be used now: no number at all, only the sentence and the declared limits.</summary>
    public static object ConfrontoNonDisponibile(Modello m,DateTime da,DateTime a,string sentence)=>new{
        famiglia=Famiglie.Raffronto,modello=ModelloDescrizione(m),metodo=Regole.MetodoConfronto,@base=new{da_utc=Istante(da),a_utc=Istante(a),metodo=Regole.MetodoConfronto},
        calcolabile=false,motivo=sentence,limiti=Regole.LimitiConfronto};
}
