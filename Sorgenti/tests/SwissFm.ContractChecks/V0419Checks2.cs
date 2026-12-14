using System.Globalization;
using System.Text;
using SwissFm.Application;
using SwissFm.Domain;
using static DiagnosticsChecks;


/// <summary>v0.4.19 · The one check on texts read as the route reads them, invisible characters, the duplicate invoice with an
/// invisible character, field names in words, dates of things that already happened.</summary>
internal static class V0419Checks2
{
    static string Refused(Action a){try{a();}catch(ArgumentException e){return e.Message;}return "";}
    static byte[] U(string json)=>Encoding.UTF8.GetBytes(json);
    static readonly byte[] Bom={0xEF,0xBB,0xBF};
    static byte[] Cat(byte[] a,byte[] b){var r=new byte[a.Length+b.Length];a.CopyTo(r,0);b.CopyTo(r,a.Length);return r;}

    public static void Run(Action<string,Action> check,string root)
    {
        check("V0419 INPUT a byte order mark is skipped and the body checked; another charset and a body that is not JSON are refused",()=>
        {
            // with a byte order mark the check let everything through, while the framework skips it and saved a null byte
            Must(Refused(()=>InputGuard.Json(Cat(Bom,U("{\"name\":\"a\\u0000b\"}")),"application/json")).StartsWith("Carattere non ammesso nel campo «nome»"),"BOM + null byte");
            Must(Refused(()=>InputGuard.Json(Cat(Bom,U("{\"meter_code\":\"a\\nb\"}")))).StartsWith("Carattere non ammesso nel campo «codice del contatore»"),"BOM + line break");
            Must(Refused(()=>InputGuard.Json(Cat(Bom,U("{\"source_ref\":\""+new string('x',4001)+"\"}")))).StartsWith("Testo troppo lungo: fonte"),"BOM + long text");
            InputGuard.Json(Cat(Bom,U("{\"name\":\"Pulito SA\"}")),"application/json");InputGuard.Json(Bom);
            // UTF-16, declared or not
            byte[] utf16=Encoding.Unicode.GetBytes("{\"name\":\"a\\u0000b\"}");
            Must(Refused(()=>InputGuard.Json(utf16,"application/json; charset=utf-16"))==InputGuard.NotUtf8,"charset utf-16");
            Must(Refused(()=>InputGuard.Json(utf16,"application/json"))==InputGuard.NotJson,"UTF-16 bytes without charset");
            Must(Refused(()=>InputGuard.Json(U("{}"),"application/json; charset=\"ISO-8859-1\""))==InputGuard.NotUtf8,"charset latin-1");
            foreach(var ok in new[]{null,"","application/json","application/json; charset=utf-8","application/json;charset=UTF-8","text/plain;charset=\"utf8\""})InputGuard.Json(U("{\"name\":\"ok\"}"),ok);
            // not JSON: refused, never let through
            foreach(var bad in new[]{"questo non è JSON","{\"a\":","{\"a\":1,}","{\"a\":/*c*/1}","{} {}","   ","{\"a\":\"\\ud800\"}"})
                Must(Refused(()=>InputGuard.Json(U(bad)))==InputGuard.NotJson,"not JSON accepted: "+bad);
            Must(Refused(()=>InputGuard.Json(U("{\"x\":"+new string('[',70)+new string(']',70)+"}")))==InputGuard.NotJson,"too deep");
        });
        check("V0419 INPUT the field of a text is the one of its own level: a text after an object with a description gets no line break",()=>
        {
            Must(Refused(()=>InputGuard.Json(U("{\"extra\":[{\"description\":\"x\"},\"a\\nb\"]}")))!="","a list after a description inherited its line break");
            Must(Refused(()=>InputGuard.Json(U("{\"a\":{\"description\":\"x\"},\"b\":\"a\\nb\"}")))!="","a field after a nested object");
            Must(Refused(()=>InputGuard.Json(U("{\"notes\":\"x\",\"l\":[[\"a\\nb\"]]}")))!="","a list of lists after notes");
            InputGuard.Json(U("{\"extra\":[{\"description\":\"r1\\nr2\"}],\"notes\":\"n1\\nn2\",\"lines\":[{\"note\":\"a\\nb\"}]}"));
            InputGuard.Json(U("{\"x\":{\"y\":1},\"description\":\"a\\nb\"}"));
        });
        check("V0419 INPUT invisible characters are refused with their own sentence; joiners, accents, emoji and other scripts are not",()=>
        {
            foreach(var cp in new[]{0x200B,0x2060,0xFEFF,0x00AD,0x200E,0x200F,0x061C,0xFFFE,0xFFFF,0xFDD0,0x1FFFE,0x10FFFF,0xE0041,0xE0001,0xE007F,0x2061,0x202E,0x2066})
            {
                string m=Refused(()=>InputGuard.Text("T"+char.ConvertFromUtf32(cp)+"x","title"));
                Must(m.StartsWith("Carattere non ammesso nel campo «titolo»")&&m.Contains("invisibile")&&m.Contains("PDF"),$"U+{cp:X4}: {m}");
                Must(Refused(()=>InputGuard.Text("a"+char.ConvertFromUtf32(cp)+"b","description"))!="",$"U+{cp:X4} in a description");
            }
            foreach(var good in new[]{"famiglia 👨\u200D👩\u200D👧","می\u200Cخواهم","àèéìòù ÄÖÜ ß ç","🙂👍🏽 1️⃣ 🇨🇭","日本語 עברית عربي Ελληνικά","\u0600\u0661\u0662","spazio\u00A0non divisibile","\uE000 uso privato"})
                InputGuard.Text(good,"title");
            // a null byte keeps its own sentence
            Must(Refused(()=>InputGuard.Text("a\0b","title")).EndsWith("togliere a capo, tabulazioni e caratteri di controllo."),"control character");
            Must(Refused(()=>InputGuard.Text("a\uD800b","title"))!="","a lone surrogate");
        });
        check("V0419 INPUT an attachment in the MIME form (lines of 76 characters) is accepted; other control characters in it are not",()=>
        {
            string mime=Convert.ToBase64String(new byte[3000],Base64FormattingOptions.InsertLineBreaks);
            Must(mime.Contains("\r\n"),"the sample has line breaks");
            InputGuard.Text(mime,"base64");InputGuard.Text(mime.Replace("\r\n","\n"),"base64");InputGuard.Json(U("{\"base64\":\"QUJD\\nREVG\\r\\nR0hJ\\t\"}"));
            Must(Convert.FromBase64String(mime).Length==3000,"the decoder skips the line breaks");
            Must(Refused(()=>InputGuard.Text("QUJD\0","base64"))!="","a null byte in the attachment");
            Must(Refused(()=>InputGuard.Text("QUJD\u200B","base64"))!="","an invisible character in the attachment");
            Must(Refused(()=>InputGuard.Text("a\nb","filename"))!="","a line break in the file name");
        });
        check("V0419 INPUT a field without words of its own is not shown with its technical name",()=>
        {
            string m=Refused(()=>InputGuard.Json(U("{\"zzz_campo\":\"a\\nb\"}")));
            Must(m=="Carattere non ammesso in un campo della richiesta: togliere a capo, tabulazioni e caratteri di controllo.",m);
            m=Refused(()=>InputGuard.Text(new string('x',4001),"zzz_campo"));Must(!m.Contains("zzz")&&m.StartsWith("Testo troppo lungo"),m);
            Must(DomainRules.FieldLabel("zzz_campo")==DomainRules.UnknownField&&DomainRules.InField("title")=="nel campo «titolo»","labels");
            foreach(var f in new[]{"observed_on","as_of","weather_date","commissioned_on","value","temp_avg_c","base_temp_c","point_id","rule_code","procedure_ref","unit_code",
                "reading_kind","privacy_class","order_type","document_type","page","page_size","year","building","billing_period","renewal_type","cost_type","evidence_ref","severity","comparator"})
                Must(DomainRules.KnownField(f)&&!DomainRules.FieldLabel(f).Contains('_'),"no words for "+f);
            Must(Refused(()=>DomainRules.Required("","document_type"))=="Campo obbligatorio mancante: tipo di documento.","required");
            Must(Refused(()=>DomainRules.Date("x","observed_on"))=="Data non valida: data della lettura.","date");
            Must(InputGuard.Unreadable("$.portfolio_id").Contains("«portafoglio»")&&InputGuard.Unreadable("$.lines[0].gross_chf").Contains("«importo lordo»"),"json path");
            Must(!InputGuard.Unreadable("$.zzz_campo").Contains("zzz")&&!InputGuard.Unreadable(null).Contains('_'),"json path unknown");
            // through the services: a value that is not in the list, and the alarm rule fields
            using var w=new World(root);var ops=new OperationsService(w.Db);
            m=Refused(()=>ops.CreateOrder(w.Manager,new WorkOrderCreate(w.Pid,w.B1,null,null,"Perdita","","NORMAL","PIZZA",null,"prova"),"contract-check-v0419-0001",new string('a',64)));
            Must(m.StartsWith("Valore non ammesso: tipo di intervento"),m);
            m=Refused(()=>new AlarmService(w.Db).AddRule(w.Manager,new AlarmRuleCreate(w.Pid,1,"","GT","1",1,60,null,"HIGH","proc","prova")));
            Must(m=="Campo obbligatorio mancante: codice della regola.",m);
        });
        check("V0419 INVOICE the same invoice with an invisible character or another kind of space is a duplicate",()=>
        {
            string k=CanonicalInvoice.Canonical("DUP-1");
            foreach(var cp in new[]{0x200B,0x00AD,0xFEFF,0x2060,0x200C,0x200D,0x200E,0x180E})
                Must(CanonicalInvoice.Canonical("DUP"+char.ConvertFromUtf32(cp)+"-1")==k,$"U+{cp:X4} in the number");
            // found by the independent verification: blanks that are not of the "format" category let the same invoice in again
            foreach(int cp in new[]{0x034F,0xFE00,0xFE0F,0x3164,0x115F,0x1160,0x2800,0x17B4,0x180B,0xFFA0,0xE0100})
                Must(CanonicalInvoice.Canonical("DUP"+char.ConvertFromUtf32(cp)+"-1")==k,$"blank U+{cp:X4} in the number");
            InputGuard.Text("Cuore \u2764\uFE0F e tasto 1\uFE0F\u20E3","title");   // the variation selector stays accepted in a text: an emoji needs it
            string s=CanonicalInvoice.Canonical("Dup SA");
            foreach(var v in new[]{"Dup\u200BSA","Dup\u00A0SA","Dup\u2009SA","Dup\u3000SA","  DUP   sa ","Dup\tSA"})Must(CanonicalInvoice.Canonical(v)==s,"supplier: "+v);
            Must(CanonicalInvoice.Canonical("DUP-1")!=CanonicalInvoice.Canonical("DUP-2")&&CanonicalInvoice.Canonical("MÜLLER SA")==CanonicalInvoice.Canonical("Müller SA"),"different numbers stay different");
            using var w=new World(root);var fin=new FinancialService(w.Db);
            InvoiceCreate Invoice(string supplier,string number)=>new(w.Pid,"INVOICE",supplier,number,"2026-05-20","100.00","prova",new(){new(1,"OPEX","PUL","100.00","2026-01-01","2026-12-31",new(){new(w.B1,2026,"100.00","DIRECT","prova")})});
            fin.CreateInvoice(w.Manager,Invoice("Dup SA","DUP-1"),"contract-check-v0419-dup-01",new string('a',64));
            int n=0;
            foreach(var (sup,no) in new[]{("Dup SA","DUP\u200B-1"),("Dup SA","DUP\u00AD-1"),("Dup\u200BSA","DUP-1"),("Dup SA","\uFEFFDUP-1"),("Dup SA","DUP\u200C-1")})
            {
                n++;
                try{fin.CreateInvoice(w.Manager,Invoice(sup,no),$"contract-check-v0419-dup-{n+1:00}",new string((char)('b'+n),64));throw new Exception("registered twice: "+no+" / "+sup);}
                catch(InvalidOperationException e){Must(e.Message=="Documento già registrato",e.Message);}
            }
            Must(w.Count("SELECT COUNT(*) FROM fm_documents")==1,"one invoice only");
        });
        check("V0419 DATES hours worked, an inspection and an installation cannot be in the future",()=>
        {
            string tomorrow=DateOnly.FromDateTime(DateTime.Today).AddDays(1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            string today=DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            Must(!DomainRules.MayBeFuture("performed_on")&&!DomainRules.MayBeFuture("inspected_on")&&!DomainRules.MayBeFuture("installed_on")&&DomainRules.MayBeFuture("due_on"),"past-only fields");
            using var w=new World(root);var ops=new OperationsService(w.Db);var fac=new FacilityService(w.Db);
            Must(Refused(()=>ops.RecordTime(w.Manager,new WorkTimeCreate(w.Pid,1,tomorrow,"Tecnico",30,"prova")))=="La data non può essere futura: data di esecuzione.","hours worked tomorrow");
            Must(Refused(()=>fac.CreateAsset(w.Manager,new CreateAsset(w.Pid,w.B1,"Caldaia",null,tomorrow,"prova"),"contract-check-v0419-asset1",new string('a',64)))=="La data non può essere futura: data dell'ispezione.","inspection tomorrow");
            long asset=Tree(fac.CreateAsset(w.Manager,new CreateAsset(w.Pid,w.B1,"Caldaia",null,today,"prova"),"contract-check-v0419-asset2",new string('b',64))).GetProperty("id").GetInt64();
            Must(Refused(()=>ops.UpsertSpec(w.Manager,new AssetSpecUpsert(w.Pid,asset,"m","m","s","l",tomorrow,null,"HIGH",null,"prova")))=="La data non può essere futura: data di installazione.","installation tomorrow");
            ops.UpsertSpec(w.Manager,new AssetSpecUpsert(w.Pid,asset,"m","m","s","l",today,tomorrow,"HIGH",null,"prova")); // the warranty may end in the future
            ops.CreateOrder(w.Manager,new WorkOrderCreate(w.Pid,w.B1,null,null,"Futuro","","NORMAL","CORRECTIVE",tomorrow,"prova"),"contract-check-v0419-0002",new string('c',64)); // a due date may be in the future
        });
    }
}
