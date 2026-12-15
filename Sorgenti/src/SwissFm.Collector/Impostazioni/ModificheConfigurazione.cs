using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SwissFm.Collector.Impostazioni;

/// <summary>v0.4.35 · A change asked from the page that cannot even be put in the file (wrong type, missing field): one sentence and the field of the form that is wrong.</summary>
public sealed class ModificaNonValida(string frase,string? campo):Exception(frase)
{
    public string? Campo{get;}=campo;
}

/// <summary>v0.4.35 (design 16.9) · One entry of the list «Tipo di misura» of the form: it sets the unit AND the kind together. «Altro…» (id «altro») leaves both to choose.</summary>
public sealed record TipoDiMisura(string Id,string Nome,string Unita,string Tipo);

/// <summary>
/// v0.4.35 (design 16) · The PURE side of changing the configuration from the page: the view for the page (never a password or a key), the choices in Italian, the code proposed from a
/// name, the merge of a change into the JSON of the file WITHOUT losing the fields the page does not manage, the mapping of a sentence of the validation to a field of the form, the
/// rotation of the dated copies and the text of the register of changes. No file, no clock, no network: tried by ContractChecks (V0435Checks1). The validation itself is NOT here: it is
/// <see cref="LettoreConfigurazione.Analizza"/>, the same as for the file (CODING_STANDARDS 6).
/// </summary>
public static class ModificheConfigurazione
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public const int CopieDaTenere=20;

    // ---------------- the choices of the form, in Italian (16.9); the file keeps the codes ----------------
    public static readonly IReadOnlyList<TipoDiMisura> TipiDiMisura=new[]
    {
        new TipoDiMisura("co2","CO₂ (ppm)","ppm","INSTANT"),
        new TipoDiMisura("temperatura","Temperatura (°C)","C","INSTANT"),
        new TipoDiMisura("umidita","Umidità (%)","pct","INSTANT"),
        new TipoDiMisura("potenza","Potenza (kW)","kW","INSTANT"),
        new TipoDiMisura("energia","Contatore di energia (kWh)","kWh","CUMULATIVE"),
        new TipoDiMisura("acqua","Contatore d'acqua (m³)","m3","CUMULATIVE"),
        new TipoDiMisura("acceso","Acceso/spento","bool","STATE"),
        new TipoDiMisura("altro","Altro…","",""),
    };
    public static readonly IReadOnlyList<(string Codice,string Nome)> NomiUnita=new[]
    {
        ("kWh","kilowattora (kWh)"),("kW","kilowatt (kW)"),("W","watt (W)"),("m3","metri cubi (m³)"),("L","litri (L)"),("L/h","litri all'ora (L/h)"),("m3/h","metri cubi all'ora (m³/h)"),
        ("C","gradi Celsius (°C)"),("K","kelvin (K)"),("Pa","pascal (Pa)"),("ppm","parti per milione (ppm)"),("pct","percentuale (%)"),("h","ore (h)"),("count","numero (conteggio)"),
        ("bool","acceso/spento (0 o 1)"),("mm","millimetri (mm)"),("degdays","gradi-giorno"),
    };
    public static readonly IReadOnlyList<(string Codice,string Nome)> NomiTipi=new[]
    {
        ("INSTANT","valore del momento"),("CUMULATIVE","contatore che sale"),("STATE","acceso/spento"),
    };
    /// <summary>The id of the entry of the list that matches a unit and a kind (the one the form selects for an existing sensor), «altro» when none does.</summary>
    public static string TipoDiMisuraDi(string unit,string kind)=>TipiDiMisura.FirstOrDefault(t=>t.Id!="altro"&&t.Unita==unit&&t.Tipo==kind)?.Id??"altro";

    // ---------------- the code proposed from a name ----------------
    private static string Senza(char ch)=>ch switch
    {
        'à' or 'á' or 'â' or 'ä' or 'ã' or 'å' or 'À' or 'Á' or 'Â' or 'Ä' or 'Ã' or 'Å'=>"A",
        'è' or 'é' or 'ê' or 'ë' or 'È' or 'É' or 'Ê' or 'Ë'=>"E",
        'ì' or 'í' or 'î' or 'ï' or 'Ì' or 'Í' or 'Î' or 'Ï'=>"I",
        'ò' or 'ó' or 'ô' or 'ö' or 'õ' or 'Ò' or 'Ó' or 'Ô' or 'Ö' or 'Õ'=>"O",
        'ù' or 'ú' or 'û' or 'ü' or 'Ù' or 'Ú' or 'Û' or 'Ü'=>"U",
        'ç' or 'Ç'=>"C",'ñ' or 'Ñ'=>"N",
        '₀'=>"0",'₁'=>"1",'₂'=>"2",'₃'=>"3",'₄'=>"4",'₅'=>"5",'₆'=>"6",'₇'=>"7",'₈'=>"8",'₉'=>"9",
        '²'=>"2",'³'=>"3",'¹'=>"1",
        _=>char.IsAsciiLetterOrDigit(ch)?char.ToUpperInvariant(ch).ToString():"-"
    };
    /// <summary>
    /// «CO₂ sala riunioni» → «CO2-SALA-RIUNIONI»: capital letters and digits of the name without accents, every other run of signs becomes one «-», at most 40 characters. A name with
    /// nothing usable gives «SENSORE». If the code is already used («existing»), «-2», «-3»… is added. The result always passes the rule of the codes of the file.
    /// </summary>
    public static string ProponiCodice(string? name,IEnumerable<string>? existing=null)
    {
        var sb=new StringBuilder();
        foreach(char ch in (name??"").Trim())
        {
            string s=Senza(ch);
            if(s=="-"){if(sb.Length>0&&sb[^1]!='-')sb.Append('-');}
            else sb.Append(s);
        }
        string code=sb.ToString().Trim('-');
        if(code.Length>40)code=code[..40].TrimEnd('-');
        if(code.Length==0)code="SENSORE";
        // v0.4.40 (design 22.3, rule 3) · the prefix of the invented sensors is reserved: a name that would give it gets «S-» in front
        if(SwissFm.Analisi.SensoriFinti.Riservato(code)){code="S-"+code;if(code.Length>40)code=code[..40].TrimEnd('-');}
        var used=new HashSet<string>(existing??Array.Empty<string>(),StringComparer.Ordinal);
        string result=code;
        for(int n=2;used.Contains(result);n++)result=code+"-"+n.ToString(Inv);
        return result;
    }

    // ---------------- the view for the page: NEVER a password or a key ----------------
    /// <summary>
    /// The configuration as the page needs it. The password is only «password_impostata»: true/false; the key of the page is only «chiave_impostata». Nothing else secret exists in the
    /// configuration (the models are files, the consents are booleans).
    /// </summary>
    public static object Vista(Configurazione c)
    {
        var possibleParents=Collegamenti.PadriPossibiliPerTutti(c.Sensori);
        var sensors=c.Sensori.Select(s=>
        {
            var e=c.Stime.FirstOrDefault(x=>x.CodiceCo2==s.Codice);
            return (object)new
            {
                codice=s.Codice,nome=s.Nome,indirizzo=s.Indirizzo,valore=s.Valore,unita=s.Unita,tipo=s.Tipo,tipo_di_misura=TipoDiMisuraDi(s.Unita,s.Tipo),
                intervallo_minimo_secondi=s.IntervalloMinimo,locale=s.Locale,in_servizio_dal=s.InServizioDal?.ToString("yyyy-MM-dd",Inv)??"",intervallo_atteso_secondi=s.IntervalloAttesoSecondi,
                soglie=s.ElencoSoglie.Select(t=>new{codice=t.Codice,nome=t.Nome,confronto=t.Confronto,valore=ArchivioDati.Archivio.Decimale(t.ValoreMilli),durata_minima_minuti=t.DurataMinimaMinuti,pausa_minuti=t.PausaMinuti}).ToList(),
                stima=e is null?null:new{volume_m3=e.VolumeM3,ricambi_ora=e.RicambiOra},
                // v0.4.39 (design 21.7) · the new optional fields, as texts for the form (empty = not set)
                limite_orario_min=s.LimiteOrarioMinMilli is long lmin?ArchivioDati.Archivio.Decimale(lmin):"",limite_orario_max=s.LimiteOrarioMaxMilli is long lmax?ArchivioDati.Archivio.Decimale(lmax):"",
                silenzio_minuti=s.SilenzioMinuti is int sm?sm.ToString(Inv):"",
                risoluzione_esatta=s.RisoluzioneEsatta?.ToString(Inv)??"",
                // v0.4.41 (design 23.6, 23.7) · the links, as texts for the form (empty = not set), and the choices that are valid for THIS sensor (decided here, by the rule of the validation)
                padre=s.Padre??"",resto_massimo_percento=s.RestoMassimoPct is decimal rm?rm.ToString("0.#",Inv):"",contatore_associato=s.ContatoreAssociato??"",zona=s.Zona,
                padri_possibili=possibleParents[s.Codice].Select(x=>new{codice=x.Codice,nome=x.Nome}).ToList(),
                contatori_possibili=Collegamenti.ContatoriPossibili(c.Sensori,s.Codice).Select(x=>new{codice=x.Codice,nome=x.Nome}).ToList()
            };
        }).ToList();
        return new
        {
            punto=new{impostato=c.Punto.Impostato,indirizzo=c.Punto.Indirizzo,porta=c.Punto.Porta,utente=c.Punto.Utente,password_impostata=c.Punto.Password.Length>0,tls=c.Punto.Tls,nome_cliente=c.Punto.NomeCliente},
            ascolto=new{indirizzo=c.Ascolto.Indirizzo,porta=c.Ascolto.Porta,chiave_impostata=c.Ascolto.Chiave.Length>0},
            sensori=sensors,
            modelli=c.ElencoModelli.Count,
            tipi_di_misura=TipiDiMisura.Select(t=>new{id=t.Id,nome=t.Nome,unita=t.Unita,tipo=t.Tipo}).ToList(),
            unita=NomiUnita.Select(u=>new{codice=u.Codice,nome=u.Nome}).ToList(),
            tipi=NomiTipi.Select(u=>new{codice=u.Codice,nome=u.Nome}).ToList(),
            // v0.4.41 (design 23.6) · for the form of a NEW sensor: the counters that may be its main counter, by unit; the energy counters free for a power sensor; the zones in use
            collegamenti=new{
                livelli_massimi=SwissFm.Analisi.Albero.ProfonditaMassima,
                padri_per_unita=c.Sensori.Where(x=>x.Contatore).Select(x=>x.Unita).Distinct().ToDictionary(u=>u,u=>Collegamenti.PadriPerNuovo(c.Sensori,u).Select(x=>new{codice=x.Codice,nome=x.Nome}).ToList()),
                contatori_liberi=Collegamenti.ContatoriPossibili(c.Sensori,null).Select(x=>new{codice=x.Codice,nome=x.Nome}).ToList(),
                zone=Collegamenti.Zone(c.Sensori)},
        };
    }

    // ---------------- reading the file as a JSON tree (the fields that are not managed are kept as they are) ----------------
    /// <summary>The skeleton of a file for a computer that has none: what the empty configuration is, written with the names of the file.</summary>
    public static JsonObject Scheletro()=>new()
    {
        ["punto_di_raccolta"]=new JsonObject{["indirizzo"]="",["porta"]=1883,["utente"]="",["password"]="",["tls"]=false,["nome_cliente"]=""},
        ["ascolto"]=new JsonObject{["indirizzo"]="localhost",["porta"]=Configurazione.PortaPredefinita(),["chiave"]=""},
        ["sensori"]=new JsonArray(),
        ["stime_occupanti"]=new JsonArray(),
        ["modelli"]=new JsonArray(),
    };
    /// <summary>The JSON tree of the text of the file (comments and trailing commas allowed, as the file allows them); null if it is not a JSON object.</summary>
    public static JsonObject? Albero(string text)
    {
        try{return JsonNode.Parse(text,null,new JsonDocumentOptions{AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip,MaxDepth=16}) as JsonObject;}
        catch(JsonException){return null;}
    }
    private static readonly JsonSerializerOptions Scrittura=new(){WriteIndented=true,NewLine="\n",Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    /// <summary>The file text: indented, readable, the same names of the fields.</summary>
    public static string Testo(JsonObject root)=>root.ToJsonString(Scrittura).Replace("\r\n","\n").Replace("\n",Environment.NewLine)+Environment.NewLine;

    // ---------------- reading the fields of a request ----------------
    private static JsonNode? Campo(JsonObject o,string name)=>o.TryGetPropertyValue(name,out var v)?v:null;
    private static string Testo(JsonObject o,string name,string? def=null)
    {
        var v=Campo(o,name);
        if(v is null)return def??"";
        if(v is JsonValue jv&&jv.TryGetValue<string>(out var s))return s;
        throw new ModificaNonValida("Il campo non è un testo.",name);
    }
    private static bool Booleano(JsonObject o,string name,bool def)
    {
        var v=Campo(o,name);
        if(v is null)return def;
        if(v is JsonValue jv&&jv.TryGetValue<bool>(out var b))return b;
        throw new ModificaNonValida("Il campo deve essere sì o no.",name);
    }
    /// <summary>A whole number, from a JSON number or from a text of digits typed in the form.</summary>
    private static int Intero(JsonObject o,string name,int? def,string field)
    {
        var v=Campo(o,name);
        if(v is null){if(def is not null)return def.Value;throw new ModificaNonValida("Scrivere un numero intero.",field);}
        if(v is JsonValue jv)
        {
            if(jv.TryGetValue<int>(out var i))return i;
            if(jv.TryGetValue<string>(out var s)){s=s.Trim();if(s.Length==0&&def is not null)return def.Value;if(int.TryParse(s,NumberStyles.AllowLeadingSign,Inv,out i))return i;}
        }
        throw new ModificaNonValida("Scrivere un numero intero (senza decimali).",field);
    }
    private static decimal Decimale(JsonObject o,string name,string field)
    {
        var v=Campo(o,name);
        if(v is JsonValue jv)
        {
            if(jv.TryGetValue<decimal>(out var d))return d;
            if(jv.TryGetValue<string>(out var s)&&decimal.TryParse(s.Trim().Replace(',','.'),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Inv,out d))return d;
        }
        throw new ModificaNonValida("Scrivere un numero (punto per i decimali).",field);
    }

    // ---------------- the three changes ----------------
    private static JsonObject Blocco(JsonObject root,string name)
    {
        if(root[name] is JsonObject o)return o;
        var n=new JsonObject();root[name]=n;return n;
    }
    private static JsonArray Elenco(JsonObject root,string name)
    {
        if(root[name] is JsonArray a)return a;
        var n=new JsonArray();root[name]=n;return n;
    }

    /// <summary>
    /// The collection point: address, port, user, password, TLS. «password_azione»: «mantieni» (default), «sostituisci» (the text of «password»), «togli». A password sent without an action
    /// replaces. Returns the line for the register of the changes (no password in it).
    /// </summary>
    public static string ImpostaPunto(JsonObject root,JsonObject request)
    {
        string host=Testo(request,"indirizzo").Trim();
        if(host.Length==0)throw new ModificaNonValida("Scrivere l'indirizzo del punto di raccolta (per esempio localhost, oppure l'indirizzo del computer che lo gestisce).","indirizzo");
        int port=Intero(request,"porta",1883,"porta");
        string user=Testo(request,"utente").Trim();
        bool tls=Booleano(request,"tls",false);
        var point=Blocco(root,"punto_di_raccolta");
        string action=Testo(request,"password_azione","");
        string typed=Testo(request,"password");
        if(action.Length==0)action=typed.Length>0?"sostituisci":"mantieni";
        if(action is not ("mantieni" or "sostituisci" or "togli"))throw new ModificaNonValida("Scegliere se mantenere, sostituire o togliere la password.","password");
        string password=action switch{"sostituisci"=>typed,"togli"=>"",_=>point["password"] is JsonValue pv&&pv.TryGetValue<string>(out var old)?old:""};
        if(action=="sostituisci"&&typed.Length==0)throw new ModificaNonValida("Scrivere la nuova password, oppure scegliere di toglierla.","password");
        string client=Campo(request,"nome_cliente") is null?(point["nome_cliente"] is JsonValue cv&&cv.TryGetValue<string>(out var oc)?oc:""):Testo(request,"nome_cliente").Trim();
        var fresh=new JsonObject{["indirizzo"]=host,["porta"]=port,["utente"]=user,["password"]=password,["tls"]=tls,["nome_cliente"]=client};
        root["punto_di_raccolta"]=fresh;
        return "Punto di raccolta cambiato: indirizzo "+host+", porta "+port.ToString(Inv)+", TLS "+(tls?"sì":"no")+", utente "+(user.Length>0?"impostato":"non impostato")
            +", password "+(action switch{"sostituisci"=>"sostituita","togli"=>"tolta",_=>password.Length>0?"non cambiata":"non impostata"});
    }

    /// <summary>
    /// Adds a sensor («nuovo» true) or changes one (the code is its identity and never changes). The estimate of the people present («stima», an object or null) is part of the sensor.
    /// Returns the line for the register. «existingCodes» are the codes already in the file (for the code proposed when none is given).
    /// </summary>
    public static string ImpostaSensore(JsonObject root,JsonObject request,bool isNew,out string code)
    {
        var sensors=Elenco(root,"sensori");
        var existing=sensors.OfType<JsonObject>().Select(s=>s["codice"] is JsonValue v&&v.TryGetValue<string>(out var c)?c:"").ToList();
        string name=Testo(request,"nome").Trim();
        string id=Testo(request,"codice").Trim();   // a local copy: an «out» parameter cannot be used inside the lambdas below
        if(isNew)
        {
            if(name.Length==0)throw new ModificaNonValida("Scrivere il nome del sensore, come lo si vuole leggere nella pagina.","nome");
            if(id.Length==0)id=ProponiCodice(name,existing);
        }
        else if(id.Length==0)throw new ModificaNonValida("Manca il codice del sensore da modificare.",null);
        var target=sensors.OfType<JsonObject>().FirstOrDefault(s=>s["codice"] is JsonValue v&&v.TryGetValue<string>(out var c)&&c==id);
        if(!isNew&&target is null)throw new ModificaNonValida("Sensore non trovato: ricaricare la pagina.",null);
        if(name.Length==0)name=id;

        // unit and kind: from the list «Tipo di misura» (sets both), or typed for «Altro…»
        string typeId=Testo(request,"tipo_di_misura","altro");
        string unit,kind;
        var chosen=TipiDiMisura.FirstOrDefault(t=>t.Id==typeId&&t.Id!="altro");
        if(chosen is not null){unit=chosen.Unita;kind=chosen.Tipo;}
        else{unit=Testo(request,"unita").Trim();kind=Testo(request,"tipo","INSTANT").Trim();if(kind.Length==0)kind="INSTANT";}

        // The strict resolution is in the source unit: do not carry it across a unit change implicitly.
        if(target?["risoluzione_esatta"] is JsonNode && Testo(target!,"unita")!=unit)
            throw new ModificaNonValida("Risoluzione esatta presente: aggiornare esplicitamente la configurazione prima di cambiare unità.","unita");
        var fresh=new JsonObject
        {
            ["codice"]=id,["nome"]=name,["indirizzo"]=Testo(request,"indirizzo").Trim(),["valore"]=Testo(request,"valore").Trim(),["unita"]=unit,["tipo"]=kind,
            ["intervallo_minimo_secondi"]=Intero(request,"intervallo_minimo_secondi",60,"intervallo_minimo_secondi"),
        };
        string place=Testo(request,"locale").Trim();if(place.Length>0)fresh["locale"]=place;
        string since=Testo(request,"in_servizio_dal").Trim();if(since.Length>0)fresh["in_servizio_dal"]=since;
        fresh["intervallo_atteso_secondi"]=Intero(request,"intervallo_atteso_secondi",300,"intervallo_atteso_secondi");
        var limits=Campo(request,"soglie");
        if(limits is not null&&limits is not JsonArray)throw new ModificaNonValida("Le soglie devono essere un elenco.","soglie");
        if(limits is JsonArray la&&la.Count>0)
        {
            var outArr=new JsonArray();int j=0;
            foreach(var item in la)
            {
                if(item is not JsonObject t)throw new ModificaNonValida("Una soglia non è scritta come previsto.","soglie");
                string f="soglie."+j.ToString(Inv)+".";j++;
                string lcode=Testo(t,"codice").Trim(),lname=Testo(t,"nome").Trim();
                if(lcode.Length==0)lcode=ProponiCodice(lname.Length>0?lname:"soglia "+j.ToString(Inv),outArr.OfType<JsonObject>().Select(x=>(string)x["codice"]!));
                string cmp=Testo(t,"confronto","sopra").Trim();
                var o=new JsonObject{["codice"]=lcode,["nome"]=lname.Length>0?lname:lcode,["confronto"]=cmp,["valore"]=Decimale(t,"valore",f+"valore"),
                    ["durata_minima_minuti"]=Intero(t,"durata_minima_minuti",10,f+"durata_minima_minuti")};
                // v0.4.39 (design 21.5, 21.7) · the pause: written when it is not 0; a request that does not carry the field (an older page) keeps the pause the threshold had in the file
                if(Campo(t,"pausa_minuti") is not null){int pause=Intero(t,"pausa_minuti",0,f+"pausa_minuti");if(pause!=0)o["pausa_minuti"]=pause;}
                else if((target?["soglie"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(x=>Codice(x,"codice")==lcode)?["pausa_minuti"] is JsonNode kept)o["pausa_minuti"]=kept.DeepClone();
                outArr.Add(o);
            }
            fresh["soglie"]=outArr;
        }
        // v0.4.39 (design 21.2, 21.5, 21.7) · the hourly limits of a counter and the silence limit: a field that the request carries is set (empty = taken away); a field that the
        // request does not carry at all (an older page) stays as it is in the file (the loop below keeps it)
        foreach(string f in new[]{"limite_orario_min","limite_orario_max"})
        {
            var v=Campo(request,f);
            if(v is null)continue;
            fresh[f]=null;   // managed by this request: never copied back from the file
            if(v is JsonValue jv&&jv.TryGetValue<string>(out var typed)&&typed.Trim().Length==0)continue;
            fresh[f]=Decimale(request,f,f);
        }
        if(Campo(request,"silenzio_minuti") is JsonNode sv)
        {
            fresh["silenzio_minuti"]=null;
            if(!(sv is JsonValue jv&&jv.TryGetValue<string>(out var typed)&&typed.Trim().Length==0))fresh["silenzio_minuti"]=Intero(request,"silenzio_minuti",null,"silenzio_minuti");
        }
        // v0.4.41 (design 23.6, 23.7) · the links: a field that the request carries is set (empty = taken away); a field that the request does not carry at all (an older page,
        // «Registra entrambi») stays as it is in the file. Whether a link is allowed is decided by the validation of the whole file, afterwards.
        foreach(string f in new[]{"padre","contatore_associato","zona"})
        {
            if(Campo(request,f) is null)continue;
            string typed=Testo(request,f).Trim();
            fresh[f]=typed.Length==0?null:typed;
        }
        if(Campo(request,"resto_massimo_percento") is JsonNode rv)
        {
            fresh["resto_massimo_percento"]=null;
            if(!(rv is JsonValue rj&&rj.TryGetValue<string>(out var typed)&&typed.Trim().Length==0))fresh["resto_massimo_percento"]=Decimale(request,"resto_massimo_percento","resto_massimo_percento");
        }
        if(isNew)sensors.Add(fresh);
        else
        {
            // v0.4.35 · a field of this sensor that the page does not manage is kept as it is (the validator decides whether it is allowed)
            foreach(var kv in target!.ToList())
                if(!fresh.ContainsKey(kv.Key)&&kv.Key is not ("locale" or "in_servizio_dal" or "soglie"))fresh[kv.Key]=kv.Value?.DeepClone();
            int at=sensors.IndexOf(target!);sensors[at]=fresh;
        }
        foreach(string f in new[]{"limite_orario_min","limite_orario_max","silenzio_minuti","padre","contatore_associato","zona","resto_massimo_percento"})if(fresh.ContainsKey(f)&&fresh[f] is null)fresh.Remove(f);   // v0.4.39 · taken away, not written as null

        // the estimate of the people present belongs to the sensor: replaced, or taken away when none is given
        var estimates=Elenco(root,"stime_occupanti");
        for(int i=estimates.Count-1;i>=0;i--)if(estimates[i] is JsonObject e&&e["codice_co2"] is JsonValue v&&v.TryGetValue<string>(out var c)&&c==id)estimates.RemoveAt(i);
        var est=Campo(request,"stima");
        if(est is JsonObject eo)
        {
            estimates.Add(new JsonObject{["codice_co2"]=id,["volume_m3"]=Decimale(eo,"volume_m3","stima.volume_m3"),["ricambi_ora"]=Decimale(eo,"ricambi_ora","stima.ricambi_ora")});
        }
        else if(est is not null)throw new ModificaNonValida("La stima degli occupanti non è scritta come previsto.","stima");
        code=id;
        return (isNew?"Sensore aggiunto: ":"Sensore modificato: ")+id+" (indirizzo "+fresh["indirizzo"]+")"+(est is JsonObject?", con la stima degli occupanti":"");
    }

    /// <summary>v0.4.38 (design 20.1) · How many sensors can be added with one writing.</summary>
    public const int MaxSensoriInsieme=8;

    private static string Codice(JsonObject s,string name)=>s[name] is JsonValue v&&v.TryGetValue<string>(out var c)?c:"";

    /// <summary>
    /// v0.4.38 (design 20.1) · «Registra entrambi»: adds from 1 to 8 sensors of ONE address, one for each name of a value, in one go. The request: «indirizzo» and «sensori», a list of
    /// { nome, codice, valore, tipo_di_misura }. Refused here, with the field («sensori.&lt;row&gt;.&lt;field&gt;», rows from 0): a code used twice or already used, a pair address + name of the
    /// value written twice or already configured, a name of the value that is empty, a kind of measure that is not chosen. Everything else is the validation of the file, which runs on the
    /// whole result afterwards (the caller writes nothing if it fails: all the sensors or none). Returns ONE line for the register.
    /// </summary>
    public static string AggiungiSensori(JsonObject root,JsonObject request,out List<string> codes)
    {
        codes=new List<string>();
        string topic=Testo(request,"indirizzo").Trim();
        if(topic.Length==0)throw new ModificaNonValida("Manca l'indirizzo del sensore.","indirizzo");
        if(Campo(request,"sensori") is not JsonArray items)throw new ModificaNonValida("Manca l'elenco dei sensori da registrare.","sensori");
        if(items.Count is <1 or >MaxSensoriInsieme)throw new ModificaNonValida("Si possono registrare insieme da 1 a "+MaxSensoriInsieme.ToString(Inv)+" sensori.","sensori");
        var sensors=Elenco(root,"sensori");
        var usedCodes=new HashSet<string>(sensors.OfType<JsonObject>().Select(s=>Codice(s,"codice")),StringComparer.Ordinal);
        var usedPairs=new HashSet<(string,string)>(sensors.OfType<JsonObject>().Select(s=>(Codice(s,"indirizzo").Trim(),Codice(s,"valore").Trim())));
        var newPairs=new HashSet<(string,string)>();
        for(int i=0;i<items.Count;i++)
        {
            string f="sensori."+i.ToString(Inv)+".";
            if(items[i] is not JsonObject item)throw new ModificaNonValida("Un sensore dell'elenco non è scritto come previsto.","sensori");
            string name,code,value,typeId;
            try{name=Testo(item,"nome").Trim();code=Testo(item,"codice").Trim();value=Testo(item,"valore").Trim();typeId=Testo(item,"tipo_di_misura").Trim();}
            catch(ModificaNonValida m){throw new ModificaNonValida(m.Message,f+m.Campo);}
            if(name.Length==0)throw new ModificaNonValida("Scrivere il nome del sensore, come lo si vuole leggere nella pagina.",f+"nome");
            if(value.Length==0)throw new ModificaNonValida("Manca il nome del valore da leggere nel messaggio.",f+"valore");
            if(!newPairs.Add((topic,value)))throw new ModificaNonValida("Il valore «"+value+"» di questo indirizzo è scritto due volte: ogni sensore legge un valore diverso.",f+"valore");
            if(usedPairs.Contains((topic,value)))throw new ModificaNonValida("Il valore «"+value+"» di questo indirizzo è già registrato da un altro sensore: togliere la spunta da questa riga.",f+"valore");
            if(!TipiDiMisura.Any(t=>t.Id==typeId&&t.Id!="altro"))throw new ModificaNonValida("Scegliere che cosa misura questo sensore, oppure togliere la spunta e registrarlo da solo.",f+"tipo_di_misura");
            if(code.Length==0)code=ProponiCodice(name,usedCodes);
            else if(usedCodes.Contains(code))throw new ModificaNonValida("Il codice «"+code+"» è già usato da un altro sensore; ogni sensore ha un codice diverso.",f+"codice");
            usedCodes.Add(code);
            try{ImpostaSensore(root,new JsonObject{["nome"]=name,["codice"]=code,["indirizzo"]=topic,["valore"]=value,["tipo_di_misura"]=typeId},true,out _);}
            catch(ModificaNonValida m){throw new ModificaNonValida(m.Message,m.Campo is null?null:f+m.Campo);}
            codes.Add(code);
        }
        return "Sensori aggiunti insieme ("+codes.Count.ToString(Inv)+") dall'indirizzo "+topic+": "+string.Join(", ",codes);
    }

    /// <summary>
    /// v0.4.38 (design 20.1) · The field of the form «Registra entrambi» that a sentence of the validation of the file is about: the sensors added are the LAST «count» of the file, so
    /// «sensori[k].nome» becomes «sensori.&lt;row&gt;.nome»; their address is one field for all («indirizzo»). The sentence is the one of the file, word for word.
    /// </summary>
    public static (string? Campo,string Testo) AssociaInsieme(string sentence,int total,int count)
    {
        var m=Frase.Match(sentence);
        if(!m.Success)return (null,sentence);
        string path=m.Groups["campo"].Value,text=m.Groups["testo"].Value;
        if(text.Length>0)text=char.ToUpperInvariant(text[0])+text[1..];
        var s=Regex.Match(path,@"^sensori\[(?<i>\d+)\]\.(?<f>\w+)$");
        if(!s.Success)return (null,text);
        int row=int.Parse(s.Groups["i"].Value,Inv)-1-(total-count);
        if(row<0||row>=count)return (null,text);
        string field=s.Groups["f"].Value;
        return (field=="indirizzo"?"indirizzo":"sensori."+row.ToString(Inv)+"."+(field is "unita" or "tipo"?"tipo_di_misura":field),text);
    }

    /// <summary>Takes a sensor out of the file (and its estimate of the people present). Its readings stay in the archive: nothing is deleted.</summary>
    public static string TogliSensore(JsonObject root,string code)
    {
        var sensors=Elenco(root,"sensori");
        var target=sensors.OfType<JsonObject>().FirstOrDefault(s=>s["codice"] is JsonValue v&&v.TryGetValue<string>(out var c)&&c==code);
        if(target is null)throw new ModificaNonValida("Sensore non trovato: ricaricare la pagina.",null);
        // v0.4.41 (design 23.1) · a sensor that is the main counter or the associated counter of another is not taken away: the link is undone first, never silently
        var users=Collegamenti.UsatoDa(sensors.OfType<JsonObject>().Select(x=>(Codice(x,"codice"),(string?)Codice(x,"padre"),(string?)Codice(x,"contatore_associato"))),code);
        if(users.Count>0)throw new ModificaNonValida("Questo sensore non si può togliere finché "+(users.Count==1?"il sensore «"+users[0]+"» lo usa":"i sensori "+string.Join(", ",users.Select(u=>"«"+u+"»"))+" lo usano")
            +" come contatore principale o come contatore dello stesso circuito: prima togliere quel legame (in «Modifica», «Altre impostazioni»).",null);
        sensors.Remove(target);
        var estimates=Elenco(root,"stime_occupanti");
        for(int i=estimates.Count-1;i>=0;i--)if(estimates[i] is JsonObject e&&e["codice_co2"] is JsonValue v&&v.TryGetValue<string>(out var c)&&c==code)estimates.RemoveAt(i);
        return "Sensore tolto: "+code+" (le letture restano nell'archivio)";
    }

    // ---------------- from a sentence of the validation to a field of the form ----------------
    private static readonly Regex Frase=new(@"^Campo «(?<campo>[^»]+)»: (?<testo>.*)$",RegexOptions.CultureInvariant|RegexOptions.Singleline|RegexOptions.Compiled);
    /// <summary>
    /// The field of the FORM that a sentence of the validation of the file is about, or null when it is about nothing the form shows. «sensorIndex» is the 1-based position of the sensor that
    /// is being added or changed. The sentence itself is the one of the file, word for word.
    /// </summary>
    public static (string? Campo,string Testo) Associa(string sentence,int? sensorIndex)
    {
        var m=Frase.Match(sentence);
        if(!m.Success)return (null,sentence);
        string path=m.Groups["campo"].Value,text=m.Groups["testo"].Value;
        if(text.Length>0)text=char.ToUpperInvariant(text[0])+text[1..];
        var p=Regex.Match(path,@"^punto_di_raccolta\.(?<f>\w+)$");
        if(p.Success)return (p.Groups["f"].Value,text);
        var s=Regex.Match(path,@"^sensori\[(?<i>\d+)\]\.(?<f>\w+)$");
        if(s.Success&&int.Parse(s.Groups["i"].Value,Inv)==sensorIndex)return (s.Groups["f"].Value,text);
        var t=Regex.Match(path,@"^sensori\[(?<i>\d+)\]\.soglie\[(?<j>\d+)\]\.(?<f>\w+)$");
        if(t.Success&&int.Parse(t.Groups["i"].Value,Inv)==sensorIndex)return ("soglie."+(int.Parse(t.Groups["j"].Value,Inv)-1).ToString(Inv)+"."+t.Groups["f"].Value,text);
        var st=Regex.Match(path,@"^stime_occupanti\[\d+\]\.(?<f>\w+)$");
        if(st.Success)return (st.Groups["f"].Value switch{"volume_m3"=>"stima.volume_m3","ricambi_ora"=>"stima.ricambi_ora",_=>"stima"},text);
        return (null,text);
    }
    /// <summary>The 1-based position a sensor has (or will have) in the file; null if there is none.</summary>
    public static int? PosizioneSensore(JsonObject root,string code,bool isNew)
    {
        var sensors=root["sensori"] as JsonArray;
        if(isNew)return (sensors?.Count??0);   // it was appended: it is the last one
        if(sensors is null)return null;
        for(int i=0;i<sensors.Count;i++)if(sensors[i] is JsonObject o&&o["codice"] is JsonValue v&&v.TryGetValue<string>(out var c)&&c==code)return i+1;
        return null;
    }

    // ---------------- the dated copies ----------------
    /// <summary>The name of a dated copy: «sensori_20261130_142501_123.json» (sorts in time order).</summary>
    public static string NomeCopia(string fileName,DateTime utc)
        =>Path.GetFileNameWithoutExtension(fileName)+"_"+utc.ToString("yyyyMMdd'_'HHmmss'_'fff",Inv)+Path.GetExtension(fileName);
    private static bool EUnaCopia(string name,string fileName)
        =>Regex.IsMatch(name,"^"+Regex.Escape(Path.GetFileNameWithoutExtension(fileName))+@"_\d{8}_\d{6}_\d{3}"+Regex.Escape(Path.GetExtension(fileName))+"$",RegexOptions.CultureInvariant);
    /// <summary>Keeps the newest «keep» copies in the folder and removes the older ones (only files named like a copy). Returns how many were removed.</summary>
    public static int PotaCopie(string folder,string fileName,int keep=CopieDaTenere)
    {
        if(!Directory.Exists(folder))return 0;
        var copies=Directory.GetFiles(folder).Select(Path.GetFileName).Where(n=>n is not null&&EUnaCopia(n,fileName)).Select(n=>n!).OrderBy(n=>n,StringComparer.Ordinal).ToList();
        int removed=0;
        for(int i=0;i<copies.Count-keep;i++){try{File.Delete(Path.Combine(folder,copies[i]));removed++;}catch(IOException){/* in use: tried at the next change */}}
        return removed;
    }

    /// <summary>The line of the register for a change made by hand in the file and read again by the program (no content of the file in it).</summary>
    public const string TestoFileCambiatoAMano="Il file di configurazione è stato cambiato a mano e riletto dal programma";
}
