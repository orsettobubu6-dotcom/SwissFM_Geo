using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Modelli;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SwissFm.Collector.Presentazione;

/// <summary>
/// v0.4.43.1 (design 26.2, phase C) · The IDENTITY of a report snapshot, format «istantanea v2»: everything that tells WHAT a report was made from, in one place. It is written in the file
/// «istantanea.json» of the report (zip and folder) and, in one line, in the header of every CSV file. The text form of the snapshot of 0.4.43 («archivio:id:id:id:impronta:impronta@istante») is NOT
/// changed and is still the parameter «--istantanea» / «istantanea»; this record adds what that text does not carry: the interval of the report, the last reading included, the version of every
/// algorithm used, the version of the data schema, the logical fingerprint of the data and the program that made it.
/// «Elaborato» is the instant of the snapshot (the reference instant), never the wall clock when the file was written: two reports of one snapshot have the SAME identity, byte for byte, in the JSON.
/// </summary>
public sealed record IdentitaIstantanea(
    string Formato,string TestoIstantanea,string Programma,string ArchivioId,
    string GiornoDa,string GiornoA,string DaUtc,string AUtc,
    long? UltimaLetturaId,string? UltimaLetturaCodice,string? UltimaLetturaOsservata,string? UltimaLetturaRicevuta,string? UltimoIstanteOsservato,long UltimoIdScarti,long MinimoIdScarti,
    string ImprontaConfigurazione,string ImprontaModelli,IReadOnlyList<(string Codice,string File,string Sha256)> Modelli,
    IReadOnlyList<string> Algoritmi,string ImprontaSchema,string VersioneImprontaLogica,
    string VersioneImprontaDati,long RigheLetture,long RigheScarti,string ImprontaDati,string ElaboratoUtc,bool OrologioDiProva=false)
{
    public const string FormatoCorrente="istantanea v2";
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public const int MaxByte=65536;

    /// <summary>The words that say what «reproducible» means here, written in the file (design 26.2).</summary>
    public const string FraseRiproducibilita="Riproducibilità LOGICA: con la stessa istantanea, la stessa configurazione, gli stessi file dei modelli e le stesse versioni degli algoritmi, i file CSV hanno lo stesso contenuto, "
        +"byte per byte, e questo file è identico. NON è promessa l'uguaglianza binaria dello zip: la compressione dipende dalla versione di .NET e dalla libreria che la fa.";

    /// <summary>The versions of the algorithms a report uses: the named definitions of the library, in a fixed order; the ones of the links between sensors only if the configuration has links.</summary>
    public static IReadOnlyList<string> AlgoritmiDelRapporto(Configurazione c)
    {
        var list=new List<string>
        {
            SwissFm.Analisi.Regole.MetodoCopertura,SwissFm.Analisi.Regole.MetodoSuperamenti,SwissFm.Analisi.Regole.MetodoEscluse,SwissFm.Analisi.Regole.MetodoRaffronto,
            SwissFm.Analisi.Regole.MetodoTotali,SwissFm.Analisi.Regole.MetodoContatore,SwissFm.Analisi.Regole.MetodoMinMediaMax,SwissFm.Analisi.Regole.MetodoEventi,SwissFm.Analisi.Regole.MetodoSilenzio
        };
        if(c.ElencoModelli.Count>0)list.Add(SwissFm.Analisi.Regole.MetodoConfronto);
        if(c.Sensori.Any(s=>s.Padre is not null)){list.Add(SwissFm.Analisi.Albero.Metodo);list.Add(SwissFm.Analisi.Bilancio.Metodo);}
        if(c.Sensori.Any(s=>s.ContatoreAssociato is not null))list.Add(SwissFm.Analisi.Coerenza.Metodo);
        return list;
    }

    /// <summary>Builds the identity of a snapshot for a report of the days «primo»…«ultimo» (UTC bounds «da»…«a»): reads the archive in read-only mode (nothing is written).</summary>
    public static IdentitaIstantanea Costruisci(Configurazione config,Archivio archive,RegistroModelli registro,Istantanea i,DateTime primo,DateTime ultimo,DateTime da,DateTime a,bool orologioDiProva=false)
    {
        var (last,latest)=ImprontaDatiRapporto.UltimaInclusa(archive,i);
        var data=ImprontaDatiRapporto.Calcola(archive,i,da,a);
        var models=config.ElencoModelli.OrderBy(m=>m.Codice,StringComparer.Ordinal).Select(m=>(m.Codice,RispostaAnalisi.NomeFile(m.FileScritto),registro.ImprontaDi(m))).ToList();
        return new IdentitaIstantanea(FormatoCorrente,i.Testo,Program.Versione,i.ArchivioId,primo.ToString("yyyy-MM-dd",Inv),ultimo.ToString("yyyy-MM-dd",Inv),RispostaAnalisi.Istante(da),RispostaAnalisi.Istante(a),
            last?.Id,last?.Codice,last?.OsservataUtc,last?.RicevutaUtc,latest,i.UltimoIdScarti,i.MinimoIdScarti,i.ImprontaConfigurazione,i.ImprontaModelli,models,
            AlgoritmiDelRapporto(config),ImprontaDatiRapporto.ImprontaSchema(archive),Copia.VersioneImpronta,ImprontaDatiRapporto.Versione,data.Letture,data.Scarti,data.Hash,RispostaAnalisi.Istante(i.AdessoUtc),orologioDiProva);
    }

    /// <summary>The one line written after «# Istantanea» in every CSV file of the report.</summary>
    public string Riga()=>"# Identità dell'istantanea ("+Formato+")"+(OrologioDiProva?" - ATTENZIONE: OROLOGIO DI PROVA, l'istante di riferimento non è l'ora vera, questo rapporto non è un rapporto di produzione":"")+": archivio "+ArchivioId+", intervallo "+GiornoDa+" … "+GiornoA+" (in UTC da "+DaUtc+" a "+AUtc+", escluso), ultima lettura inclusa: "
        +(UltimaLetturaId is null?"nessuna":"numero "+UltimaLetturaId.Value.ToString(Inv)+", osservata "+UltimaLetturaOsservata)+", impronta della configurazione "+ImprontaConfigurazione+", impronta dei modelli "+ImprontaModelli
        +", algoritmi: "+string.Join(", ",Algoritmi)+", schema dei dati "+ImprontaSchema+", impronta dei dati ("+VersioneImprontaDati+") "+ImprontaDati+" su "+RigheLetture.ToString(Inv)+" letture e "+RigheScarti.ToString(Inv)
        +" scarti, elaborato (UTC) "+ElaboratoUtc+", programma "+Programma+", il dettaglio è in istantanea.json";

    /// <summary>The JSON of the file «istantanea.json»: fixed order of the fields, two spaces, a line feed at the end. Same snapshot, same bytes.</summary>
    public string Json(bool finti=false)
    {
        using var ms=new MemoryStream();
        using(var w=new Utf8JsonWriter(ms,new JsonWriterOptions{Indented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}))
        {
            w.WriteStartObject();
            w.WriteString("formato",Formato);
            w.WriteString("istantanea",TestoIstantanea);
            w.WriteBoolean("sensori_finti",finti);
            w.WriteBoolean("orologio_di_prova",OrologioDiProva);
            w.WriteString("programma",Programma);
            w.WriteString("elaborato_utc",ElaboratoUtc);
            w.WriteStartObject("archivio");
            w.WriteString("id",ArchivioId);
            w.WriteString("schema_dati_impronta",ImprontaSchema);
            w.WriteString("impronta_logica_versione",VersioneImprontaLogica);
            w.WriteEndObject();
            w.WriteStartObject("intervallo");
            w.WriteString("giorno_da",GiornoDa);w.WriteString("giorno_a",GiornoA);w.WriteString("fuso","Europe/Zurich");w.WriteString("da_utc",DaUtc);w.WriteString("a_utc_escluso",AUtc);
            w.WriteEndObject();
            w.WriteStartObject("ultima_lettura_inclusa");
            if(UltimaLetturaId is long id){w.WriteNumber("id",id);w.WriteString("codice",UltimaLetturaCodice);w.WriteString("osservata_utc",UltimaLetturaOsservata);w.WriteString("ricevuta_utc",UltimaLetturaRicevuta);}
            else w.WriteNull("id");
            if(UltimoIstanteOsservato is null)w.WriteNull("ultimo_istante_osservato_utc");else w.WriteString("ultimo_istante_osservato_utc",UltimoIstanteOsservato);
            w.WriteNumber("ultimo_id_scarti",UltimoIdScarti);w.WriteNumber("minimo_id_scarti",MinimoIdScarti);
            w.WriteEndObject();
            w.WriteStartObject("configurazione");w.WriteString("impronta",ImprontaConfigurazione);w.WriteEndObject();
            w.WriteStartObject("modelli");
            w.WriteString("impronta",ImprontaModelli);
            w.WriteStartArray("elenco");
            foreach(var (code,file,sha) in Modelli){w.WriteStartObject();w.WriteString("codice",code);w.WriteString("file",file);w.WriteString("sha256",sha);w.WriteEndObject();}
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteStartArray("algoritmi");foreach(string x in Algoritmi)w.WriteStringValue(x);w.WriteEndArray();
            w.WriteStartObject("dati");
            w.WriteString("impronta_versione",VersioneImprontaDati);w.WriteNumber("righe_letture",RigheLetture);w.WriteNumber("righe_scarti",RigheScarti);w.WriteString("impronta",ImprontaDati);
            w.WriteEndObject();
            w.WriteString("riproducibilita",FraseRiproducibilita);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray())+"\n";
    }

    private static string? S(JsonElement e,string name)=>e.TryGetProperty(name,out var p)&&p.ValueKind==JsonValueKind.String?p.GetString():null;
    private static long? L(JsonElement e,string name)=>e.TryGetProperty(name,out var p)&&p.ValueKind==JsonValueKind.Number&&p.TryGetInt64(out var v)?v:null;

    /// <summary>Reads the text of an «istantanea.json». On a problem: null and ONE sentence (never an exception). A format that is not «istantanea v2» is refused with its name.</summary>
    public static IdentitaIstantanea? Analizza(string? text,out string? errore)
    {
        errore=null;
        const string Forma="Il file dell'identità dell'istantanea non è leggibile: deve essere l'«istantanea.json» di un rapporto (formato «istantanea v2»).";
        if(string.IsNullOrWhiteSpace(text)||Encoding.UTF8.GetByteCount(text)>MaxByte){errore=Forma;return null;}
        try
        {
            using var doc=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=8});
            var r=doc.RootElement;
            if(r.ValueKind!=JsonValueKind.Object){errore=Forma;return null;}
            string? fmt=S(r,"formato");
            if(fmt!=FormatoCorrente){errore=fmt is null?Forma:"Il formato dell'identità («"+(fmt.Length>40?fmt[..40]:fmt)+"») non è quello che questo programma legge («"+FormatoCorrente+"»).";return null;}
            string? snap=S(r,"istantanea"),prog=S(r,"programma"),elab=S(r,"elaborato_utc");
            if(snap is null||prog is null||elab is null||!r.TryGetProperty("archivio",out var a)||!r.TryGetProperty("intervallo",out var iv)||!r.TryGetProperty("ultima_lettura_inclusa",out var ul)
                ||!r.TryGetProperty("configurazione",out var cf)||!r.TryGetProperty("modelli",out var mo)||!r.TryGetProperty("algoritmi",out var al)||al.ValueKind!=JsonValueKind.Array||!r.TryGetProperty("dati",out var da)){errore=Forma;return null;}
            var models=new List<(string,string,string)>();
            if(mo.TryGetProperty("elenco",out var el)&&el.ValueKind==JsonValueKind.Array)foreach(var m in el.EnumerateArray())models.Add((S(m,"codice")??"",S(m,"file")??"",S(m,"sha256")??""));
            var algos=new List<string>();foreach(var x in al.EnumerateArray())if(x.ValueKind==JsonValueKind.String)algos.Add(x.GetString()!);
            string? id=S(a,"id"),from=S(iv,"giorno_da"),to=S(iv,"giorno_a"),fromUtc=S(iv,"da_utc"),toUtc=S(iv,"a_utc_escluso"),cfg=S(cf,"impronta"),mod=S(mo,"impronta"),schema=S(a,"schema_dati_impronta"),logical=S(a,"impronta_logica_versione"),dv=S(da,"impronta_versione"),dh=S(da,"impronta");
            if(id is null||from is null||to is null||fromUtc is null||toUtc is null||cfg is null||mod is null||schema is null||logical is null||dv is null||dh is null){errore=Forma;return null;}
            return new IdentitaIstantanea(fmt,snap,prog,id,from,to,fromUtc,toUtc,L(ul,"id"),S(ul,"codice"),S(ul,"osservata_utc"),S(ul,"ricevuta_utc"),S(ul,"ultimo_istante_osservato_utc"),L(ul,"ultimo_id_scarti")??0,L(ul,"minimo_id_scarti")??0,
                cfg,mod,models,algos,schema,logical,dv,L(da,"righe_letture")??0,L(da,"righe_scarti")??0,dh,elab,r.TryGetProperty("orologio_di_prova",out var op)&&op.ValueKind==JsonValueKind.True);
        }
        catch(JsonException){errore=Forma;return null;}
    }

    /// <summary>
    /// Compares the identity of an EARLIER report («this») with the identity the program works out now for the same snapshot and the same period («ora»). Returns the sentences that say why the earlier
    /// report cannot be made again with the same content (empty: it can). Version of the program and schema fingerprint are NOT reasons (said apart by <see cref="Note"/>): what decides is the
    /// archive, the period, the configuration, the models, the algorithms and the data.
    /// </summary>
    public List<string> Differenze(IdentitaIstantanea ora)
    {
        var l=new List<string>();
        if(!string.Equals(ArchivioId,ora.ArchivioId,StringComparison.Ordinal))l.Add("l'archivio non è lo stesso (identità "+ArchivioId+" prima, "+ora.ArchivioId+" adesso: un archivio ripristinato da una copia ha un'identità nuova)");
        if(GiornoDa!=ora.GiornoDa||GiornoA!=ora.GiornoA)l.Add("il periodo non è lo stesso (era "+GiornoDa+" … "+GiornoA+")");
        if(ImprontaConfigurazione!=ora.ImprontaConfigurazione)l.Add("la configurazione dei sensori è cambiata");
        if(ImprontaModelli!=ora.ImprontaModelli)l.Add("un file di modello è cambiato");
        if(!Algoritmi.SequenceEqual(ora.Algoritmi,StringComparer.Ordinal))
            l.Add("le versioni degli algoritmi sono cambiate ("+string.Join(", ",Algoritmi.Except(ora.Algoritmi))+" → "+string.Join(", ",ora.Algoritmi.Except(Algoritmi))+")");
        if(VersioneImprontaDati!=ora.VersioneImprontaDati)l.Add("la definizione dell'impronta dei dati è cambiata ("+VersioneImprontaDati+" → "+ora.VersioneImprontaDati+")");
        else if(ImprontaDati!=ora.ImprontaDati)l.Add("i dati sotto l'istantanea non sono più gli stessi (impronta dei dati diversa: "+RigheLetture.ToString(Inv)+" letture e "+RigheScarti.ToString(Inv)+" scarti prima, "
            +ora.RigheLetture.ToString(Inv)+" e "+ora.RigheScarti.ToString(Inv)+" adesso)");
        return l;
    }
    /// <summary>What differs but does not stop a repetition: said so that nobody believes it is covered.</summary>
    public List<string> Note(IdentitaIstantanea ora)
    {
        var l=new List<string>();
        if(Programma!=ora.Programma)l.Add("versione del programma: "+Programma+" prima, "+ora.Programma+" adesso (la versione del programma non è coperta: contano le versioni degli algoritmi)");
        if(ImprontaSchema!=ora.ImprontaSchema)l.Add("lo schema dei dati dell'archivio è cambiato (una migrazione ha aggiunto colonne o tabelle); le righe, per l'impronta dei dati, sono le stesse");
        return l;
    }
}
