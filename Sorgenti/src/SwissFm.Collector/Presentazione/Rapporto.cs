using SwissFm.Analisi;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Modelli;
using System.Globalization;
using System.Text;

namespace SwissFm.Collector.Presentazione;

// v0.4.32 · The CSV report from the command line (--rapporto): copertura.csv and superamenti.csv. UTF-8 without BOM, separator «;»,
// decimal point. Each file starts with «# …» lines that declare period, method and version, production date and the rule of certain data.
// It reads the Archivio and calls the library; it does not start the service.
public static class Rapporto
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public const string NonCalcolabile="non calcolabile";
    public const string RegolaDatiCerti="Regola dei dati certi: contano solo le letture valide; quelle da verificare e quelle rifiutate si contano ma non entrano in nessun calcolo, e sotto il "
        +"50 % di copertura i totali sono «non calcolabili» (mai uno zero).";

    // v0.4.33 · the rule of each of the other two families, written at the top of their files (v0.4.34, aspnet 3: each file declares ITS family and the rule of that family)
    public const string RegolaEscluse="Regola delle letture escluse: solo letture da verificare o rifiutate, con il motivo registrato all'arrivo (le scritte prima della 0.4.33 hanno «MOTIVO_NON_REGISTRATO»); "
        +"non entrano mai nei dati certi. Giorni e ore sono in ora svizzera. La mediana è il 50° percentile con il metodo del rango più vicino. Zero escluse è un risultato certo.";
    public const string RegolaRaffronto="Regola del raffronto: gli stessi calcoli fatti due volte, con le sole letture valide e con tutte le letture, e la differenza («effetto delle escluse»); "
        +"se uno dei due non è calcolabile la differenza è «non calcolabile».";

    // v0.4.39 (design 21.3, 21.5) · the rules written at the top of the new files
    public const string RegolaTotali="Totali: giorni e mesi di calendario interi in ora svizzera (un giorno del cambio dell'ora dura 23 o 25 ore). Contatore: somma degli aumenti certi fra due letture valide consecutive; "
        +"un calo non aggiunge nulla; un aumento fuori dal limite orario o con un calo nel mezzo non conta (vedi totali_esclusi.csv); un aumento a cavallo di un buco conta solo se il buco sta tutto dentro il periodo, "
        +"altrimenti è riferito a parte (colonne «a_cavallo»). Stato «parziale»: sotto il 50 % di copertura il numero scritto è ciò che si è trovato, non un totale. Valore del momento: minimo, media aritmetica e massimo delle letture valide.";
    public const string RegolaAumentiEsclusi="Regola degli aumenti esclusi: aumenti di un contatore che non contano nei dati certi, con il motivo (INCREMENTO_FUORI_LIMITE: ritmo orario fuori dal limite del sensore; "
        +"INCREMENTO_DOPO_CALO: il contatore è sceso fra le due letture valide; INDICE_IN_CALO: calo, azzeramento o sostituzione). Le letture non cambiano mai. Zero esclusi è un risultato certo.";
    public const string RegolaEventi="Eventi: gli episodi dei superamenti più vicini della pausa al precedente sono un solo evento; il tempo oltre soglia è la somma degli episodi. "
        +"Silenzio: nessuna lettura valida per più del limite del sensore. Sono risultati di analisi: il programma non manda avvisi.";

    /// <summary>Whole Swiss days: «da» from 00:00 of that day, «a» included (up to 00:00 of the next day). Null for the zone if none of the names exists.</summary>
    public static TimeZoneInfo? FusoSvizzero()
    {
        foreach(string id in new[]{"Europe/Zurich","W. Europe Standard Time"})
        {
            try{return TimeZoneInfo.FindSystemTimeZoneById(id);}
            catch(Exception ex) when(ex is TimeZoneNotFoundException or InvalidTimeZoneException){/* try the next name */}
        }
        return null;
    }
    private static DateTime MezzanotteUtc(TimeZoneInfo tz,DateTime day)
    {
        var local=DateTime.SpecifyKind(day.Date,DateTimeKind.Unspecified);
        if(tz.IsInvalidTime(local))local=local.AddHours(1);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(local,tz),DateTimeKind.Utc);
    }
    public static (DateTime DaUtc,DateTime AUtc) Giorni(TimeZoneInfo tz,DateTime primo,DateTime ultimo)=>(MezzanotteUtc(tz,primo),MezzanotteUtc(tz,ultimo.AddDays(1)));

    private static readonly System.Text.RegularExpressions.Regex Numero=new(@"^-?[0-9]+(\.[0-9]+)?$",System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.Compiled);
    /// <summary>
    /// v0.4.34 (minacce B4) · A TEXT cell that starts with «=», «+», «-», «@», a tab or a carriage return would be read as a formula by a spreadsheet: an apostrophe is put in front of
    /// it. A NUMBER (digits, an optional minus, an optional decimal point: what the program writes) is left as it is, so a negative value stays a number.
    /// Then the usual quoting for «;», quotes and line breaks.
    /// </summary>
    public static string CellaSicura(string? s)
    {
        s??="";
        if(s.Length>0&&(s[0] is '=' or '+' or '-' or '@' or '\t' or '\r')&&!Numero.IsMatch(s))s="'"+s;
        return s.IndexOfAny(new[]{';','"','\n','\r'})>=0?"\""+s.Replace("\"","\"\"")+"\"":s;
    }
    private static string Riga(params string?[] cells)=>string.Join(";",cells.Select(CellaSicura));
    /// <summary>
    /// v0.4.42 (correction cycle 1, ST-1) · A «# …» line of a CSV as ONE safe cell: control characters (tab, line breaks) become spaces, the text goes through <see cref="CellaSicura"/>
    /// (put between quotes when it holds «;», a quote or a line break), so a free text (a model name with «;=…») can never open a second cell that starts like a formula.
    /// «text» is what follows «# ».
    /// </summary>
    public static string RigaNota(string? text)=>CellaSicura("# "+new string((text??"").Select(c=>char.IsControl(c)?' ':c).ToArray()));
    private static string N(long n)=>n.ToString(Inv);
    private static string Pct(decimal? p)=>p is null?NonCalcolabile:p.Value.ToString("0.0",Inv);
    private static string Si(bool b)=>b?"si":"no";

    private static List<string> Intestazione(string titolo,string metodo,DateTime primo,DateTime ultimo,DateTime da,DateTime a,DateTime adesso,string famiglia,string regola)=>new()
    {
        "# "+titolo+" - Raccoglitore dei sensori "+Program.Versione,
        "# Periodo: dal "+primo.ToString("yyyy-MM-dd",Inv)+" al "+ultimo.ToString("yyyy-MM-dd",Inv)+" compreso (giorni interi, ora svizzera); in UTC da "+RispostaAnalisi.Istante(da)+" a "+RispostaAnalisi.Istante(a)+" (escluso)",
        "# Metodo: "+metodo+"; versione del programma: "+Program.Versione,
        "# Prodotto il: "+RispostaAnalisi.Istante(adesso)+" (UTC)",
        "# Famiglia: "+famiglia+". "+regola,   // v0.4.34 (aspnet 3): the family of THIS file and its own rule (not always the rule of the certain data)
    };

    /// <summary>
    /// v0.4.43 (design 25.2, corrected after the audit) · The explanation written in every file of a report after the «Prodotto il» line. It says only what holds: which parts are bound, what
    /// the program does when they changed, and what is NOT covered.
    /// </summary>
    public const string SpiegazioneIstantanea="le letture e gli scarti usati sono solo quelli registrati fino a questo punto; la configurazione dei sensori e i file dei modelli sono quelli di cui l'istantanea porta l'impronta; "
        +"«Prodotto il» è l'istante di riferimento, non l'ora in cui il file è stato scritto; rifatto con la stessa istantanea, il rapporto ha lo stesso contenuto, oppure il programma dice che l'archivio, la configurazione o un modello sono cambiati e non lo rifà; "
        +"non sono coperti: la versione del programma e delle sue regole di calcolo, i dati dei fusi orari del computer";
    /// <summary>Puts «# Istantanea: …» right after the line «# Prodotto il: …» (every file of a report has one; the columns are not touched).</summary>
    private static string ConIstantanea(string text,Istantanea i,IdentitaIstantanea identita)
    {
        const string stamp="# Prodotto il:";
        int at=text.IndexOf(stamp,StringComparison.Ordinal);
        if(at<0||(at>0&&text[at-1]!='\n'))return text;
        int end=text.IndexOf('\n',at);
        if(end<0)return text;
        return text[..(end+1)]+"# Istantanea: "+i.Testo+" ("+SpiegazioneIstantanea+")\n"+identita.Riga()+"\n"+text[(end+1)..];   // v0.4.43.1: the second line carries the identity «istantanea v2»
    }

    private static string D(decimal? d)=>d is null?NonCalcolabile:RispostaAnalisi.Kwh(d.Value);
    private static string P(decimal? d)=>d is null?NonCalcolabile:d.Value.ToString("0.0",Inv);
    private static string NomeSicuro(string code,HashSet<string> used)=>NomiFile.Univoco(code,used);   // v0.4.34 (minacce B6)

    /// <summary>Writes the files; returns the sentence to print. Throws nothing for a normal outcome.</summary>
    public static string Scrivi(Configurazione config,Archivio archive,string folder,DateTime primo,DateTime ultimo,TimeZoneInfo tz,DateTime adesso)
        =>Scrivi(config,archive,folder,primo,ultimo,tz,Fissa(config,archive,adesso));

    /// <summary>v0.4.43 (SP-1) · The snapshot of the archive «archive» at «adesso» with the fingerprints of the configuration and of the model files as they are now.</summary>
    public static Istantanea Fissa(Configurazione config,Archivio archive,DateTime adesso)=>FissaCon(config,archive,adesso,new RegistroModelli(config.ElencoModelli,null));

    /// <summary>v0.4.43 (cycle 2, N-5) · The same, with the model registry the report will use: the fingerprint of the models is the one of the bytes that registry read.</summary>
    public static Istantanea FissaCon(Configurazione config,Archivio archive,DateTime adesso,RegistroModelli registro)=>archive.Fissa(adesso,ImprontaRapporto.Configurazione(config),ImprontaRapporto.ModelliDa(config,registro));

    /// <summary>v0.4.43 (design 25.2) · The same, on a snapshot given from outside (for the comparison of the page, of the command and of a file on the same snapshot).</summary>
    public static string Scrivi(Configurazione config,Archivio archive,string folder,DateTime primo,DateTime ultimo,TimeZoneInfo tz,Istantanea istantanea,RegistroModelli? registro=null)
    {
        var (files,sentence)=Genera(config,archive,folder,primo,ultimo,tz,istantanea,registro);
        Directory.CreateDirectory(folder);
        var utf8=new UTF8Encoding(false);
        foreach(var (name,text) in files)File.WriteAllText(Path.Combine(folder,name),text,utf8);
        return sentence;
    }

    /// <summary>
    /// v0.4.35 (design 17) · The same CSV files as <see cref="Scrivi"/>, as text in memory (name, content): the page packs them in a zip («Scarica il rapporto»). «registro» is the model registry in
    /// force (null: read from the files); «ct» stops the work when the page is closed.
    /// </summary>
    public static (List<(string Nome,string Testo)> File,string Frase) Genera(Configurazione config,Archivio archive,string folder,DateTime primo,DateTime ultimo,TimeZoneInfo tz,DateTime adesso,
        RegistroModelli? registro,CancellationToken ct=default)
    {
        registro??=new RegistroModelli(config.ElencoModelli,null);   // one registry for the snapshot and for the report (cycle 2, N-5)
        return Genera(config,archive,folder,primo,ultimo,tz,FissaCon(config,archive,adesso,registro),registro,ct);
    }

    /// <summary>
    /// v0.4.43 (design 25.2, G00-C05, E11) · ONE snapshot for the whole report: the only «adesso» is <c>istantanea.AdessoUtc</c> (written in «Prodotto il»: it is the reference instant of the
    /// snapshot, not the time the file was written), every read of every sensor adds «id ≤ cut», and every file carries the line «# Istantanea: …». Two reports of the same period on the same
    /// snapshot have the same content, whichever way they are made (page, command) and whatever arrives meanwhile.
    /// </summary>
    public static (List<(string Nome,string Testo)> File,string Frase) Genera(Configurazione config,Archivio archive,string folder,DateTime primo,DateTime ultimo,TimeZoneInfo tz,Istantanea istantanea,
        RegistroModelli? registro,CancellationToken ct=default)
    {
        var (f,s,_)=GeneraConIdentita(config,archive,folder,primo,ultimo,tz,istantanea,registro,ct);
        return (f,s);
    }

    /// <summary>
    /// v0.4.43.1 (design 26.2) · The same, and the identity «istantanea v2» of the report (written in the second line of every file; the caller writes it as «istantanea.json»). «identita», if the caller
    /// already worked it out for this snapshot and period, is used as it is (it is not computed twice).
    /// </summary>
    public static (List<(string Nome,string Testo)> File,string Frase,IdentitaIstantanea Identita) GeneraConIdentita(Configurazione config,Archivio archive,string folder,DateTime primo,DateTime ultimo,TimeZoneInfo tz,Istantanea istantanea,
        RegistroModelli? registro,CancellationToken ct=default,IdentitaIstantanea? identita=null)
    {
        var adesso=istantanea.AdessoUtc;
        var (da,a)=Giorni(tz,primo,ultimo);
        registro??=new RegistroModelli(config.ElencoModelli,null);
        // v0.4.43 (cycle 2, N-5) · the models of the snapshot are the ones this registry holds NOW; «Cambi» counts the contents it will have read by the end (A, then B, then A again counts too)
        if(ImprontaRapporto.ModelliDa(config,registro)!=istantanea.ImprontaModelli)
            throw new IstantaneaCambiataException("La configurazione dei sensori o un file di modello è cambiato mentre si faceva il rapporto: il rapporto non è stato scritto. Rifarlo.");
        identita??=IdentitaIstantanea.Costruisci(config,archive,registro,istantanea,primo,ultimo,da,a);
        long changes0=registro.Cambi();
        var service=new ServizioAnalisi(archive,registro,tz){Istantanea=istantanea};
        var cov=new List<string>();
        var sup=new List<string>();
        cov.AddRange(Intestazione("Rapporto di copertura dei dati",Regole.MetodoCopertura,primo,ultimo,da,a,adesso,"dati certi",RegolaDatiCerti));
        sup.AddRange(Intestazione("Rapporto dei superamenti di soglia",Regole.MetodoSuperamenti+" (su "+Regole.MetodoCopertura+")",primo,ultimo,da,a,adesso,"dati certi",RegolaDatiCerti));
        cov.Add(Riga("codice","nome","locale","unita","intervallo_atteso_secondi","periodo_utile_da_utc","periodo_utile_a_utc","letture_valide","letture_da_verificare","letture_rifiutate",
            "quota_escluse_pct","copertura_pct","classe","buchi_numero","buchi_durata_secondi","sensore_muto","muto_da_utc","calcolabile","motivo","letture_con_ora_di_arrivo","letture_ora_non_registrata"));
        sup.Add(Riga("codice","nome","soglia","nome_soglia","confronto","valore_soglia","unita","riga","inizio_utc","fine_utc","durata_secondi","estremo","letture","chiuso_da_buco",
            "in_corso","parziale","episodi","episodi_brevi_esclusi","copertura_pct","nota","letture_con_ora_di_arrivo","letture_ora_non_registrata"));
        foreach(var s in config.Sensori)
        {
            var r=service.Analizza(s,da,a,adesso,null,ct);
            var c=r.Copertura;
            cov.Add(Riga(s.Codice,s.Nome,s.Locale,s.Unita,N(s.IntervalloAttesoSecondi),RispostaAnalisi.Istante(c.Base.DaUtc),RispostaAnalisi.Istante(c.Base.AUtc),N(c.LettureValide),
                N(c.Escluse.DaVerificare),N(c.Escluse.Rifiutate),c.QuotaEscluse is null?"":c.QuotaEscluse.Value.ToString("0.0",Inv),Pct(c.CoperturaPct),
                c.Classe is null?NonCalcolabile:Regole.NomeClasse(c.Classe.Value),c.Calcolabile?N(c.NumeroBuchi):NonCalcolabile,c.Calcolabile?N(c.DurataTotaleBuchiSecondi):NonCalcolabile,
                Si(c.Muto),c.MutoDaUtc is null?"":RispostaAnalisi.Istante(c.MutoDaUtc.Value),Si(c.Calcolabile),c.Motivo??"",N(c.Base.Ora.Arrivo),N(c.Base.Ora.NonRegistrata)));
            foreach(var (t,x) in r.Soglie)
            {
                string value=Archivio.Decimale(t.ValoreMilli);
                foreach(var e in x.Episodi)
                    sup.Add(Riga(s.Codice,s.Nome,t.Codice,t.Nome,t.Confronto,value,s.Unita,"episodio",RispostaAnalisi.Istante(e.InizioUtc),RispostaAnalisi.Istante(e.FineUtc),N(e.DurataSecondi),
                        e.EstremoMilli is long m?Archivio.Decimale(m):"",N(e.Letture),Si(e.ChiusoDaBuco),Si(e.InCorso),Si(x.Parziale),"","",Pct(x.Base.CoperturaPct),
                        x.Parziale?"parziale: copertura sotto il "+N(Regole.CoperturaMinimaPct)+" %":"",N(x.Base.Ora.Arrivo),N(x.Base.Ora.NonRegistrata)));
                sup.Add(Riga(s.Codice,s.Nome,t.Codice,t.Nome,t.Confronto,value,s.Unita,"totale","","",
                    x.TempoOltreSogliaSecondi is long total?N(total):NonCalcolabile,"","","","",Si(x.Parziale),
                    x.TotaleEpisodi is int n?N(n):NonCalcolabile,N(x.EpisodiBrevi),Pct(x.Base.CoperturaPct),x.Motivo??"",N(x.Base.Ora.Arrivo),N(x.Base.Ora.NonRegistrata)));
            }
        }
        // ---- v0.4.33 · family «letture escluse»: escluse.csv (long format: one value per row) ----
        var exc=new List<string>();
        exc.AddRange(Intestazione("Rapporto delle letture escluse",Regole.MetodoEscluse,primo,ultimo,da,a,adesso,"letture escluse",RegolaEscluse));
        exc.Add(Riga("codice","nome","unita","sezione","chiave","valore"));
        foreach(var s in config.Sensori)
        {
            var r=service.Escluse(s,da,a,adesso,ct);
            void Add(string section,string key,string? value)=>exc.Add(Riga(s.Codice,s.Nome,s.Unita,section,key,value));
            if(!r.Calcolabile){Add("totale","calcolabile","no");Add("totale","motivo",r.Motivo);continue;}
            Add("totale","calcolabile","si");Add("totale","letture_totali",N(r.LettureTotali));Add("totale","letture_valide",N(r.LettureValide));Add("totale","escluse",N(r.Escluse));
            Add("totale","letture_con_ora_di_arrivo",N(r.Base.Ora.Arrivo));Add("totale","letture_ora_non_registrata",N(r.Base.Ora.NonRegistrata));
            Add("totale","da_verificare",N(r.DaVerificare));Add("totale","rifiutate",N(r.Rifiutate));Add("totale","quota_escluse_pct",r.QuotaEscluse is null?NonCalcolabile:r.QuotaEscluse.Value.ToString("0.0",Inv));
            foreach(var (m,n) in r.PerMotivo)Add("per_motivo",m,N(n));
            foreach(var g in r.PerGiorno)Add("per_giorno",g.Giorno,N(g.Escluse));
            for(int h=0;h<r.PerOra.Count;h++)Add("per_ora",h.ToString("00",Inv),N(r.PerOra[h]));
            if(r.SeriePiuLunga is { } x){Add("serie_piu_lunga","numero",N(x.Numero));Add("serie_piu_lunga","inizio_utc",RispostaAnalisi.Istante(x.InizioUtc));Add("serie_piu_lunga","fine_utc",RispostaAnalisi.Istante(x.FineUtc));}
            else Add("serie_piu_lunga","numero","0");
            if(r.MinimoMilli is long mn){Add("valori","minimo",Archivio.Decimale(mn));Add("valori","massimo",Archivio.Decimale(r.MassimoMilli!.Value));Add("valori","mediano",Archivio.Decimale(r.MedianoMilli!.Value));}
        }
        var sc=service.Scarti(da,a,adesso,ct);
        void AddScarto(string section,string key,long n)=>exc.Add(Riga("","messaggi scartati","",section,key,N(n)));
        AddScarto("scarti_totale","messaggi",sc.Totale);
        foreach(var (m,n) in sc.PerMotivo)AddScarto("scarti_per_motivo",m,n);
        foreach(var g in sc.PerGiorno)AddScarto("scarti_per_giorno",g.Giorno,g.Totale);

        // ---- family «raffronto»: raffronto.csv ----
        var raf=new List<string>();
        raf.AddRange(Intestazione("Rapporto del raffronto solo valide / tutte le letture",Regole.MetodoRaffronto+" (su "+Regole.MetodoCopertura+" e "+Regole.MetodoSuperamenti+")",primo,ultimo,da,a,adesso,"raffronto",RegolaRaffronto));
        raf.Add(Riga("codice","nome","oggetto","misura","solo_valide","tutte_le_letture","effetto_delle_escluse"));
        foreach(var s in config.Sensori)
        {
            var r=service.Raffronta(s,da,a,adesso,null,ct);
            var c=r.Copertura;
            void Row(string obj,string measure,string v,string t,string e)=>raf.Add(Riga(s.Codice,s.Nome,obj,measure,v,t,e));
            Row("copertura","copertura_pct",Pct(c.SoloValide.CoperturaPct),Pct(c.Tutte.CoperturaPct),c.Effetto.Punti is null?NonCalcolabile:c.Effetto.Punti.Value.ToString("0.0",Inv));
            Row("copertura","tempo_coperto_secondi",c.SoloValide.Calcolabile?N(c.SoloValide.TempoCopertoSecondi):NonCalcolabile,c.Tutte.Calcolabile?N(c.Tutte.TempoCopertoSecondi):NonCalcolabile,
                c.Effetto.TempoCopertoSecondi is long tc?N(tc):NonCalcolabile);
            Row("copertura","letture_con_ora_di_arrivo",N(c.SoloValide.Base.Ora.Arrivo),N(c.Tutte.Base.Ora.Arrivo),"");
            foreach(var (t,x) in r.Soglie)
            {
                Row(t.Codice,"tempo_oltre_soglia_secondi",x.SoloValide.TempoOltreSogliaSecondi is long v?N(v):NonCalcolabile,x.Tutte.TempoOltreSogliaSecondi is long w?N(w):NonCalcolabile,
                    x.Effetto.TempoOltreSogliaSecondi is long e?N(e):NonCalcolabile);
                Row(t.Codice,"episodi",x.SoloValide.TotaleEpisodi is int v2?N(v2):NonCalcolabile,x.Tutte.TotaleEpisodi is int w2?N(w2):NonCalcolabile,x.Effetto.Episodi is int e2?N(e2):NonCalcolabile);
            }
        }

        // ---- v0.4.39 (design 21.3, 21.5) · four more files, each with the header of ITS family: totali.csv (dati certi), totali_esclusi.csv (letture escluse),
        // totali_raffronto.csv (raffronto), eventi.csv (dati certi: the events of «superamenti v2» and the silences). Days of the period and the WHOLE months it touches. ----
        var tot=new List<string>();var tex=new List<string>();var tra=new List<string>();var eve=new List<string>();
        tot.AddRange(Intestazione("Rapporto dei totali per giorno e per mese",Regole.MetodoTotali+" (aumenti: "+Regole.MetodoContatore+") e "+Regole.MetodoMinMediaMax+" (su "+Regole.MetodoCopertura+")",primo,ultimo,da,a,adesso,"dati certi",RegolaDatiCerti));
        tot.Add("# "+RegolaTotali);
        tex.AddRange(Intestazione("Rapporto degli aumenti esclusi dei contatori",Regole.MetodoContatore,primo,ultimo,da,a,adesso,"letture escluse",RegolaAumentiEsclusi));
        tra.AddRange(Intestazione("Rapporto del raffronto dei totali: solo valide / tutte le letture",Regole.MetodoRaffronto+" (su "+Regole.MetodoTotali+" e "+Regole.MetodoMinMediaMax+")",primo,ultimo,da,a,adesso,"raffronto",RegolaRaffronto));
        eve.AddRange(Intestazione("Rapporto degli eventi di soglia e dei silenzi",Regole.MetodoEventi+" (su "+Regole.MetodoSuperamenti+") e "+Regole.MetodoSilenzio,primo,ultimo,da,a,adesso,"dati certi",RegolaDatiCerti));
        eve.Add("# "+RegolaEventi);
        tot.Add(Riga("codice","nome","unita","tipo","passo","periodo","da_utc","a_utc","stato","copertura_pct","totale","minimo","media","massimo","letture_o_aumenti","a_cavallo_numero","a_cavallo_somma","nota"));
        tex.Add(Riga("codice","nome","unita","passo","periodo","motivo","numero","somma"));
        tra.Add(Riga("codice","nome","unita","tipo","passo","periodo","misura","solo_valide","tutte_le_letture","effetto_delle_escluse"));
        eve.Add(Riga("codice","nome","oggetto","riga","inizio_utc","fine_utc","durata_secondi","tempo_oltre_soglia_secondi","episodi","estremo","in_corso","parziale","numero","nota"));
        string Stato(bool ok,bool partial)=>ok?"calcolabile":partial?"parziale":NonCalcolabile;
        string Mv(long? m)=>m is long x?Archivio.Decimale(x):NonCalcolabile;
        foreach(var s in config.Sensori)
        {
            foreach(var step in new[]{PassoPeriodo.Giorno,PassoPeriodo.Mese})
            {
                string stepName=step==PassoPeriodo.Mese?"mese":"giorno";
                var x=service.Totali(s,da,a,adesso,step,ct);
                if(x.Valide is { } v&&x.Tutte is { } t)
                {
                    for(int k=0;k<v.Periodi.Count;k++)
                    {
                        var p=v.Periodi[k];var q=t.Periodi[k];
                        tot.Add(Riga(s.Codice,s.Nome,s.Unita,"contatore",stepName,p.Periodo,RispostaAnalisi.Istante(p.DaUtc),RispostaAnalisi.Istante(p.AUtc),Stato(p.Calcolabile,p.Parziale),Pct(p.CoperturaPct),
                            p.Calcolabile?Mv(p.TotaleMilli):p.Parziale?Archivio.Decimale(p.TrovatoMilli):NonCalcolabile,"","","",N(p.AumentiContati),N(p.ACavallo),Archivio.Decimale(p.ACavalloMilli),p.Motivo??""));
                        void Ex(string reason,int n,long? sum){if(n>0)tex.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,p.Periodo,reason,N(n),sum is long y?Archivio.Decimale(y):""));}
                        Ex(MotiviEsclusione.IncrementoFuoriLimite,p.FuoriLimite,p.FuoriLimiteMilli);Ex(MotiviEsclusione.IncrementoDopoCalo,p.DopoCalo,p.DopoCaloMilli);Ex(MotiviEsclusione.IndiceInCalo,p.Cali,null);
                        void Cmp(string measure,string a1,string a2,string e)=>tra.Add(Riga(s.Codice,s.Nome,s.Unita,"contatore",stepName,p.Periodo,measure,a1,a2,e));
                        Cmp("totale",Mv(p.TotaleMilli),Mv(q.TotaleMilli),Mv(SwissFm.Analisi.Raffronto.EffettoMilli(p.TotaleMilli,q.TotaleMilli)));
                        Cmp("copertura_pct",Pct(p.CoperturaPct),Pct(q.CoperturaPct),"");
                        Cmp("cali",N(p.Cali),N(q.Cali),"");
                        Cmp("aumenti_fuori_limite",N(p.FuoriLimite),N(q.FuoriLimite),"");
                    }
                    // zero is a certain result: one row for each reason and step, also when nothing was excluded
                    tex.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,"tutti",MotiviEsclusione.IncrementoFuoriLimite,N(v.Periodi.Sum(p=>p.FuoriLimite)),Archivio.Decimale(v.Periodi.Sum(p=>p.FuoriLimiteMilli))));
                    tex.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,"tutti",MotiviEsclusione.IncrementoDopoCalo,N(v.Periodi.Sum(p=>p.DopoCalo)),Archivio.Decimale(v.Periodi.Sum(p=>p.DopoCaloMilli))));
                    tex.Add(Riga(s.Codice,s.Nome,s.Unita,stepName,"tutti",MotiviEsclusione.IndiceInCalo,N(v.Periodi.Sum(p=>p.Cali)),""));
                }
                else if(x.StatValide is { } sv&&x.StatTutte is { } st)
                {
                    for(int k=0;k<sv.Periodi.Count;k++)
                    {
                        var p=sv.Periodi[k];var q=st.Periodi[k];
                        tot.Add(Riga(s.Codice,s.Nome,s.Unita,"valore",stepName,p.Periodo,RispostaAnalisi.Istante(p.DaUtc),RispostaAnalisi.Istante(p.AUtc),Stato(p.Calcolabile,p.Parziale),Pct(p.CoperturaPct),"",
                            p.Calcolabile?Mv(p.MinimoMilli):p.Parziale?Mv(p.MinimoTrovatoMilli):NonCalcolabile,Mv(p.MediaMilli),p.Calcolabile?Mv(p.MassimoMilli):p.Parziale?Mv(p.MassimoTrovatoMilli):NonCalcolabile,
                            N(p.Letture),"","",p.Motivo??""));
                        void Cmp(string measure,string a1,string a2,string e)=>tra.Add(Riga(s.Codice,s.Nome,s.Unita,"valore",stepName,p.Periodo,measure,a1,a2,e));
                        Cmp("media",Mv(p.MediaMilli),Mv(q.MediaMilli),Mv(SwissFm.Analisi.Raffronto.EffettoMilli(p.MediaMilli,q.MediaMilli)));
                        Cmp("minimo",Mv(p.MinimoMilli),Mv(q.MinimoMilli),"");
                        Cmp("massimo",Mv(p.MassimoMilli),Mv(q.MassimoMilli),"");
                        Cmp("letture",N(p.Letture),N(q.Letture),"");
                    }
                }
            }
            var an=service.Analizza(s,da,a,adesso,null,ct);
            foreach(var (t,r) in an.Soglie)
            {
                var ev=SwissFm.Analisi.Eventi.Calcola(r,t.PausaMinuti);
                foreach(var e in ev.Eventi)
                    eve.Add(Riga(s.Codice,s.Nome,t.Codice,"evento",RispostaAnalisi.Istante(e.InizioUtc),RispostaAnalisi.Istante(e.FineUtc),N(e.DurataSecondi),N(e.TempoOltreSogliaSecondi),N(e.Episodi),
                        e.EstremoMilli is long m?Archivio.Decimale(m):"",Si(e.InCorso),Si(ev.Parziale),"",ev.Parziale?"parziale: copertura sotto il "+N(Regole.CoperturaMinimaPct)+" %":""));
                eve.Add(Riga(s.Codice,s.Nome,t.Codice,"totale_eventi","","","",ev.TempoOltreSogliaSecondi is long tt?N(tt):NonCalcolabile,"","","",Si(ev.Parziale),ev.TotaleEventi is int n?N(n):NonCalcolabile,
                    "pausa "+N(t.PausaMinuti)+" min; durata minima "+N(t.DurataMinimaMinuti)+" min"+(ev.Motivo is null?"":"; "+ev.Motivo)));
            }
            if(an.Silenzio is { } z)
            {
                foreach(var e in z.Elenco)eve.Add(Riga(s.Codice,s.Nome,"silenzio","silenzio",RispostaAnalisi.Istante(e.InizioUtc),RispostaAnalisi.Istante(e.FineUtc),N(e.DurataSecondi),"","","",Si(e.InCorso),"no","",""));
                eve.Add(Riga(s.Codice,s.Nome,"silenzio","totale_silenzi","","",z.Calcolabile?N(z.DurataTotaleSecondi):NonCalcolabile,"","","","","no",z.Calcolabile?N(z.Numero):NonCalcolabile,
                    "nessuna lettura valida per più di "+N(z.SogliaSecondi/60)+" min"+(z.SogliaPredefinita?" (12 volte l'intervallo atteso)":"")+(z.Motivo is null?"":"; "+z.Motivo)+(z.Elenco.Count<z.Numero?"; elencati i primi "+N(z.Elenco.Count):"")));
            }
        }

        // ---- v0.4.41 (design 23.6) · three more files, ONLY when the configuration has links (a configuration without links gives the files of before): bilancio.csv
        // (dati certi), bilancio_raffronto.csv (raffronto), coerenza.csv (raffronto), each with the header of ITS family ----
        bool trees=config.Sensori.Any(s=>s.Padre is not null),pairs=config.Sensori.Any(s=>s.ContatoreAssociato is not null);
        var bil=new List<string>();var bra=new List<string>();var coe=new List<string>();
        if(trees||pairs)
        {
            bil.AddRange(Intestazione("Rapporto del bilancio dei contatori (principale, sottocontatori, resto)",SwissFm.Analisi.Bilancio.Metodo+" (su "+Regole.MetodoTotali+", "+Albero.Metodo+")",primo,ultimo,da,a,adesso,"dati certi",RegolaDatiCerti));
            bil.Add("# "+Collegare.RegolaBilancio);
            bra.AddRange(Intestazione("Rapporto del raffronto del bilancio: solo valide / tutte le letture",Regole.MetodoRaffronto+" (su "+SwissFm.Analisi.Bilancio.Metodo+")",primo,ultimo,da,a,adesso,"raffronto",RegolaRaffronto));
            coe.AddRange(Intestazione("Rapporto della coerenza fra potenza e contatore dello stesso circuito",SwissFm.Analisi.Coerenza.Metodo+" (su "+Regole.MetodoTotali+")",primo,ultimo,da,a,adesso,"raffronto",RegolaRaffronto));
            coe.Add("# "+Collegare.RegolaCoerenza);
            Collegare.RigheRapporto(service,config.Sensori,da,a,adesso,bil,bra,coe,ct);
        }
        var files=new List<(string,string)>
        {
            ("copertura.csv",string.Join("\n",cov)+"\n"),("superamenti.csv",string.Join("\n",sup)+"\n"),
            ("escluse.csv",string.Join("\n",exc)+"\n"),("raffronto.csv",string.Join("\n",raf)+"\n"),
            ("totali.csv",string.Join("\n",tot)+"\n"),("totali_esclusi.csv",string.Join("\n",tex)+"\n"),
            ("totali_raffronto.csv",string.Join("\n",tra)+"\n"),("eventi.csv",string.Join("\n",eve)+"\n"),
        };

        var extra=new List<string>();
        if(trees){files.Add(("bilancio.csv",string.Join("\n",bil)+"\n"));files.Add(("bilancio_raffronto.csv",string.Join("\n",bra)+"\n"));extra.Add("bilancio.csv");extra.Add("bilancio_raffronto.csv");}
        if(pairs){files.Add(("coerenza.csv",string.Join("\n",coe)+"\n"));extra.Add("coerenza.csv");}
        // ---- family «raffronto» with the model: confronto_<codice>.csv, the declared limits in the «#» lines at the top ----
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var m in config.ElencoModelli)
        {
            var lines=new List<string>();
            lines.AddRange(Intestazione("Confronto con il modello «"+m.Codice+"»",Regole.MetodoConfronto,primo,ultimo,da,a,adesso,"raffronto",RegolaRaffronto));
            lines.Add(RigaNota("Modello: "+m.Nome+" (file "+RispostaAnalisi.NomeFile(m.FileScritto)+", colonna "+m.Colonna+", ora del modello "+(m.Legale?"legale":"solare")+"; sensori: "+string.Join(", ",m.Sensori)+")"));   // v0.4.42 (ST-1): free text, one safe cell
            lines.Add("# Metodo dello scarto orario: misurato meno modello, per ogni ora usata; percentili con il metodo del rango più vicino (nessuna interpolazione); la mediana è il 50° percentile; media e scarti in kWh con tre decimali, percentuali con un decimale.");
            foreach(string limit in Regole.LimitiConfronto)lines.Add("# Limite: "+limit);
            var (res,error)=service.Confronta(m,config,da,a,adesso,ct);
            if(res is null){lines.Add(RigaNota("Non calcolabile: "+error));}
            else
            {
                lines.Add("# Base: "+N(res.Base.OreDelPeriodo)+" ore intere nel periodo; ore con almeno una lettura esclusa: "+N(res.OreConEscluse)
                    +"; letture con l'ora di arrivo (non del sensore): "+N(res.Base.Ora.Arrivo)+"; con l'ora non registrata: "+N(res.Base.Ora.NonRegistrata));
                lines.Add(Riga("riga","giorno","calcolo","gruppo","ore_usate","ore_del_periodo","stato","misurato_kwh","modello_kwh","scarto_kwh","scarto_pct","media_kwh","mediana_kwh","p10_kwh","p90_kwh","ore_sopra_il_modello","ore_sotto_il_modello"));
                string State(bool ok,bool partial)=>ok?"calcolabile":partial?"parziale":NonCalcolabile;
                foreach(var serie in new[]{res.SoloValide,res.Tutte})
                {
                    var t=serie.Totale??serie.TotaleParziale;
                    lines.Add(Riga("totale","",serie.Etichetta,"",N(serie.OreUsate),N(serie.OreDelPeriodo),State(serie.Calcolabile,serie.Parziale),t is null?"":D(t.MisuratoKwh),t is null?"":D(t.ModelloKwh),t is null?"":D(t.ScartoKwh),t is null?"":P(t.ScartoPct),"","","","","",""));
                    foreach(var g in serie.PerGiorno)
                    {
                        var gt=g.Totale??g.Parziale;
                        lines.Add(Riga("giorno",g.Giorno,serie.Etichetta,"",N(g.OreUsate),N(g.OreDelGiorno),State(g.Calcolabile,g.Totale is null&&g.Parziale is not null),gt is null?"":D(gt.MisuratoKwh),gt is null?"":D(gt.ModelloKwh),gt is null?"":D(gt.ScartoKwh),gt is null?"":P(gt.ScartoPct),"","","","","",""));
                    }
                    foreach(var (group,st) in new[]{("ore_usate",serie.Scarto.OreUsate),("ore_senza_escluse",serie.Scarto.OreSenzaEscluse),("ore_con_escluse",serie.Scarto.OreConEscluse)})
                        lines.Add(Riga("scarto_orario","",serie.Etichetta,group,N(st.Ore),"","","","","","",st.Ore==0?"":D(st.Media),st.Ore==0?"":D(st.Mediana),st.Ore==0?"":D(st.P10),st.Ore==0?"":D(st.P90),N(st.OreSopra),N(st.OreSotto)));
                }
                var ef=res.Effetto;
                lines.Add(Riga("effetto_delle_escluse","","tutte le letture meno solo valide","",ef.OreUsate is int eo?N(eo):NonCalcolabile,"",ef.Calcolabile?"calcolabile":NonCalcolabile,"","",ef.ScartoKwh is null?NonCalcolabile:D(ef.ScartoKwh),ef.ScartoPctPunti is null?NonCalcolabile:P(ef.ScartoPctPunti),"","","","","",""));
            }
            files.Add(("confronto_"+NomeSicuro(m.Codice,names)+".csv",string.Join("\n",lines)+"\n"));
        }
        // v0.4.43 (SP-1) · the configuration and the model files must still be the ones of the snapshot: a change while the report was made would mix two states, so nothing is returned
        if(ImprontaRapporto.Configurazione(config)!=istantanea.ImprontaConfigurazione||ImprontaRapporto.ModelliDa(config,registro)!=istantanea.ImprontaModelli||registro.Cambi()!=changes0)
            throw new IstantaneaCambiataException("La configurazione dei sensori o un file di modello è cambiato mentre si faceva il rapporto: il rapporto non è stato scritto. Rifarlo.");
        return (files.Select(f=>(f.Item1,ConIstantanea(f.Item2,istantanea,identita))).ToList(),"Scritti copertura.csv, superamenti.csv, escluse.csv, raffronto.csv, totali.csv, totali_esclusi.csv, totali_raffronto.csv, eventi.csv"+(extra.Count>0?", "+string.Join(", ",extra):"")+(config.ElencoModelli.Count>0?" e "+N(config.ElencoModelli.Count)+(config.ElencoModelli.Count==1?" file di confronto":" file di confronto"):"")
            +" ("+N(config.Sensori.Count)+(config.Sensori.Count==1?" sensore":" sensori")+") nella cartella "+folder,identita);
    }
}
