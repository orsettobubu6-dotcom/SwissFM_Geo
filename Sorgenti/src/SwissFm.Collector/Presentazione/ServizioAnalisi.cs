using SwissFm.Analisi;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Modelli;

namespace SwissFm.Collector.Presentazione;

// v0.4.32 · Layer «Presentazione»: reads the Archivio, calls the library SwissFm.Analisi. It decides nothing about coverage or episodes:
// every rule lives in the library (design, section 2). The clock is read only at the edge (HTTP, report) and passed in as «adesso».
public sealed record AnalisiSensore(Sensore Sensore,RisultatoCopertura Copertura,IReadOnlyList<(Soglia Soglia,RisultatoSuperamenti Risultato)> Soglie)
{
    /// <summary>v0.4.39 (design 21.5) · The silences of the sensor in the period («silenzio v1»); null only for an object built by older code.</summary>
    public RisultatoSilenzio? Silenzio{get;init;}
}

/// <summary>
/// v0.4.39 (design 21.3) · The totals of one sensor for whole calendar periods: for a counter «totali v1» (valid readings, and all of them for the comparison); for any other
/// sensor «min-media-max v1» (the same two). Exactly one of the two pairs is set.
/// </summary>
public sealed record TotaliSensore(Sensore Sensore,PassoPeriodo Passo,IReadOnlyList<PeriodoCalendario> Periodi,RisultatoTotali? Valide,RisultatoTotali? Tutte,RisultatoMinMediaMax? StatValide,RisultatoMinMediaMax? StatTutte);

public sealed record RaffrontoSensore(Sensore Sensore,RaffrontoCopertura Copertura,IReadOnlyList<(Soglia Soglia,RaffrontoSoglia Risultato)> Soglie);

public sealed class ServizioAnalisi(Archivio archive,RegistroModelli? modelli=null,TimeZoneInfo? fuso=null)
{
    /// <summary>The Swiss time zone found on this computer (null: none of the names exists). The analyses by day need it.</summary>
    public TimeZoneInfo? Fuso=>fuso;
    public Archivio Archivio=>archive;
    /// <summary>
    /// v0.4.43 (design 25.2) · The snapshot of a report: when set, EVERY read of this service adds «id ≤ cut» and the report is made with its one «adesso», so concurrent arrivals cannot
    /// change a report (E11). Null (the routes of the page that show one thing at the time): the reads are those of before, byte for byte.
    /// </summary>
    public Istantanea? Istantanea{get;init;}
    /// <summary>v0.4.35 · Where the registry of the models comes from when the configuration can change while the program runs (null: the one given at construction).</summary>
    public Func<RegistroModelli?>? FonteModelli{get;init;}
    public RegistroModelli? Modelli=>FonteModelli?.Invoke()??modelli;

    /// <summary>The longest period one request may ask for (memory: the readings of one period are loaded at once).</summary>
    public const int MaxGiorni=366;

    public static Confronto Verso(Soglia s)=>s.Confronto=="sotto"?Confronto.Sotto:Confronto.Sopra;

    /// <summary>Coverage and, for each threshold (or only «soloSoglia»), the episodes of one sensor in [da, a).</summary>
    public AnalisiSensore Analizza(Sensore s,DateTime da,DateTime a,DateTime adesso,string? soloSoglia=null,CancellationToken ct=default)
    {
        var (first,lastValid)=archive.Estremi(s.Codice,adesso,Istantanea);
        var useful=first is null?null:Copertura.PeriodoUtile(da,a,adesso,s.InServizioDal,first);
        var data=useful is null?new DatiSensore(new List<(DateTime Utc,long Milli)>(),0,0):archive.LeggiPeriodo(s.Codice,useful.Value.DaUtc,useful.Value.AUtc,ct,Archivio.MaxLettureAnalisi,Istantanea);
        var excluded=new LettureEscluse(data.DaVerificare,data.Rifiutate);
        var ora=new ConteggioOra(data.OraArrivo,data.OraNonRegistrata);   // v0.4.34 (design 15.1): readings with the instant of arrival, written in every basis
        var cov=Copertura.Calcola(data.Valide,excluded,da,a,adesso,s.IntervalloAttesoSecondi,s.InServizioDal,first,lastValid,ora);
        var limits=new List<(Soglia,RisultatoSuperamenti)>();
        foreach(var t in s.ElencoSoglie)
        {
            if(soloSoglia is not null&&t.Codice!=soloSoglia)continue;
            limits.Add((t,Superamenti.Calcola(data.Valide,excluded,Verso(t),t.ValoreMilli,t.DurataMinimaMinuti,da,a,adesso,s.IntervalloAttesoSecondi,s.InServizioDal,first,lastValid,ora)));
        }
        // v0.4.39 (design 21.5) · the silences, from the same valid readings (the rule is in the library)
        var silence=Silenzi.Calcola(data.Valide,da,a,adesso,s.IntervalloAttesoSecondi,s.SilenzioMinuti,s.InServizioDal,first);
        return new AnalisiSensore(s,cov,limits){Silenzio=silence};
    }

    /// <summary>
    /// v0.4.39 (design 21.3) · Totals per day or per month: the WHOLE calendar periods (Swiss time) that touch [da, a). Computed now from the readings, never stored. The readings of any
    /// quality are read once, with the last one before the first period (it is the first «from» of a counter and it covers the start for the others).
    /// </summary>
    public TotaliSensore Totali(Sensore s,DateTime da,DateTime a,DateTime adesso,PassoPeriodo passo,CancellationToken ct=default)
    {
        var zone=fuso??throw new InvalidOperationException("No Swiss time zone.");
        var periods=Periodi.Elenco(da,a,passo,zone);
        var (first,_)=archive.Estremi(s.Codice,adesso,Istantanea);
        var all=periods.Count==0?new List<Lettura>():LeggiTutte(s.Codice,periods[0].DaUtc,periods[^1].AUtc,adesso,true,ct);
        if(s.Contatore)
            return new TotaliSensore(s,passo,periods,
                SwissFm.Analisi.Totali.Calcola(all,true,periods,adesso,s.IntervalloAttesoSecondi,s.LimitiOrari,s.InServizioDal,first),
                SwissFm.Analisi.Totali.Calcola(all,false,periods,adesso,s.IntervalloAttesoSecondi,s.LimitiOrari,s.InServizioDal,first),null,null);
        return new TotaliSensore(s,passo,periods,null,null,
            MinMediaMax.Calcola(all,true,periods,adesso,s.IntervalloAttesoSecondi,s.InServizioDal,first),
            MinMediaMax.Calcola(all,false,periods,adesso,s.IntervalloAttesoSecondi,s.InServizioDal,first));
    }

    // ---------------- v0.4.33 · excluded readings, side-by-side comparison, comparison with the model ----------------
    private static QualitaLettura Qualita(string q)=>q switch{"VALID"=>QualitaLettura.Valida,"SUSPECT"=>QualitaLettura.DaVerificare,_=>QualitaLettura.Rifiutata};

    /// <summary>The readings of any quality of one sensor in [da, min(a, adesso)), with the last reading before «da» of any quality and the last valid one (the library chooses what it needs).</summary>
    private List<Lettura> LeggiTutte(string code,DateTime da,DateTime a,DateTime adesso,bool finoAllaFine=false,CancellationToken ct=default,long massimo=Archivio.MaxLettureAnalisi)
    {
        var cut=a<adesso?a:adesso;
        var list=new List<Lettura>();
        if(cut<=da)return list;
        // the energy of the last hour of the period needs the reading AT its end: for the comparison with the model the end instant is read too
        var data=archive.LeggiPeriodoCompleto(code,da,finoAllaFine?cut.AddSeconds(1):cut,ct,massimo,Istantanea);
        void Add(LetturaCompleta? r){if(r is not null)list.Add(new Lettura(r.Utc,r.Milli,Qualita(r.Qualita),r.Motivo.Length==0?null:r.Motivo,Fonte(r.OraFonte)));}
        Add(data.PrecedenteQualsiasi);
        if(data.PrecedenteValida is not null&&data.PrecedenteValida.Utc!=data.PrecedenteQualsiasi?.Utc)Add(data.PrecedenteValida);
        foreach(var r in data.Periodo)Add(r);
        // The two context readings use memory too and therefore belong to the same budget. Check before returning, so the
        // caller never subtracts more than the remaining budget and never passes a negative limit to the next sensor.
        if(list.Count>massimo)throw new TroppeLettureException(list.Count,massimo);
        return list;
    }

    /// <summary>
    /// v0.4.41 (design 23.3) · The readings of any quality of one sensor from «da» to the END of «a» (the reading at the end closes the last stretch of a power series),
    /// with the last one before «da»: what «coerenza v1» integrates. Same limit of readings as every analysis.
    /// </summary>
    public List<Lettura> Letture(string code,DateTime da,DateTime a,DateTime adesso,CancellationToken ct=default)=>LeggiTutte(code,da,a,adesso,true,ct);

    /// <summary>v0.4.34 · The source of the instant as the archive keeps it («SENSORE», «ARRIVO», empty = not recorded) in the words of the library.</summary>
    private static OraFonte Fonte(string v)=>v switch{"SENSORE"=>OraFonte.Sensore,"ARRIVO"=>OraFonte.Arrivo,_=>OraFonte.NonRegistrata};

    public RisultatoEscluse Escluse(Sensore s,DateTime da,DateTime a,DateTime adesso,CancellationToken ct=default)
        =>SwissFm.Analisi.Escluse.Calcola(LeggiTutte(s.Codice,da,a,adesso,false,ct),da,a,adesso,fuso??throw new InvalidOperationException("No Swiss time zone."));

    /// <summary>v0.4.34 (minacce M2) · The discards are counted in SQL per hour and reason: the register is never loaded row by row.</summary>
    public RisultatoScarti Scarti(DateTime da,DateTime a,DateTime adesso,CancellationToken ct=default)
    {
        var cut=a<adesso?a:adesso;
        return SwissFm.Analisi.Escluse.CalcolaScartiPerOra(cut>da?archive.LeggiScartiPerOra(da,cut,ct,Istantanea):new(),da,a,adesso,fuso??throw new InvalidOperationException("No Swiss time zone."));
    }

    /// <summary>Coverage and, for each threshold (or only «soloSoglia»), «solo valide» against «tutte le letture».</summary>
    public RaffrontoSensore Raffronta(Sensore s,DateTime da,DateTime a,DateTime adesso,string? soloSoglia=null,CancellationToken ct=default)
    {
        var (first,lastValid)=archive.Estremi(s.Codice,adesso,Istantanea);
        var all=LeggiTutte(s.Codice,da,a,adesso,false,ct);
        // v0.4.34 (aspnet 7) · sorted and cut ONCE for the coverage and for every threshold (it used to be once for each threshold)
        var prepared=Raffronto.Prepara(all,da,a,adesso,s.InServizioDal,first);
        var cov=Raffronto.CalcolaCopertura(prepared,da,a,adesso,s.IntervalloAttesoSecondi,s.InServizioDal,lastValid);
        var limits=new List<(Soglia,RaffrontoSoglia)>();
        foreach(var t in s.ElencoSoglie)
        {
            if(soloSoglia is not null&&t.Codice!=soloSoglia)continue;
            limits.Add((t,Raffronto.CalcolaSoglia(prepared,Verso(t),t.ValoreMilli,t.DurataMinimaMinuti,da,a,adesso,s.IntervalloAttesoSecondi,s.InServizioDal,lastValid)));
        }
        return new RaffrontoSensore(s,cov,limits);
    }

    /// <summary>The comparison of a model with the measured energy. A model file that cannot be used now gives the sentence and no result.</summary>
    public (RisultatoConfronto? Risultato,string? Errore) Confronta(Modello m,Configurazione config,DateTime da,DateTime a,DateTime adesso,CancellationToken ct=default)
    {
        var registry=Modelli;
        if(registry is null||fuso is null)return (null,"Il confronto non è disponibile.");
        var (model,error)=registry.Ottieni(m);
        if(model is null)return (null,error);
        var data=new List<DatiMisura>();
        long budget=Archivio.MaxLettureAnalisi;   // v0.4.34 · all the sensors of the model together stay under the limit of one analysis
        foreach(string code in m.Sensori)
        {
            var s=config.Sensori.First(x=>x.Codice==code);
            var list=LeggiTutte(code,da,a,adesso,true,ct,budget);
            budget-=list.Count;
            data.Add(new DatiMisura(m.Contatore,s.Unita=="W",s.IntervalloAttesoSecondi,list));
        }
        return (ConfrontoModello.Calcola(model,data,da,a,adesso,fuso),null);
    }
}
