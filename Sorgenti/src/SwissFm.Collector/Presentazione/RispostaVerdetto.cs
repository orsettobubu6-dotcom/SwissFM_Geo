using SwissFm.Analisi;
using System.Globalization;
using System.Text;

namespace SwissFm.Collector.Presentazione;

/// <summary>
/// v0.4.42 (design 24.6) · The answer of «Misure contro modello» («verdetto v1», family «raffronto»): the JSON of GET /pagina/verdetto and /api/verdetto, and the CSV of its table
/// (same routes with «formato=csv»). Nothing is decided here: the rules are in the library (Verdetto, ConfrontoModello). The CSV is raw (point, no separator of thousands).
/// </summary>
public static class RispostaVerdetto
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public const string Arrotondamenti="Percentuali con un decimale, kWh con tre decimali, arrotondati a metà lontano da zero; i limiti si confrontano con i numeri arrotondati.";
    public const string Su="confronto v1, solo letture valide";
    /// <summary>The note written next to the verdict of the invented model: the invented archive is short, (v4, correction cycle 1: 21 days of past) so the verdict on the days is computable at once and the one on the months is honestly «non calcolabile» (design 24.7).</summary>
    public const string NotaFinti="Sensori finti: l'archivio inventato contiene gli ultimi 21 giorni prima dell'avvio e il tempo in cui il programma è rimasto acceso. Il verdetto sui giorni si può già calcolare (servono 14 giorni contati), quello sui mesi no (servono 3 mesi contati). Il verdetto dimostrativo di dati inventati può essere «coerente» oppure «da rivedere» secondo la data di creazione dei sensori finti (sta vicino al limite del 10 %): è un esempio per vedere la vista, non un giudizio.";

    public static string Esito(EsitoVerdetto e)=>e switch{EsitoVerdetto.Coerente=>"COERENTE",EsitoVerdetto.DaRivedere=>"DA_RIVEDERE",_=>"NON_CALCOLABILE"};
    private static string? K(decimal? d)=>d is null?null:RispostaAnalisi.Kwh(d.Value);

    private static object Periodo(PeriodoVerdetto p)=>new{nome=p.Nome,da_utc=RispostaAnalisi.Istante(p.DaUtc),a_utc=RispostaAnalisi.Istante(p.AUtc),parti=p.Parti,parti_usate=p.PartiUsate,
        contato=p.Contato,motivo=p.Motivo,misurato_kwh=K(p.MisuratoKwh),modello_kwh=K(p.ModelloKwh),differenza_kwh=K(p.DifferenzaKwh)};
    private static object Risoluzione(RisoluzioneVerdetto r)=>new{risoluzione=r.Risoluzione,contati=r.Contati,minimo=r.Minimo,calcolabile=r.Calcolabile,motivo=r.Motivo,
        n=r.Metriche?.N,misurato_kwh=r.Metriche is null?null:K(r.Metriche.SommaMisurato),modello_kwh=r.Metriche is null?null:K(r.Metriche.SommaModello),media_misurato_kwh=K(r.Metriche?.MediaMisurato),
        nmbe_pct=r.Metriche?.NmbePct,cv_rmse_pct=r.Metriche?.CvRmsePct,nmbe_esatta_pct=r.Metriche?.NmbeEsattaPct,cv_rmse_esatta_pct=r.Metriche?.CvRmseEsattaPct,divisore_cv_rmse=r.Metriche?.DivisoreCvRmse,
        rmse_kwh=K(r.Metriche?.RmseKwh),mae_kwh=K(r.Metriche?.MaeKwh),bias_kwh=K(r.Metriche?.BiasKwh),gradi_liberta=r.Metriche?.GradiLiberta,parametri_stimati=r.Metriche?.ParametriStimati,
        limite_nmbe_pct=r.LimiteNmbePct,limite_cv_rmse_pct=r.LimiteCvRmsePct,provvisorio=r.Provvisorio,
        esito=Esito(r.Esito),parola=r.Parola,frase=r.Frase};

    /// <summary>v0.4.43.1 (design 26.3) · The coverage figures of the period, as the page and the CSV show them.</summary>
    public static object? Copertura(CoperturaVerdetto? c)=>c is null?null:new{ore_teoriche=c.OreTeoriche,ore_comparabili=c.OreComparabili,copertura_oraria_pct=c.CoperturaOrariaPct,
        giorni_totali=c.GiorniTotali,giorni_contati=c.GiorniContati,copertura_giornaliera_pct=c.CoperturaGiornalieraPct,mesi_totali=c.MesiTotali,mesi_contati=c.MesiContati,copertura_mensile_pct=c.CoperturaMensilePct,
        buchi_numero=c.BuchiNumero,buco_piu_lungo_ore=c.BuchoPiuLungoOre,quota_buco_maggiore_pct=c.QuotaBucoMaggiorePct,osservazioni_utili=c.OsservazioniUtili,
        soglia_complessiva_pct=c.SogliaComplessivaPct,sopra_soglia=c.SopraSoglia,soglia_da_confermare_dal_proprietario=true};
    /// <summary>The one-line text of the coverage, used by the CSV header and the page.</summary>
    public static string FraseCopertura(CoperturaVerdetto c)=>"ore teoriche "+c.OreTeoriche.ToString(Inv)+", ore comparabili "+c.OreComparabili.ToString(Inv)+" (copertura oraria complessiva "+c.CoperturaOrariaPct.ToString("0.0",Inv)+" %, soglia "
        +c.SogliaComplessivaPct.ToString("0",Inv)+" % DA CONFERMARE DAL PROPRIETARIO, "+(c.SopraSoglia?"raggiunta":"NON raggiunta")+"); giorni contati "+c.GiorniContati.ToString(Inv)+" su "+c.GiorniTotali.ToString(Inv)
        +" ("+(c.CoperturaGiornalieraPct is null?Rapporto.NonCalcolabile:c.CoperturaGiornalieraPct.Value.ToString("0.0",Inv)+" %")+"); mesi contati "+c.MesiContati.ToString(Inv)+" su "+c.MesiTotali.ToString(Inv)
        +" ("+(c.CoperturaMensilePct is null?Rapporto.NonCalcolabile:c.CoperturaMensilePct.Value.ToString("0.0",Inv)+" %")+"); buchi "+c.BuchiNumero.ToString(Inv)+", il più lungo "+c.BuchoPiuLungoOre.ToString(Inv)
        +" ore"+(c.QuotaBucoMaggiorePct is null?"":" ("+c.QuotaBucoMaggiorePct.Value.ToString("0.0",Inv)+" % delle ore mancanti)")+"; osservazioni utili "+c.OsservazioniUtili.ToString(Inv);

    /// <summary>v0.4.43.2 (phase H.2, design 27.3) · The statistical conventions written next to the verdict (text only). A separate list: the «limiti» of v1 and v2 stay byte for byte as they were.</summary>
    public static readonly IReadOnlyList<string> Convenzioni=new[]{
        "Residuo d = misurato − modello, in kWh, per ogni periodo contato (mese o giorno): è la colonna «differenza» delle tabelle. n = periodi contati; positivo quando le misure stanno sopra il modello.",
        "NMBE = 100 · Σd / Σmisurato (divisore n, p = 0: è lo stesso numero con n e con la media). CV(RMSE) = 100 · RMSE / media del misurato. RMSE = √(Σd² / gradi di libertà). MAE = Σ|d| / n. Scarto medio (bias) = Σd / n. RMSE, MAE e bias sono solo riportati: non entrano in nessuna decisione.",
        "Gradi di libertà = n − p. «verdetto v1»: p = 0 (nessun parametro stimato), divisore n. «verdetto v2»: p = 1 (la media del misurato), divisore n − 1 per RMSE e CV(RMSE); NMBE resta con n. La scelta fra n, n − 1 e n − p segue la definizione dell'indicatore e del metodo, non una preferenza; la variante con n − 1 anche sul NMBE è una decisione aperta del proprietario.",
        "Intervalli di validità: almeno 3 mesi contati (limiti ±5 % e 15 %) oppure almeno 14 giorni contati (limiti ±10 % e 30 %, provvisori); media del misurato sopra zero; con n − 1 serve n ≥ 2. Fuori da questi intervalli il verdetto è «non calcolabile», mai un numero inventato.",
        "Le soglie si confrontano con i numeri non arrotondati in «verdetto v2» (in «verdetto v1» con quelli arrotondati a un decimale, come nella 0.4.42). Qualificazione della copertura: alta da 95 %, buona da 80 % a meno di 95 %, parziale con riserva da 50 % a meno di 80 %, insufficiente sotto il 50 %: proposta di progetto, non una norma, DA CONFERMARE DAL PROPRIETARIO."};

    public static object? QualificazioneJson(QualificazioneCopertura? q)=>q is null?null:new{
        metodo=q.Metodo,classe_complessiva=Analisi_Codice(q.ClasseComplessiva),classe_finale=Analisi_Codice(q.ClasseFinale),qualificazione=SwissFm.Analisi.Qualificazione.Nome(q.ClasseFinale),declassata=q.Declassata,
        regola=q.Regola,mesi_contati_insufficienti=q.MesiContatiInsufficienti,mesi_non_contati_insufficienti=q.MesiNonContatiInsufficienti??new List<string>(),mesi_senza_misure=q.MesiSenzaMisure??new List<string>(),mesi_marginali=q.MesiMarginali??new List<string>(),frase=q.Frase,
        classi=new[]{ClasseQualificazione.Alta,ClasseQualificazione.Buona,ClasseQualificazione.Parziale,ClasseQualificazione.Insufficiente}.Select(x=>new{codice=Analisi_Codice(x),nome=SwissFm.Analisi.Qualificazione.Nome(x),intervallo=SwissFm.Analisi.Qualificazione.Intervallo(x)}).ToList(),
        mesi=q.Mesi.Select(x=>new{nome=x.Nome,ore_teoriche=x.OreTeoriche,ore_comparabili=x.OreComparabili,copertura_pct=x.CoperturaPct,classe=Analisi_Codice(x.Classe),contato=x.Contato}).ToList(),
        giorni_per_classe=new{alta=q.GiorniPerClasse[ClasseQualificazione.Alta],buona=q.GiorniPerClasse[ClasseQualificazione.Buona],parziale=q.GiorniPerClasse[ClasseQualificazione.Parziale],insufficiente=q.GiorniPerClasse[ClasseQualificazione.Insufficiente]},
        copertura_per_ora_del_giorno_pct=q.PercentualePerOraDelGiorno,
        distribuzione_buchi=q.Buchi.Select(x=>new{fascia=x.Fascia,numero=x.Numero,ore=x.Ore}).ToList(),
        da_confermare_dal_proprietario=true};
    private static string Analisi_Codice(ClasseQualificazione c)=>SwissFm.Analisi.Qualificazione.Codice(c);

    /// <summary>v0.4.43.2 (phase H.1) · The coverage of each single pair «sensor of the model ↔ model»: the hours (of those the comparison reads) in which THAT sensor has a certain energy, and the hours in which all of them have (the ones the verdict uses).</summary>
    public static object CoppieCopertura(Modello m,RisultatoConfronto c,RisultatoVerdetto v)
    {
        int hours=c.OreSoloValide.Count;
        decimal P(int x)=>hours==0?0m:Math.Round(100m*x/hours,1,MidpointRounding.AwayFromZero);
        var list=new List<object>();
        for(int i=0;i<m.Sensori.Count&&i<c.OreMisuratePerSerie.Count;i++)
            list.Add(new{sensore=m.Sensori[i],modello=m.Codice,ore_teoriche=hours,ore_con_energia=c.OreMisuratePerSerie[i],copertura_pct=P(c.OreMisuratePerSerie[i]),classe=SwissFm.Analisi.Qualificazione.Codice(SwissFm.Analisi.Qualificazione.Classe(c.OreMisuratePerSerie[i],hours))});
        int both=c.OreSoloValide.Count(x=>x.MisuratoKwh is not null);
        return new{coppie=list,ore_con_tutte_le_serie=both,copertura_con_tutte_le_serie_pct=P(both),
            nota="Un'ora conta solo se OGNI sensore del modello ha un'energia certa: la copertura del verdetto è quella «con tutte le serie»; una coppia sola può essere meglio coperta."};
    }

    public static object Json(Modello m,RisultatoConfronto c,RisultatoVerdetto v)=>new{
        famiglia=Famiglie.Raffronto,metodo=v.Metodo,copertura=Copertura(v.Copertura),qualificazione_copertura=QualificazioneJson(v.Qualificazione),copertura_per_coppia=CoppieCopertura(m,c,v),convenzioni_statistiche=Convenzioni,su=Su,modello=RispostaAnalisi.ModelloDescrizione(m),
        @base=new{da_utc=RispostaAnalisi.Istante(v.DaUtc),a_utc=RispostaAnalisi.Istante(v.AUtc),ore_del_periodo=v.OreDelPeriodo,ore_usate=v.OreUsate,fuso="Europe/Zurich",
            ora_del_modello=c.Base.OraLegale?"legale":"solare",metodo_ore=c.Metodo},
        calcolabile=v.Esito!=EsitoVerdetto.NonCalcolabile,esito=Esito(v.Esito),parola=v.Parola,frase=v.Frase,base_del_giudizio=v.Base,provvisorio=v.Base=="giorno",
        mensile=Risoluzione(v.Mensile),giornaliero=Risoluzione(v.Giornaliera),
        versione_metodo=v.Metodo,mesi=v.Mesi.Select(Periodo).ToList(),giorni=v.Giorni.Select(Periodo).ToList(),
        indizi=v.Indizi.Select(i=>new{codice=i.Codice,frase=i.Frase}).ToList(),
        etichetta_indizi="indizi: non cambiano il verdetto",nota_finti=SensoriFinti.Riservato(m.Codice)?NotaFinti:null,
        arrotondamenti=Arrotondamenti,limiti=v.Limiti};

    /// <summary>A model whose file cannot be used now: the verdict is «non calcolabile» with the sentence; no number.</summary>
    public static object NonDisponibile(Modello m,DateTime da,DateTime a,string sentence,string? metodo=null)=>new{
        famiglia=Famiglie.Raffronto,metodo=metodo??Verdetto.MetodoV2,copertura=(object?)null,qualificazione_copertura=(object?)null,copertura_per_coppia=(object?)null,convenzioni_statistiche=Convenzioni,su=Su,modello=RispostaAnalisi.ModelloDescrizione(m),
        @base=new{da_utc=RispostaAnalisi.Istante(da),a_utc=RispostaAnalisi.Istante(a),ore_del_periodo=0,ore_usate=0,fuso="Europe/Zurich"},
        calcolabile=false,esito=Esito(EsitoVerdetto.NonCalcolabile),parola=Verdetto.ParolaNonCalcolabile,frase="Non calcolabile: "+sentence,base_del_giudizio="nessuna",provvisorio=false,
        mensile=(object?)null,giornaliero=(object?)null,mesi=Array.Empty<object>(),giorni=Array.Empty<object>(),indizi=Array.Empty<object>(),
        etichetta_indizi="indizi: non cambiano il verdetto",nota_finti=SensoriFinti.Riservato(m.Codice)?NotaFinti:null,arrotondamenti=Arrotondamenti,limiti=Verdetto.Limiti};

    private static string P(decimal? d)=>d is null?Rapporto.NonCalcolabile:d.Value.ToString("0.0",Inv)+" %";
    private static string Riga(params string?[] cells)=>string.Join(";",cells.Select(Rapporto.CellaSicura));

    /// <summary>
    /// The CSV of the table: the «# …» lines (title, model, period, method and version, family and its rule, verdict, the two resolutions, limits, hints), then one row for every month and
    /// every day: risoluzione;periodo;inizio_utc;fine_utc;parti;parti_usate;contato;misurato_kwh;modello_kwh;differenza_kwh;motivo. Raw numbers; «non calcolabile» where there is no number.
    /// </summary>
    public static string Csv(Modello m,RisultatoVerdetto v,DateTime adesso,bool finti)
    {
        var l=new List<string>();
        if(finti){l.Add("# "+SensoriFinti.FraseRapporto);l.Add("# "+NotaFinti);}
        l.Add("# Misure contro modello «"+m.Codice+"» ("+m.Nome+") - Raccoglitore dei sensori "+Program.Versione);
        l.Add("# Periodo: in UTC da "+RispostaAnalisi.Istante(v.DaUtc)+" a "+RispostaAnalisi.Istante(v.AUtc)+" (escluso); giorni e mesi in ora svizzera (Europe/Zurich)");
        l.Add("# Metodo: "+v.Metodo+" (su "+Su+"); versione del programma: "+Program.Versione);
        l.Add("# Prodotto il: "+RispostaAnalisi.Istante(adesso)+" (UTC)");
        if(v.Copertura is { } cop)l.Add("# Copertura: "+FraseCopertura(cop));
        if(v.Qualificazione is { } qual){l.Add("# Qualificazione copertura ("+qual.Metodo+"): "+SwissFm.Analisi.Qualificazione.Nome(qual.ClasseFinale)+". "+qual.Frase);
            if(qual.Regola!=SwissFm.Analisi.Qualificazione.NomeRegolaV1)l.Add("# Regola di qualificazione: "+qual.Regola+" (proposta di progetto, DA CONFERMARE DAL PROPRIETARIO; «qualificazione=v1» dà la regola della 0.4.43.2)");   // v0.4.43.3 (design 28): the line above is the one of 0.4.43.2
            l.Add("# Buchi per fascia: "+string.Join("; ",qual.Buchi.Select(b=>b.Fascia+" "+b.Numero.ToString(Inv)+" ("+b.Ore.ToString(Inv)+" ore)")));}
        l.Add("# Famiglia: raffronto. Regola: un giorno conta con almeno la metà delle sue ore con energia misurata certa, un mese con almeno la metà dei suoi giorni; misurato e modello sulle stesse ore.");
        l.Add("# Verdetto: "+v.Parola+" (base: "+v.Base+"). "+v.Frase);
        foreach(var r in new[]{v.Mensile,v.Giornaliera})
            l.Add("# "+(r.Risoluzione=="mese"?"Mesi":"Giorni")+": "+r.Parola+"; contati "+r.Contati.ToString(Inv)+" (minimo "+r.Minimo.ToString(Inv)+"); NMBE "+P(r.Metriche?.NmbePct)+" (limite +/-"+r.LimiteNmbePct.ToString("0",Inv)
                +" %); CV(RMSE) "+P(r.Metriche?.CvRmsePct)+" (limite "+r.LimiteCvRmsePct.ToString("0",Inv)+" %)"+(r.Provvisorio?"; limiti provvisori":""));
        foreach(var r in new[]{v.Mensile,v.Giornaliera})if(r.Metriche is { } mt)
            l.Add("# Indicatori "+(r.Risoluzione=="mese"?"mesi":"giorni")+" (solo riportati): n "+mt.N.ToString(Inv)+", gradi di libertà "+mt.GradiLiberta.ToString(Inv)+", parametri stimati "+mt.ParametriStimati.ToString(Inv)+", divisore "+mt.DivisoreCvRmse
                +", RMSE "+(K(mt.RmseKwh)??Rapporto.NonCalcolabile)+" kWh, MAE "+(K(mt.MaeKwh)??Rapporto.NonCalcolabile)+" kWh, scarto medio (bias) "+(K(mt.BiasKwh)??Rapporto.NonCalcolabile)+" kWh");
        foreach(var i in v.Indizi)l.Add("# Indizio (non cambia il verdetto): "+i.Frase);
        foreach(var x in v.Limiti)l.Add("# Limite: "+x);
        foreach(var x in Convenzioni)l.Add("# Convenzione: "+x);
        l.Add("# "+Arrotondamenti);
        // v0.4.42 (ST-1): every «# …» line is ONE safe cell (a model name with «;=…» must not open a cell that starts like a formula)
        for(int i=0;i<l.Count;i++)l[i]=Rapporto.RigaNota(l[i].Substring(2));
        l.Add(Riga("risoluzione","periodo","inizio_utc","fine_utc","parti","parti_usate","contato","misurato_kwh","modello_kwh","differenza_kwh","motivo"));
        void Add(string res,PeriodoVerdetto p)=>l.Add(Riga(res,p.Nome,RispostaAnalisi.Istante(p.DaUtc),RispostaAnalisi.Istante(p.AUtc),p.Parti.ToString(Inv),p.PartiUsate.ToString(Inv),p.Contato?"si":"no",
            K(p.MisuratoKwh)??Rapporto.NonCalcolabile,K(p.ModelloKwh)??Rapporto.NonCalcolabile,K(p.DifferenzaKwh)??Rapporto.NonCalcolabile,p.Motivo??""));
        foreach(var p in v.Mesi)Add("mese",p);
        foreach(var p in v.Giorni)Add("giorno",p);
        return string.Join("\n",l)+"\n";
    }

    /// <summary>
    /// v0.4.42 (correction cycle 1, SP-4) · The CSV of a model whose file cannot be used now: the same shape as <see cref="Csv"/> (the «# …» lines, one safe cell each, with the verdict «non calcolabile» and
    /// the reason, then the header row and no data row), answered with 200 like the JSON route. Never a number.
    /// </summary>
    public static string CsvNonDisponibile(Modello m,DateTime da,DateTime a,DateTime adesso,string sentence,bool finti)=>CsvNonDisponibile(m,da,a,adesso,sentence,finti,null);

    /// <summary>v0.4.43.1 · The same, with the named version of the method written in the verdict line («verdetto v1» when null).</summary>
    public static string CsvNonDisponibile(Modello m,DateTime da,DateTime a,DateTime adesso,string sentence,bool finti,string? metodo)
    {
        var l=new List<string>();
        if(finti){l.Add("# "+SensoriFinti.FraseRapporto);l.Add("# "+NotaFinti);}
        l.Add("# Misure contro modello «"+m.Codice+"» ("+m.Nome+") - Raccoglitore dei sensori "+Program.Versione);
        l.Add("# Periodo: in UTC da "+RispostaAnalisi.Istante(da)+" a "+RispostaAnalisi.Istante(a)+" (escluso); giorni e mesi in ora svizzera (Europe/Zurich)");
        l.Add("# Metodo: "+(metodo??Verdetto.MetodoV2)+" (su "+Su+"); versione del programma: "+Program.Versione);
        l.Add("# Prodotto il: "+RispostaAnalisi.Istante(adesso)+" (UTC)");
        l.Add("# Famiglia: raffronto. Regola: un giorno conta con almeno la metà delle sue ore con energia misurata certa, un mese con almeno la metà dei suoi giorni; misurato e modello sulle stesse ore.");
        l.Add("# Verdetto: "+Verdetto.ParolaNonCalcolabile+" (base: nessuna). Non calcolabile: "+sentence);
        foreach(var x in Verdetto.Limiti)l.Add("# Limite: "+x);
        l.Add("# "+Arrotondamenti);
        for(int i=0;i<l.Count;i++)l[i]=Rapporto.RigaNota(l[i].Substring(2));
        l.Add(Riga("risoluzione","periodo","inizio_utc","fine_utc","parti","parti_usate","contato","misurato_kwh","modello_kwh","differenza_kwh","motivo"));
        return string.Join("\n",l)+"\n";
    }

    public static async Task ScriviCsv(HttpContext ctx,string text,string code)
    {
        var bytes=new UTF8Encoding(false).GetBytes(text);
        ctx.Response.StatusCode=200;
        ctx.Response.ContentType="text/csv; charset=utf-8";
        ctx.Response.Headers["Content-Disposition"]="attachment; filename=\"verdetto-"+NomiFile.Sicuro(code)+".csv\"";
        ctx.Response.Headers["Cache-Control"]="no-store";
        ctx.Response.ContentLength=bytes.Length;
        await ctx.Response.Body.WriteAsync(bytes,ctx.RequestAborted);
    }
}
