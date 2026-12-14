using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SwissFm.Domain;

/// <summary>CHF is persisted as 64-bit Swiss rappen. No floating-point arithmetic.</summary>
public readonly record struct Money(long Rappen)
{
    public static Money Parse(string? raw, bool allowNegative = false)
    {
        if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Importo CHF obbligatorio");
        string clean = raw.Trim().Replace("'", "").Replace("’", "").Replace(',', '.');
        if (!Regex.IsMatch(clean, @"^[+-]?[0-9]{1,12}(?:\.[0-9]{1,2})?$", RegexOptions.CultureInvariant))
            throw new ArgumentException("Importo CHF non valido: massimo due decimali");
        if (!decimal.TryParse(clean, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var amount) || Math.Abs(amount) > 9999999999.99m ||
            (!allowNegative && amount < 0))
            throw new ArgumentException("Importo in franchi non valido: troppo grande o negativo dove non è ammesso.");
        return new Money(checked((long)(amount * 100m)));
    }
    public decimal Chf => Rappen / 100m;
    public override string ToString() => Chf.ToString("0.00", CultureInfo.InvariantCulture);
}

public static class DomainRules
{
    private static readonly Dictionary<string,string> Labels=new(StringComparer.Ordinal)
    {
        ["title"]="titolo",["name"]="nome",["provider"]="fornitore",["supplier"]="fornitore",["contract_ref"]="numero del contratto",["document_ref"]="numero o riferimento del documento",
        ["evidence_ref"]="prova documentale",["source_ref"]="fonte",["source_document"]="documento di origine",["reconciliation_document"]="documento di riconciliazione",
        ["service_code"]="servizio",["meter_code"]="codice del contatore",["status"]="stato",["new_status"]="stato",["note"]="nota",["reason"]="motivo",["filename"]="nome del file",
        ["kind"]="tipo",["cost_type"]="categoria di costo",["billing_period"]="periodicità",["renewal_type"]="tipo di rinnovo",["priority"]="priorità",["order_type"]="tipo di intervento",
        ["technician"]="tecnico",["material_name"]="materiale",["unit"]="unità",["assessor"]="chi ha valutato",["basis"]="fonte del valore",["rule_code"]="codice della regola",
        ["device_code"]="codice del dispositivo",["channel_code"]="codice del canale",["metric_code"]="grandezza misurata",["station_code"]="stazione meteo",["method_version"]="metodo di calcolo",
        ["label"]="descrizione",
        ["manufacturer"]="produttore",["model"]="modello",["serial_no"]="matricola",["serial_number"]="matricola",["location"]="posizione",["standard_ref"]="norma di riferimento",
        ["identifier"]="numero d'impresa",["contact"]="contatto",["sla_ref"]="livello di servizio",["notes"]="note",["description"]="descrizione",["allocation_method"]="metodo di riparto",
        ["assignee"]="assegnatario",["display_name"]="nome visualizzato",["municipality"]="comune",["address"]="indirizzo",["username"]="nome utente",["base64"]="file allegato",["media_type"]="tipo di file",
        ["document_date"]="data del documento",["valid_from"]="data di inizio",["valid_to"]="data di fine",["due_on"]="scadenza",["read_on"]="data della lettura",
        ["work_date"]="data del lavoro",["performed_on"]="data di esecuzione",["checked_on"]="data del controllo",["assessed_on"]="data della valutazione",["sent_on"]="data di invio",
        ["start_date"]="data di inizio",["end_date"]="data di fine",["period_start"]="inizio del periodo",["period_end"]="fine del periodo",["installed_on"]="data di installazione",
        ["next_due_on"]="prossima scadenza",["term_end"]="scadenza del contratto",["index_date"]="data della lettura",["weather_date"]="data della misura meteo",["verification_ref"]="riferimento della verifica",["action"]="azione",["vector"]="vettore energetico",["area_code"]="tipo di superficie",
        // v0.4.19: the fields that still reached a message with their technical name
        ["observed_on"]="data della lettura",["as_of"]="data di riferimento",["commissioned_on"]="data di messa in servizio",["value"]="valore",["temp_avg_c"]="temperatura media",
        ["base_temp_c"]="temperatura di riferimento",["point_id"]="punto di misura",["point"]="punto di misura",["procedure_ref"]="procedura",["unit_code"]="unità di misura",["reading_kind"]="tipo di lettura",
        ["privacy_class"]="classe di riservatezza",["document_type"]="tipo di documento",["page"]="pagina",["page_size"]="righe per pagina",["year"]="anno",["building"]="edificio",
        ["inspected_on"]="data dell'ispezione",["warranty_until"]="fine della garanzia",["completed_on"]="data di completamento",["due_from"]="scadenza dal",["due_to"]="scadenza al",
        ["comparator"]="condizione",["severity"]="gravità",["quality"]="qualità del dato",["protocol"]="protocollo",["origin"]="origine del dato",["criticality"]="criticità",
        ["portfolio_id"]="portafoglio",["portfolio"]="portafoglio",["building_id"]="edificio",["asset_id"]="componente",["order_id"]="intervento",["meter_id"]="contatore",["contract_id"]="contratto",
        ["plan_id"]="piano di manutenzione",["parent_asset_id"]="componente principale",["device_id"]="dispositivo",["rule_id"]="regola",["case_id"]="allarme",["budget_id"]="budget",
        ["investment_id"]="investimento",["supplier_id"]="fornitore",["document_id"]="documento",["sort"]="ordinamento",["dir"]="verso dell'ordinamento",["q"]="testo cercato",["mine"]="miei",
        ["overdue"]="scaduti",["evidence"]="prova documentale",["sensor_family"]="famiglia del sensore",["sampling_seconds"]="intervallo di misura",["quantity"]="quantità",
        ["index_value"]="valore della lettura",["minutes"]="minuti",["grade"]="valutazione",["element_code"]="elemento",["decision"]="decisione",["result"]="esito",
        ["interval_months"]="intervallo in mesi",["amount_chf"]="importo",["gross_chf"]="importo lordo",["net_chf"]="importo netto",["vat_chf"]="IVA",["balance_chf"]="saldo",
        ["allocated_chf"]="importo ripartito",["area_m2"]="superficie",["verification_status"]="stato della verifica",["installed_year"]="anno di installazione",
        ["expected_life_years"]="durata prevista",["replacement_cost_chf"]="costo di sostituzione",["planned_year"]="anno previsto",["observed_at_utc"]="momento della misura",
        ["source_event_id"]="identificativo della misura",["reset_flag"]="azzeramento",["reset_documented"]="azzeramento documentato",["line_no"]="numero di riga",["fiscal_year"]="anno contabile",
        ["lines"]="righe",["allocations"]="ripartizioni",["samples"]="misure",["threshold"]="soglia",["gl_opex_total_chf"]="totale della contabilità",["condition_grade"]="stato",
        ["region"]="regione",["egid"]="EGID",
        // v0.4.20: the position of a building
        ["e"]="E (LV95)",["n"]="N (LV95)",["lat"]="latitudine",["lon"]="longitudine",["confirm_far"]="conferma della posizione lontana",["id"]="identificativo",["limit"]="numero di righe",
    };
    /// <summary>What a message says for a field that has no words of its own: never the technical name, which reads like a typing mistake.</summary>
    public const string UnknownField="un campo della richiesta";
    /// <summary>The words a person reads on the screen for a field of a request. v0.4.19: "un campo della richiesta" when none is known
    /// (the technical name was shown: «Valore non ammesso: order_type»).</summary>
    public static string FieldLabel(string name)=>Labels.TryGetValue(name??"",out var label)?label:UnknownField;
    /// <summary>v0.4.19 · True when the field has words of its own (a message can then name it in quotes).</summary>
    public static bool KnownField(string name)=>Labels.ContainsKey(name??"");
    /// <summary>v0.4.19 · "nel campo «titolo»", or "in un campo della richiesta" when the field has no words of its own.</summary>
    public static string InField(string name)=>KnownField(name)?$"nel campo «{FieldLabel(name)}»":"in "+UnknownField;
    /// <summary>v0.4.19 · Dates of something that has already happened (hours worked, an inspection, an installation): never in the future,
    /// like readings, controls and documents. They accepted up to 30 years ahead.</summary>
    public static readonly IReadOnlySet<string> PastOnly=new HashSet<string>(StringComparer.Ordinal){"performed_on","inspected_on","installed_on"};
    /// <summary>v0.4.19 · False for the dates of <see cref="PastOnly"/>: the "future" argument of <see cref="Date"/> for a field.</summary>
    public static bool MayBeFuture(string name)=>!PastOnly.Contains(name??"");
    public static string Required(string? input, string name, int max = 240)
    {
        var value = input?.Trim() ?? string.Empty;
        // v0.4.14: the message names the field in words and says which of the two problems it is
        if (value.Length == 0) throw new ArgumentException($"Campo obbligatorio mancante: {FieldLabel(name)}.");
        if (value.Length > max) throw new ArgumentException($"Testo troppo lungo: {FieldLabel(name)} (al massimo {max} caratteri).");
        return value;
    }
    /// <summary>v0.4.17 · How far ahead a date may be: 30 years; the end of a contract, 100. Beyond that it is a typing mistake (the year 9999 was accepted).</summary>
    public const int FutureYears=30,ContractYears=100;
    public static DateOnly Date(string? input, string name, bool future = false, int horizonYears = FutureYears)
    {
        if (input is null || !DateOnly.TryParseExact(input, "yyyy-MM-dd", CultureInfo.InvariantCulture,
             DateTimeStyles.None, out var date) || date.Year < 2000)
            throw new ArgumentException($"Data non valida: {FieldLabel(name)}.");
        // v0.4.14: "today" is the day of the place where the program runs, not the UTC day. With the UTC day, in Switzerland
        // today's date was refused as future during the first hour after midnight (two hours in summer).
        var today=DateOnly.FromDateTime(DateTime.Today);
        if (!future && date > today)
            throw new ArgumentException($"La data non può essere futura: {FieldLabel(name)}.");
        var limit=today.AddYears(horizonYears);
        if (date > limit)
            throw new ArgumentException($"Data troppo lontana: {FieldLabel(name)} (al massimo il {limit.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture)}).");
        return date;
    }
    public static int Year(int year, bool future = false)
    {
        int max=DateTime.Today.Year+(future?FutureYears:0);
        if (year < 2000 || year > max)
            throw new ArgumentException($"Anno non valido: deve essere tra il 2000 e il {max}.");
        return year;
    }
    /// <summary>v0.4.17 · A text that may be left empty, but not of any length: trimmed, empty when absent.</summary>
    public static string Optional(string? input, string name, int max = 240)
    {
        var value = input?.Trim() ?? string.Empty;
        if (value.Length > max) throw new ArgumentException($"Testo troppo lungo: {FieldLabel(name)} (al massimo {max} caratteri).");
        return value;
    }
    /// <summary>v0.4.17 · How a cost may be split among buildings. "DIRECT" is the name older versions wrote.</summary>
    public static readonly IReadOnlySet<string> AllocationMethods=new HashSet<string>(StringComparer.Ordinal){"DIRECT","DIRECT_DOCUMENTED","EQUAL_SHARES","BY_GROSS_FLOOR_AREA","MANUAL_SPLIT"};
    public static string AllocationMethod(string? input)
    {
        var value=Required(input,"allocation_method",40);
        if(!AllocationMethods.Contains(value))throw new ArgumentException("Metodo di riparto non ammesso: diretto, in parti uguali, per superficie oppure manuale.");
        return value;
    }
    public static void Balanced(IEnumerable<long> values, long header, string subject)
    {
        if (values.Aggregate(0L, (a,b) => checked(a+b)) != header)
            throw new ArgumentException($"Quadratura non valida: {subject}");
    }
    public static bool Overlap(DateOnly aFrom, DateOnly aTo, DateOnly bFrom, DateOnly bTo)
        => aFrom <= bTo && bFrom <= aTo;
    public static bool IsPositiveId(long n) => n > 0;
}

/// <summary>
/// Canonical invoice identity compatible in principle with Python NFKC + casefold.
/// Mapping is generated from Python and embedded to avoid ToLowerInvariant's Unicode gaps.
/// Version of Unicode normalization must be pinned and independently parity tested at migration.
/// </summary>
public static class CanonicalInvoice
{
    private static readonly IReadOnlyDictionary<int,string> FoldMap = LoadFold();
    private static IReadOnlyDictionary<int,string> LoadFold()
    {
        using var input = typeof(CanonicalInvoice).Assembly.GetManifestResourceStream("SwissFm.Domain.Casefold.txt")
            ?? throw new InvalidOperationException("Missing embedded Unicode fold table");
        using var reader = new StreamReader(input, Encoding.UTF8);
        var dict = new Dictionary<int,string>();
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(';', 2);
            int cp = int.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            dict[cp] = string.Concat(parts[1].Split(',').Select(h => char.ConvertFromUtf32(
                int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture))));
        }
        return new ReadOnlyDictionary<int,string>(dict);
    }
    /// <summary>NFKC and case folding, without format characters and spaces of any kind. v0.4.19: a zero-width space, a soft hyphen,
    /// a word joiner or a byte order mark (they come with a text copied from a PDF) made the same invoice look new.</summary>
    public static string Canonical(string input)
    {
        var normalized = Visible(input ?? string.Empty).Normalize(NormalizationForm.FormKC);
        var result = new StringBuilder(normalized.Length);
        foreach (var rune in normalized.EnumerateRunes())
        {
            if (FoldMap.TryGetValue(rune.Value, out var replacement)) result.Append(replacement);
            else result.Append(rune.ToString());
        }
        return Visible(result.ToString());
    }
    /// <summary>v0.4.19 · Characters that show nothing but are not of the "format" category: the combining grapheme joiner, the variation
    /// selectors (an emoji needs them, so they are accepted in a text, but two invoice numbers that differ only by them are the same
    /// number), the Hangul and Braille blanks, the Khmer inherent vowels, the Mongolian selectors. Found by the independent
    /// verification: the same invoice was recorded again with one of them in its number.</summary>
    private static bool Blank(int v)=>v is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>=0x180B and <=0x180F) or 0x2800 or 0x3164 or 0xFFA0
        or (>=0xFE00 and <=0xFE0F) or (>=0xE0100 and <=0xE01EF) or 0x2D7F or 0x16FE4 or 0x1D159 or 0x2065 or (>=0xFFF0 and <=0xFFF8) or (>=0xE0080 and <=0xE0FFF);
    /// <summary>v0.4.19 · The text without format characters (Unicode Cf) and without spaces and line separators of any kind.</summary>
    private static string Visible(string text)
    {
        var kept = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Format or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || Rune.IsWhiteSpace(rune) || Blank(rune.Value)) continue;
            kept.Append(rune.ToString());
        }
        return kept.ToString();
    }
}

/// <summary>Swiss presentation and CSV escaping (it-CH / de-CH style). Pure, no I/O.</summary>
public static class SwissFormat
{
    /// <summary>v0.4.24 · the minus of every text on screen: U+2212, never ASCII «-».</summary>
    private const string Minus="\u2212";
    private const char Quote='\u2019';
    private static readonly string[] CreditPrefixes={"-CHF ",Minus+"CHF "};
    /// <summary>v0.4.21 · A whole number for a sentence on screen: «1’019» from 1000 up (right single quotation mark, as the pages and the amounts of the map write it).</summary>
    public static string Integer(long n)
    {
        string digits=Math.Abs(n).ToString(CultureInfo.InvariantCulture);
        var grouped=new StringBuilder(n<0?Minus:"");
        for(int i=0;i<digits.Length;i++)
        {
            if(i>0&&(digits.Length-i)%3==0)grouped.Append(Quote);
            grouped.Append(digits[i]);
        }
        return grouped.ToString();
    }
    public static string Chf(long rappen)
    {
        decimal chf=rappen/100m;
        string sign=chf<0?Minus:"";
        string[] parts=Math.Abs(chf).ToString("0.00",CultureInfo.InvariantCulture).Split('.');
        var whole=parts[0];
        var grouped=new StringBuilder();
        for(int i=0;i<whole.Length;i++)
        {
            int left=whole.Length-i;
            if(i>0 && left%3==0)grouped.Append(Quote);
            grouped.Append(whole[i]);
        }
        return sign+"CHF "+grouped+"."+parts[1];
    }
    public static string Amount(long rappen)
    {
        var s=Chf(rappen);
        foreach(var credit in CreditPrefixes)
            if(s.StartsWith(credit,StringComparison.Ordinal))return Minus+s[credit.Length..];
        return s.StartsWith("CHF ",StringComparison.Ordinal)?s[4..]:s;
    }
    /// <summary>Swiss grouping for a milli-unit quantity (kWh, m3, L), up to three decimals.</summary>
    public static string Measure(long milli,string unit)
    {
        decimal value=milli/1000m;
        string sign=value<0?Minus:"";
        string raw=Math.Abs(value).ToString("0.000",CultureInfo.InvariantCulture);
        var parts=raw.Split('.');
        var grouped=new StringBuilder();
        var whole=parts[0];
        for(int i=0;i<whole.Length;i++)
        {
            int left=whole.Length-i;
            if(i>0 && left%3==0)grouped.Append(Quote);
            grouped.Append(whole[i]);
        }
        string frac=parts[1].TrimEnd('0');
        string number=frac.Length==0?grouped.ToString():grouped+"."+frac;
        unit=(unit??"").Trim();
        return sign+number+(unit.Length>0?" "+unit:"");
    }
    public static string Date(string? iso)
    {
        if(string.IsNullOrWhiteSpace(iso))return "";
        if(iso.Length>=10 && DateOnly.TryParseExact(iso.AsSpan(0,10),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d))
            return d.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture);
        return iso;
    }
    /// <summary>Prefix = + - @ (and tab/CR) so spreadsheet apps do not treat the cell as a formula.</summary>
    public static string CsvCell(string? value)
    {
        var raw=value??"";
        if(raw.Length>0)
        {
            char first=raw[0];
            if(first is '=' or '+' or '-' or '@' or '\t' or '\r') raw="\u0027"+raw;
        }
        if(raw.IndexOfAny([';','"','\n','\r'])>=0)
            return "\""+raw.Replace("\"","\"\"")+"\"";
        return raw;
    }
    public static string CsvLine(params string?[] cells)
    {
        var parts=new string[cells.Length];
        for(int i=0;i<cells.Length;i++)parts[i]=CsvCell(cells[i]);
        return string.Join(';',parts);
    }
}

/// <summary>
/// v0.4.17 · One check on every text that arrives in a request, before any rule of its own: no control characters
/// (a line break and a tab only where a text has several lines) and no text of unlimited length. Fields had to be
/// protected one by one, and 55 of them accepted a null byte.
/// v0.4.19 · The check reads the body as the route will read it, or refuses it: a byte order mark is skipped, a charset other
/// than UTF-8 and a body that is not JSON are refused (they went through unchecked: a null byte was saved). Invisible characters
/// that serve no writing are refused too; the field of a text is the one of its own level of the request.
/// </summary>
public static class InputGuard
{
    /// <summary>The longest text accepted where a field sets no shorter limit of its own.</summary>
    public const int MaxText=4000;
    public const string NotJson="La richiesta non è leggibile: i dati devono essere in formato JSON.";
    public const string NotUtf8="La richiesta deve essere in UTF-8.";
    private static readonly HashSet<string> MultiLine=new(StringComparer.OrdinalIgnoreCase){"description","notes","note"};
    private static readonly HashSet<string> Binary=new(StringComparer.OrdinalIgnoreCase){"base64"};
    /// <summary>Characters that change the direction of the text that follows: they make a name read differently from what is stored.</summary>
    private static bool Bidi(int ch)=>ch is (>=0x202A and <=0x202E) or (>=0x2066 and <=0x2069) or 0x200E or 0x200F or 0x061C;
    private static bool LineBreak(int ch)=>ch is '\n' or '\r' or '\t' or 0x2028 or 0x2029;
    /// <summary>v0.4.19 · Format characters that are part of writing: the joiners of composed emoji and of some scripts, and the
    /// signs that Arabic, Syriac and Kaithi numbers start with.</summary>
    private static bool WritingFormat(int ch)=>ch is 0x200C or 0x200D or (>=0x0600 and <=0x0605) or 0x06DD or 0x070F or 0x0890 or 0x0891 or 0x08E2 or 0x110BD or 0x110CD;
    /// <summary>v0.4.19 · Characters nobody sees (zero-width space, word joiner, byte order mark, soft hyphen, direction marks,
    /// tags), and code points that are not characters at all. They come with a text copied from a PDF and make two equal texts differ.</summary>
    public static bool Invisible(Rune r)
    {
        int v=r.Value;
        if((v&0xFFFE)==0xFFFE||v is >=0xFDD0 and <=0xFDEF)return true;      // noncharacters, in every plane
        if(v is >=0xE0000 and <=0xE007F)return true;                          // tags
        return Bidi(v)||Rune.GetUnicodeCategory(r)==UnicodeCategory.Format&&!WritingFormat(v);
    }
    /// <summary>Checks one text. The field name is the one of the request (snake case).</summary>
    public static void Text(string? value,string field)
    {
        if(string.IsNullOrEmpty(value))return;
        bool lines=MultiLine.Contains(field),binary=Binary.Contains(field);
        string where=DomainRules.InField(field);
        for(int i=0;i<value.Length;)
        {
            // a lone surrogate is not a character: refused like a control character
            bool valid=Rune.DecodeFromUtf16(value.AsSpan(i),out var rune,out int used)==System.Buffers.OperationStatus.Done;
            i+=Math.Max(used,1);
            if(valid)
            {
                int v=rune.Value;
                // v0.4.19: an attachment in the MIME form has a line break every 76 characters; the decoder skips them
                if(LineBreak(v)){if(lines||binary&&v is '\n' or '\r' or '\t')continue;}
                else if(Invisible(rune))
                    throw new ArgumentException($"Carattere non ammesso {where}: il testo contiene un carattere invisibile da togliere (capita copiando da un PDF, da Word o da una pagina web). Cancellare il testo e riscriverlo a mano.");
                else if(!Rune.IsControl(rune))continue;
            }
            throw new ArgumentException(lines
                ?$"Carattere non ammesso {where}: togliere i caratteri di controllo."
                :$"Carattere non ammesso {where}: togliere a capo, tabulazioni e caratteri di controllo.");
        }
        if(value.Length>MaxText&&!binary)
            throw new ArgumentException(DomainRules.KnownField(field)
                ?$"Testo troppo lungo: {DomainRules.FieldLabel(field)} (al massimo {MaxText} caratteri)."
                :$"Testo troppo lungo in {DomainRules.UnknownField} (al massimo {MaxText} caratteri).");
    }
    /// <summary>v0.4.19 · Refuses a request whose Content-Type declares a charset other than UTF-8: the framework would convert it,
    /// this check could not read it.</summary>
    public static void Charset(string? contentType)
    {
        if(string.IsNullOrEmpty(contentType))return;
        foreach(var part in contentType.Split(';').Skip(1))
        {
            int eq=part.IndexOf('=');
            if(eq<0||!part[..eq].Trim().Equals("charset",StringComparison.OrdinalIgnoreCase))continue;
            string name=part[(eq+1)..].Trim().Trim('"').Trim();
            if(!name.Equals("utf-8",StringComparison.OrdinalIgnoreCase)&&!name.Equals("utf8",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(NotUtf8);
        }
    }
    /// <summary>Checks every text of a JSON request. v0.4.19: a body this check cannot read is refused, not let through.</summary>
    public static void Json(ReadOnlySpan<byte> body,string? contentType=null)
    {
        Charset(contentType);
        if(body.StartsWith("\uFEFF"u8))body=body[3..];                      // the byte order mark the framework skips too
        if(body.IsEmpty)return;
        var found=new List<(string Field,string Value)>();
        try
        {
            var reader=new System.Text.Json.Utf8JsonReader(body);
            // v0.4.19: the field name of each level of the request. With one name only, a text in a list after an object with a
            // "description" took the right to a line break of that description.
            var levels=new Stack<(bool List,string Name)>();string field="";
            while(reader.Read())
            {
                switch(reader.TokenType)
                {
                    case System.Text.Json.JsonTokenType.PropertyName:field=reader.GetString()??"";break;
                    case System.Text.Json.JsonTokenType.StartObject:
                    case System.Text.Json.JsonTokenType.StartArray:
                        string name=levels.Count==0?"":levels.Peek().List?levels.Peek().Name:field;
                        levels.Push((reader.TokenType==System.Text.Json.JsonTokenType.StartArray,name));field="";break;
                    case System.Text.Json.JsonTokenType.EndObject:
                    case System.Text.Json.JsonTokenType.EndArray:levels.Pop();field="";break;
                    case System.Text.Json.JsonTokenType.String:
                        found.Add((levels.Count>0&&levels.Peek().List?levels.Peek().Name:field,reader.GetString()??""));break;
                }
            }
        }
        // not JSON, or bytes that are not UTF-8 (the reader then raises InvalidOperationException): refused here, never let through unchecked
        catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException){throw new ArgumentException(NotJson);}
        foreach(var (f,v) in found)Text(v,f);
    }
    /// <summary>v0.4.19 · The sentence for a request the framework could not bind: the field named in words when the reader says which
    /// one ("$.lines[0].gross_chf"), otherwise a general sentence. These answers had no text at all.</summary>
    public static string Unreadable(string? jsonPath)
    {
        string? name=null;
        if(!string.IsNullOrEmpty(jsonPath))
        {
            var m=Regex.Match(jsonPath,@"(?:\.|\[')([A-Za-z0-9_]+)'?\]?(?:\[\d+\])*$",RegexOptions.CultureInvariant);
            if(m.Success)name=m.Groups[1].Value;
        }
        return name is not null&&DomainRules.KnownField(name)
            ?$"Valore non valido nel campo «{DomainRules.FieldLabel(name)}»: controllare che sia del tipo giusto (numero, testo, data)."
            :"Richiesta non valida: un valore non è del tipo giusto oppure i dati non sono completi.";
    }
}
