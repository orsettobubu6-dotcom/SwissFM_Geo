using System.Globalization;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.38 · The pure rules of «Uso semplice, terzo giro» (docs/designs/analisi-telemetria.md section 20): «Registra entrambi» (20.A, 20.1: what is added, what is refused and with which
/// field), the proposed name (20.B), the words of a result without «JSON» and with the numbers in the sentence (20.D), what is shown at the top (20.E, 20.2), the short sentence of a failed
/// test next to the whole one (20.H), «Avvia con Windows» (20.J, 20.3: the content of the file, the paths, the decision of the state, the file operations in a temporary folder, the request
/// that carries only on/off), the two new write routes with the same protections, and the texts of the page the ten points promise. The real routes are tried by tools/test_uso_v0438.py,
/// the real behaviour in a browser by tools/browser_uso_v0438.mjs. «Avvia con Windows» is NEVER tried on Windows: here only on Linux, with a temporary folder.
/// </summary>
static class V0438Checks1
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static Assembly? collector;
    private static Assembly Collector(string root)
    {
        if (collector is not null) return collector;
        foreach (string cfg in new[] { "Release", "Debug" })
        {
            string p = Path.Combine(root, "src", "SwissFm.Collector", "bin", cfg, "net10.0", "SwissFm.Raccoglitore.dll");
            if (File.Exists(p)) return collector = Assembly.LoadFrom(p);
        }
        throw new Exception("The collector is not built: build the solution first.");
    }
    private static Type T(string root, string name) => Collector(root).GetType(name) ?? throw new Exception(name + " not found");
    private static object? Call(Type t, string method, params object?[] args)
        => (t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Where(m => m.Name == method).OrderBy(m => m.GetParameters().Length == args.Length ? 0 : 1).FirstOrDefault()
            ?? throw new Exception(t.Name + "." + method + " not found")).Invoke(null, args);
    private static object? Prop(object o, string name) => (o.GetType().GetProperty(name) ?? throw new Exception(o.GetType().Name + "." + name + " not found")).GetValue(o);
    private static object? Field(object tuple, string item) => tuple.GetType().GetField(item)!.GetValue(tuple);
    private static string Const(Type t, string name) => (string)(t.GetField(name, BindingFlags.Public | BindingFlags.Static) ?? throw new Exception(t.Name + "." + name + " not found")).GetValue(null)!;
    private static string Page(string root, string name) => File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", name));

    private static Assembly? aspHttp;
    private static Type Asp(string name)
    {
        if (aspHttp is null)
        {
            string shared = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "Microsoft.AspNetCore.App"));
            string dir = Directory.GetDirectories(shared).OrderByDescending(x => x, StringComparer.Ordinal).First();
            AppDomain.CurrentDomain.AssemblyResolve += (_, a) => { string f = Path.Combine(dir, new AssemblyName(a.Name).Name + ".dll"); return File.Exists(f) ? Assembly.LoadFrom(f) : null; };
            aspHttp = Assembly.LoadFrom(Path.Combine(dir, "Microsoft.AspNetCore.Http.Abstractions.dll"));
        }
        return aspHttp.GetType("Microsoft.AspNetCore.Http." + name) ?? throw new Exception(name + " not found");
    }
    private static object Host(string h) => Activator.CreateInstance(Asp("HostString"), h)!;
    private static object Path_(string p) => Activator.CreateInstance(Asp("PathString"), p)!;

    /// <summary>The file seam of «Avvia con Windows» made to fail: it reads like the real one, and refuses to write and to delete (as an antivirus or a missing permission would).</summary>
    public class SeamCheNega : DispatchProxy
    {
        public object? Veri;
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            if (m!.Name is "Scrivi" or "Cancella") throw new UnauthorizedAccessException("denied by the check");
            return Veri!.GetType().GetMethod(m.Name)!.Invoke(Veri, args);
        }
    }

    public static void Run(Action<string, Action> check, string root)
    {
        var pr = () => T(root, "SwissFm.Collector.Impostazioni.Prove");
        var mc = () => T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione");
        byte[] B(string s) => Encoding.UTF8.GetBytes(s);

        check("CONTRACT v0.4.38 (20.A) «Registra entrambi», aggiunta: un sensore per valore, stesso indirizzo, codice proposto dal nome, unità e tipo dalla misura scelta, UNA riga per il registro con i codici", () =>
        {
            var root0 = (JsonObject)Call(mc(), "Scheletro")!;
            var req = JsonNode.Parse("""{"indirizzo":" sala/prova/clima ","sensori":[{"nome":"CO₂ sala","codice":"","valore":"co2","tipo_di_misura":"co2"},{"nome":"Temperatura sala","codice":"TEMP-1","valore":"temperatura","tipo_di_misura":"temperatura"}]}""")!.AsObject();
            object?[] args = { root0, req, null };
            string line = (string)mc().GetMethod("AggiungiSensori")!.Invoke(null, args)!;
            var codes = (List<string>)args[2]!;
            var s = (JsonArray)root0["sensori"]!;
            Must(s.Count == 2 && codes.SequenceEqual(new[] { "CO2-SALA", "TEMP-1" }), "two sensors, the first code proposed from the name, the second as given: " + string.Join(",", codes));
            Must((string)s[0]!["indirizzo"]! == "sala/prova/clima" && (string)s[1]!["indirizzo"]! == "sala/prova/clima" && (string)s[0]!["valore"]! == "co2" && (string)s[1]!["valore"]! == "temperatura", "the same address, each its own value");
            Must((string)s[0]!["unita"]! == "ppm" && (string)s[0]!["tipo"]! == "INSTANT" && (string)s[1]!["unita"]! == "C" && (int)s[0]!["intervallo_minimo_secondi"]! == 60 && (int)s[0]!["intervallo_atteso_secondi"]! == 300, "unit and kind from the measure, the usual intervals");
            Must(line == "Sensori aggiunti insieme (2) dall'indirizzo sala/prova/clima: CO2-SALA, TEMP-1", "one line for the register: " + line);
            Must((int)mc().GetField("MaxSensoriInsieme")!.GetValue(null)! == 8 && (int)pr().GetField("MaxInsieme")!.GetValue(null)! == 8, "at most 8 together, the same number for the page and for the route");
        });

        check("CONTRACT v0.4.38 (20.A) «Registra entrambi», rifiuti con il campo della riga: codice doppio o già usato, coppia indirizzo+valore doppia o già configurata, valore vuoto, misura non scelta, 0 o 9 sensori", () =>
        {
            var ex = T(root, "SwissFm.Collector.Impostazioni.ModificaNonValida");
            (string? Field, string Text) No(string existing, string request)
            {
                var r = (JsonObject)Call(mc(), "Scheletro")!;
                if (existing.Length > 0) r["sensori"] = JsonNode.Parse(existing);
                try { mc().GetMethod("AggiungiSensori")!.Invoke(null, new object?[] { r, JsonNode.Parse(request)!.AsObject(), null }); }
                catch (TargetInvocationException t) when (ex.IsInstanceOfType(t.InnerException)) { return ((string?)Prop(t.InnerException!, "Campo"), t.InnerException!.Message); }
                throw new Exception("accepted: " + request);
            }
            const string one = """[{"codice":"CO2-A","nome":"a","indirizzo":"sala/a","valore":"co2","unita":"ppm","tipo":"INSTANT"}]""";
            string S(string items) => "{\"indirizzo\":\"sala/a\",\"sensori\":[" + items + "]}";
            string I(string name, string code, string value, string type = "co2") => "{\"nome\":\"" + name + "\",\"codice\":\"" + code + "\",\"valore\":\"" + value + "\",\"tipo_di_misura\":\"" + type + "\"}";
            var a = No("", S(I("x", "K", "co2") + "," + I("y", "K", "temperatura")));
            Must(a.Field == "sensori.1.codice" && a.Text.Contains("«K» è già usato"), "a code written twice in the request: the second row: " + a);
            a = No(one, S(I("x", "CO2-A", "temperatura")));
            Must(a.Field == "sensori.0.codice" && a.Text.Contains("già usato da un altro sensore"), "a code already used: " + a);
            a = No("", S(I("x", "", "co2") + "," + I("y", "", "co2")));
            Must(a.Field == "sensori.1.valore" && a.Text.Contains("scritto due volte"), "the same value twice in the request: " + a);
            a = No(one, S(I("t", "", "temperatura") + "," + I("x", "", "co2")));
            Must(a.Field == "sensori.1.valore" && a.Text.Contains("già registrato da un altro sensore"), "a pair address + value already configured: " + a);
            a = No("", S(I("x", "", "")));
            Must(a.Field == "sensori.0.valore", "an empty name of the value: " + a);
            a = No("", S(I("", "", "co2")));
            Must(a.Field == "sensori.0.nome", "an empty name: " + a);
            foreach (string type in new[] { "", "altro", "inventato" }) { a = No("", S(I("x", "", "co2", type))); Must(a.Field == "sensori.0.tipo_di_misura" && a.Text.StartsWith("Scegliere che cosa misura"), "a kind of measure that is not chosen («" + type + "»): " + a); }
            a = No("", S(""));
            Must(a.Field == "sensori" && a.Text.Contains("da 1 a 8"), "no sensor: " + a);
            a = No("", S(string.Join(",", Enumerable.Range(0, 9).Select(i => I("n" + i, "", "v" + i)))));
            Must(a.Field == "sensori" && a.Text.Contains("da 1 a 8"), "nine sensors: " + a);
            a = No("", "{\"indirizzo\":\"\",\"sensori\":[" + I("x", "", "co2") + "]}");
            Must(a.Field == "indirizzo", "no address: " + a);
            a = No("", "{\"indirizzo\":\"sala/a\",\"sensori\":\"tutti\"}");
            Must(a.Field == "sensori", "«sensori» is not a list: " + a);
            a = No("", "{\"indirizzo\":\"sala/a\",\"sensori\":[{\"nome\":7,\"valore\":\"co2\",\"tipo_di_misura\":\"co2\"}]}");
            Must(a.Field == "sensori.0.nome", "a name that is not a text: " + a);
            // the sentences of the validation of the file are mapped to the row of the form: the sensors added are the last of the file
            (string? F, string X) Map(string sentence, int total, int count) { var r = Call(mc(), "AssociaInsieme", sentence, total, count)!; return ((string?)Field(r, "Item1"), (string)Field(r, "Item2")!); }
            Must(Map("Campo «sensori[4].nome»: troppo lungo (al massimo 200 caratteri).", 5, 2) == ("sensori.0.nome", "Troppo lungo (al massimo 200 caratteri)."), "sensori[4] of 5, 2 added: the first row");
            Must(Map("Campo «sensori[5].codice»: x", 5, 2).F == "sensori.1.codice" && Map("Campo «sensori[5].unita»: x", 5, 2).F == "sensori.1.tipo_di_misura" && Map("Campo «sensori[5].indirizzo»: x", 5, 2).F == "indirizzo", "code, unit (the list «Che cosa misura») and the address, which is one field for all");
            Must(Map("Campo «sensori[3].nome»: x", 5, 2).F is null && Map("Campo «punto_di_raccolta.porta»: x", 5, 2).F is null && Map("senza campo", 5, 2) == (null, "senza campo"), "a sentence about another sensor or another part has no field of this form");
        });

        check("CONTRACT v0.4.38 (20.B) il nome proposto per un sensore: la parola della misura (o il nome del valore) e l'indirizzo; per un numero solo, la misura detta dall'indirizzo oppure l'indirizzo; al massimo 200 caratteri", () =>
        {
            string N(string? topic, string? value) => (string)Call(pr(), "ProponiNome", topic, value)!;
            Must(N("sala/prova/clima", "co2") == "CO₂ sala/prova/clima" && N("sala/prova/clima", "temperatura") == "Temperatura sala/prova/clima", "co2 and temperatura: " + N("sala/prova/clima", "co2") + " | " + N("sala/prova/clima", "temperatura"));
            Must(N("edificio/sala-1", "dati.umidita_rel") == "Umidità edificio/sala-1" && N("q/1", "kwh") == "Contatore di energia q/1" && N("q/1", "kw") == "Potenza q/1", "humidity, energy, power");
            Must(N("sala/a", "pressione") == "pressione sala/a", "an unknown name of a value: the name itself and the address");
            Must(N("edificio/sala-1/co2", "") == "CO₂ edificio/sala-1/co2" && N("edificio/sala-1/co2", null) == "CO₂ edificio/sala-1/co2", "only a number: the measure the address says");
            Must(N("sala/prova/num", "") == "sala/prova/num" && N("", "") == "" && N(null, null) == "", "only a number and nothing recognised: the address alone");
            Must(N(new string('a', 199) + "/co2", "co2").Length == 200, "never longer than the limit of the file");
            var both = Call(pr(), "NomiPerSensori", "sala/a", new[] { "co2", "x" })!;
            var byName = (Dictionary<string, string>)Field(both, "Item2")!;
            Must((string)Field(both, "Item1")! == "sala/a" && byName["co2"] == "CO₂ sala/a" && byName["x"] == "x sala/a", "the proposals for a message: for the address and for each name");
        });

        check("CONTRACT v0.4.38 (20.D) le parole del risultato: «Il sensore manda N numeri: co2 = 812, temperatura = 21,5. Quale registrare?», virgola per i decimali, mai «JSON»; i casi di prima restano frasi semplici", () =>
        {
            object L(string s, string key) => Call(pr(), "Leggi", B(s), key)!;
            string F(object r) => (string)Prop(r, "Frase")!;
            var two = L("{\"co2\": 812, \"temperatura\": 21.5}", "");
            Must(F(two) == "Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5. Quale registrare?", "two numbers: " + F(two));
            Must((string?)Prop(two, "Riassunto") == "co2 = 812, temperatura = 21,5" && !(bool)Prop(two, "Leggibile")!, "the short summary: " + Prop(two, "Riassunto"));
            var values = ((System.Collections.IEnumerable)Prop(two, "Valori")!).Cast<object>().Select(v => (string)Prop(v, "Nome")! + "|" + (string)Prop(v, "Testo")! + "|" + (bool)Prop(v, "Numero")!).ToList();
            Must(values.SequenceEqual(new[] { "co2|812|True", "temperatura|21,5|True" }), "the values with their text: " + string.Join(" ", values));
            Must(F(L("{\"co2\": 1493.25}", "")) == "Il sensore manda 1 numero: co2 = 1493,25. Confermarlo con il pulsante qui sotto.", "one number, no thousands separator: " + F(L("{\"co2\": 1493.25}", "")));
            Must(F(L("{\"co2\": 600, \"acceso\": true, \"aperto\": false}", "")) == "Il sensore manda 3 valori: co2 = 600, acceso = sì, aperto = no. Quale registrare?", "numbers and true/false are «valori»: " + F(L("{\"co2\": 600, \"acceso\": true, \"aperto\": false}", "")));
            Must(F(L("{\"dati\":{\"t\": -3.5}}", "")) == "Il sensore manda 1 numero: dati.t = -3,5. Confermarlo con il pulsante qui sotto.", "a nested name: " + F(L("{\"dati\":{\"t\": -3.5}}", "")));
            string wrong = F(L("{\"co2\": 600}", "altro"));
            Must(wrong == "Il nome del valore scritto non c'è nel messaggio. Il sensore manda 1 numero: co2 = 600. Confermarlo con il pulsante qui sotto.", "a name that is not in the message: " + wrong);
            string many = F(L("{" + string.Join(",", Enumerable.Range(1, 11).Select(i => "\"v" + i.ToString(Inv) + "\":" + i.ToString(Inv))) + "}", ""));
            Must(many.StartsWith("Il sensore manda 11 numeri: v1 = 1, ") && many.Contains("v8 = 8 e altri 3. Quale registrare?") && !many.Contains("v9 ="), "more than 8: the first 8 and how many more: " + many);
            var plain = L("19.5", "");
            Must(F(plain) == "Verrebbe letto il valore 19.5, senza l'ora del sensore (varrà l'ora di arrivo)." && (string?)Prop(plain, "Riassunto") == "19,5" && ((System.Collections.ICollection)Prop(plain, "Valori")!).Count == 0, "a plain number: the sentence of before; the summary with the comma: " + F(plain));
            var chosen = L("{\"co2\": 812, \"temperatura\": 21.5}", "co2");
            Must((bool)Prop(chosen, "Leggibile")! && F(chosen).StartsWith("Verrebbe letto il valore 812,") && (string?)Prop(chosen, "Riassunto") == "co2 = 812, temperatura = 21,5", "a chosen name: read, and the summary still lists the values");
            var text = L("ciao", "");
            Must(F(text) == "Il programma non riesce a leggere un valore da questo messaggio." && Prop(text, "Riassunto") is null, "a text that is not a number: " + F(text));
            var big = L(new string('9', 5000), "");
            Must(F(big) == "Il messaggio è troppo lungo: il programma non lo legge." && Prop(big, "Riassunto") is null, "too long: " + F(big));
            foreach (var r in new[] { two, plain, chosen, text, big, L("{\"a\":1}", "b") }) Must(!F(r).Contains("JSON", StringComparison.OrdinalIgnoreCase), "no «JSON» in a sentence: " + F(r));
            string msg = (string)Call(pr(), "FraseMessaggio", true, two)!;
            Must(msg == "È arrivato un messaggio (era conservato dal punto di raccolta: potrebbe non essere recente). " + F(two), "the sentence of a message keeps saying when it was retained: " + msg);
            // the names proposed are the same as before (v0.4.35), in the same order
            Must(((List<string>)Call(pr(), "NomiProposti", B("{\"co2\":600,\"t\":{\"a\":1,\"b\":\"x\"},\"on\":true,\"nome non valido\":3}"))!).SequenceEqual(new[] { "co2", "t.a", "on" }), "NomiProposti unchanged");
        });

        check("CONTRACT v0.4.38 (20.E) che cosa si vede in alto, deciso in un solo posto: riepilogo e viste solo con un sensore; «Collegamento» con un sensore, o col punto impostato (qualunque stato), o col servizio fermo", () =>
        {
            var rs = T(root, "SwissFm.Collector.Presentazione.RiepilogoSensori");
            (bool R, bool C, bool V) Alto(int sensors, bool point, string state) { var r = Call(rs, "InAlto", sensors, point, state)!; return ((bool)Field(r, "Item1")!, (bool)Field(r, "Item2")!, (bool)Field(r, "Item3")!); }
            Must(Alto(0, false, "UNCONFIGURED") == (false, false, false), "first start: only the title and the first steps");
            Must(Alto(0, true, "CONNECTED") == (false, true, false) && Alto(0, true, "WAITING") == (false, true, false), "point set, no sensor: the connection box whatever it says (a fault is never hidden)");
            Must(Alto(0, false, "STOPPED") == (false, true, false), "the receiving service stopped: the box is shown even without a point");
            Must(Alto(1, true, "CONNECTED") == (true, true, true) && Alto(2, false, "UNCONFIGURED") == (true, true, true) && Alto(1, true, "WAITING") == (true, true, true), "with a sensor everything is shown");
            string web = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Web.cs"));
            Must(web.Contains("RiepilogoSensori.InAlto(config.Sensori.Count+inventedCount,config.Punto.Impostato,(string)snap.state)") && web.Contains("int inventedCount=prova.Attivi?.Config.Sensori.Count??0;") && web.Contains("in_alto=new{riepilogo=top.Riepilogo,collegamento=top.Collegamento,viste=top.Viste}"), "the state carries the decision (in_alto)");
            string js = Page(root, "pagina.js");
            Must(js.Contains("var a = st.in_alto || { riepilogo: true, collegamento: true, viste: true }") && js.Contains("document.getElementById('sez-collegamento').hidden = false;   // v0.4.38 (design 20.2): a fault is never hidden"), "the page only applies it, and shows the box when the program does not answer");
        });

        check("CONTRACT v0.4.38 (20.H) guasti: una frase corta (al massimo 60 caratteri) accanto alla spiegazione intera, nello stesso posto; le risposte portano frase_breve; la pagina non riscrive i testi", () =>
        {
            var ep = T(root, "SwissFm.Collector.Impostazioni.EsitoProva");
            string Short(string c) => (string)Call(pr(), "FraseBreve", c)!;
            string Long(string c) => (string)Call(pr(), "Frase", c)!;
            foreach (string c in new[] { "collegato", "irraggiungibile", "rifiutato", "certificato", "tempo_massimo", "non_riuscito", "qualunque" })
                Must(Short(c).Length is > 5 and <= 60 && Short(c).EndsWith('.') && Short(c) != Long(c) && Short(c).Length < Long(c).Length, "category " + c + ": " + Short(c));
            Must(Short("irraggiungibile") == "Nessuna risposta a questo indirizzo e a questa porta." && Short("rifiutato") == "Utente o password rifiutati." && Short("certificato") == "Certificato non valido." && Short("tempo_massimo") == "Nessuna risposta entro 10 secondi." && Short("x") == "Il collegamento non è riuscito.", "the short sentences");
            foreach (string name in new[] { "FraseBreveNessunoQui", "FraseBreveNessunMessaggio", "FraseBreveNessunMessaggioQui", "FraseBreveNonPermesso" }) Must(Const(pr(), name).Length <= 60, name + ": " + Const(pr(), name));
            Must(Const(pr(), "FraseBreveNessunoQui") == "Nessuna risposta su questa porta." && (string)Call(pr(), "BreveNessuno", 30, true)! == Const(pr(), "FraseBreveNessunMessaggioQui") && (string)Call(pr(), "BreveNessuno", 30, false)! == Const(pr(), "FraseBreveNessunMessaggio"), "nobody on this computer; no message in 30 seconds");
            // the short sentence follows the same decision as the long one
            var refused = new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused);
            Must((string)Call(pr(), "FraseBreveFallimento", refused, "irraggiungibile", "localhost")! == "Nessuna risposta su questa porta." && (string)Call(pr(), "FraseFallimento", refused, "irraggiungibile", "localhost")! == Const(pr(), "FraseNessunoQui"), "refused on this computer: both sentences are the «nobody here» ones");
            Must((string)Call(pr(), "FraseBreveFallimento", refused, "irraggiungibile", "192.168.1.9")! == Short("irraggiungibile") && (string)Call(pr(), "FraseBreveFallimento", null, "rifiutato", "localhost")! == Short("rifiutato"), "another computer, or another category: the sentence of the category");
            var outcome = Activator.CreateInstance(ep, "rifiutato", Long("rifiutato"))!;
            Must((string)Prop(outcome, "Breve")! == "Utente o password rifiutati." && (string)Prop(outcome, "Frase")! == Long("rifiutato"), "an outcome carries both");
            string routes = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "RotteConfigurazione.cs"));
            Must(routes.Split("frase_breve=r.Breve").Length - 1 == 3, "the three answers (prova-collegamento, prova-indirizzo, ascolta-tutto) carry frase_breve");
            string imp = Page(root, "impostazioni.js");
            foreach (string c in new[] { "irraggiungibile", "rifiutato", "certificato", "tempo_massimo", "x" }) Must(!imp.Contains(Short(c)) && !imp.Contains(Long(c)), "the page does not repeat a sentence of the program: " + Short(c));
            Must(!imp.Contains("Nessuna risposta su questa porta") && !imp.Contains("Nessun messaggio in 30 secondi") && !imp.Contains("Su questo computer nessun punto di raccolta"), "nor the others");
            Must(imp.Contains("el('summary', null, 'Cosa fare')") && imp.Contains("guasto(e, r.corpo.frase_breve, r.corpo.frase, 'Non è stato salvato nulla: correggere e riprovare, oppure «Salva lo stesso».')") && imp.Contains("guasto(esito, r.corpo.frase_breve, r.corpo.frase)") && imp.Contains("guasto(st, j.frase_breve, j.frase)"), "«Cosa fare» for the three tests; «Non è stato salvato nulla» stays outside");
        });

        check("CONTRACT v0.4.38 (20.J) «Avvia con Windows», funzioni pure: contenuto del file (ASCII, CRLF, percorsi fra virgolette, % raddoppiato, --senza-browser), percorsi, decisione dello stato, quando non è disponibile", () =>
        {
            var aa = T(root, "SwissFm.Collector.Impostazioni.AvvioAutomatico");
            string text = (string)Call(aa, "Contenuto", @"C:\Raccoglitore 100%\SwissFm.Raccoglitore.exe")!;
            Must(text == "@echo off\r\nrem Raccoglitore dei sensori - avvio automatico, scritto dalla pagina del programma (Impostazioni). Si toglie dalla pagina o cancellando questo file.\r\ncd /d \"C:\\Raccoglitore 100%%\"\r\nstart \"Raccoglitore dei sensori\" /min \"C:\\Raccoglitore 100%%\\SwissFm.Raccoglitore.exe\" --senza-browser\r\n", "the content: " + text);
            Must(text.All(ch => ch is '\r' or '\n' or (>= ' ' and <= '~')) && !text.Replace("\r\n", "").Contains('\n') && !text.Replace("\r\n", "").Contains('\r') && text.Split("\r\n").Length == 5, "ASCII only, CRLF only, four lines");
            foreach (string bad in new[] { @"C:\Caffè\SwissFm.Raccoglitore.exe", "C:\\a\"b\\x.exe", "C:\\a\nb\\x.exe", "" })
            {
                Must(!(bool)Call(aa, "PercorsoScrivibile", bad)!, "not writable in an ASCII .cmd: " + bad);
                try { Call(aa, "Contenuto", bad); throw new Exception("content written for " + bad); } catch (TargetInvocationException t) when (t.InnerException is ArgumentException) { /* refused */ }
            }
            var paths = Call(aa, "Percorsi", @"C:\Users\anna\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup")!;
            Must((string)Field(paths, "Item1")! == @"C:\Users\anna\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\Raccoglitore dei sensori.cmd" && (string)Field(paths, "Item2")! == @"C:\Users\anna\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\Raccoglitore dei sensori.lnk", "the two files, in the Startup folder: " + Field(paths, "Item1"));
            // the name of the shortcut is the one the existing Avvio_automatico_SI.cmd creates and Avvio_automatico_NO.cmd removes
            string link = Const(aa, "NomeCollegamento");
            foreach (string f in new[] { "Avvio_automatico_SI.cmd", "Avvio_automatico_NO.cmd" }) Must(File.ReadAllText(Path.Combine(root, "packaging", "raccoglitore", f)).Contains("Join-Path $d '" + link + "'"), f + " uses the shortcut «" + link + "»");
            Must(Const(aa, "NomeFile") == "Raccoglitore dei sensori.cmd", "the name of the file");
            (bool D, bool A, string F) Decide(bool file, bool same, bool lnk) { var s = Call(aa, "Decidi", file, same, lnk)!; return ((bool)Prop(s, "Disponibile")!, (bool)Prop(s, "Attivo")!, (string)Prop(s, "Frase")!); }
            Must(Decide(false, false, false) == (true, false, Const(aa, "FraseNonAttivo")), "nothing there: not active");
            Must(Decide(true, true, false) == (true, true, Const(aa, "FraseAttivo")) && Decide(true, true, true) == (true, true, Const(aa, "FraseAttivo")), "our file: active");
            Must(Decide(false, false, true) == (true, true, Const(aa, "FraseAttivoCollegamento")), "only the shortcut of Avvio_automatico_SI.cmd: active, and the sentence says which way");
            Must(Decide(true, false, false) == (true, true, Const(aa, "FraseAttivoAltro")), "a file that starts another copy: active, and it says so");
            string? Not(bool win, string? startup, string? exe) => (string?)Call(aa, "NonDisponibile", win, startup, exe);
            Must(Not(false, null, "/usr/bin/x") == Const(aa, "FraseSoloWindows") && Not(false, @"C:\s", @"C:\p\SwissFm.Raccoglitore.exe") == Const(aa, "FraseSoloWindows"), "not Windows");
            Must(Not(true, @"C:\s", null) == Const(aa, "FraseNonEseguibile") && Not(true, @"C:\s", @"C:\Program Files\dotnet\dotnet.exe") == Const(aa, "FraseNonEseguibile") && Not(true, @"C:\s", "x.exe") == Const(aa, "FraseNonEseguibile"), "not started from its own executable");
            Must(Not(true, @"C:\s", @"C:\Caffè\SwissFm.Raccoglitore.exe") == Const(aa, "FrasePercorso") && Not(true, "", @"C:\p\SwissFm.Raccoglitore.exe") == Const(aa, "FraseCartella"), "a path that cannot be written; no Startup folder");
            Must(Not(true, @"C:\s", @"C:\p\SwissFm.Raccoglitore.exe") is null, "available");
            foreach (string name in new[] { "FraseSoloWindows", "FraseNonEseguibile", "FrasePercorso", "FraseCartella", "FraseAttivo", "FraseAttivoCollegamento", "FraseAttivoAltro", "FraseNonAttivo" })
                Must(!Const(aa, name).Contains('\\') && !Const(aa, name).Contains(":/") && Const(aa, name).EndsWith('.'), "a sentence, never a path: " + name);
        });

        check("CONTRACT v0.4.38 (20.J) «Avvia con Windows», file in una cartella temporanea: accendere scrive solo quel file, spegnere toglie il file e il collegamento di Avvio_automatico_SI.cmd e nient'altro; i guasti hanno una frase", () =>
        {
            var aa = T(root, "SwissFm.Collector.Impostazioni.AvvioAutomatico");
            var seam = T(root, "SwissFm.Collector.Impostazioni.IFileAvvio");
            var real = Activator.CreateInstance(T(root, "SwissFm.Collector.Impostazioni.FileAvvioVeri"))!;
            string dir = Path.Combine(Path.GetTempPath(), "swissfm-avvio-" + Guid.NewGuid().ToString("N")[..10]);
            Directory.CreateDirectory(dir);
            try
            {
                const string exe = @"C:\Raccoglitore\SwissFm.Raccoglitore.exe";
                object New(bool win, string? startup, string? path, object files) => Activator.CreateInstance(aa, win, startup, path, files)!;
                (bool D, bool A, string F) State(object a) { var s = aa.GetMethod("Stato")!.Invoke(a, null)!; return ((bool)Prop(s, "Disponibile")!, (bool)Prop(s, "Attivo")!, (string)Prop(s, "Frase")!); }
                (bool Ok, bool A, string F, string? Why) Set(object a, bool on) { var r = aa.GetMethod("Imposta")!.Invoke(a, new object[] { on })!; var s = Field(r, "Item2")!; return ((bool)Field(r, "Item1")!, (bool)Prop(s, "Attivo")!, (string)Prop(s, "Frase")!, (string?)Field(r, "Item3")); }
                string file = Path.Combine(dir, "Raccoglitore dei sensori.cmd"), link = Path.Combine(dir, "Raccoglitore dei sensori.lnk"), other = Path.Combine(dir, "Altro programma.lnk");
                File.WriteAllText(other, "x");
                var a = New(true, dir, exe, real);
                Must(State(a) == (true, false, Const(aa, "FraseNonAttivo")), "an empty Startup folder: not active");
                var on = Set(a, true);
                Must(on.Ok && on.A && on.F == Const(aa, "FraseAttivo") && on.Why is null, "turned on: " + on);
                Must(File.ReadAllBytes(file).AsSpan().SequenceEqual(Encoding.ASCII.GetBytes((string)Call(aa, "Contenuto", exe)!)) && Directory.GetFiles(dir).Length == 2, "exactly the content of the pure function, and nothing else is written");
                Must(State(a) == (true, true, Const(aa, "FraseAttivo")) && Set(a, true).Ok && Directory.GetFiles(dir).Length == 2, "the state is read from the disk; turning on twice changes nothing");
                // the program was moved: the file starts another copy; turning on again writes it for this one
                var moved = New(true, dir, @"D:\Nuova cartella\SwissFm.Raccoglitore.exe", real);
                Must(State(moved) == (true, true, Const(aa, "FraseAttivoAltro")), "another folder: active, but for another copy");
                Must(Set(moved, true).F == Const(aa, "FraseAttivo") && File.ReadAllText(file).Contains(@"D:\Nuova cartella\SwissFm.Raccoglitore.exe"), "turned on again: written for this copy");
                var off = Set(moved, false);
                Must(off.Ok && !off.A && off.F == Const(aa, "FraseNonAttivo") && !File.Exists(file) && File.Exists(other), "turned off: only that file is deleted: " + off);
                Must(Set(moved, false).Ok, "turning off twice is not an error");
                // the shortcut created by Avvio_automatico_SI.cmd: the state is true, turning on does not write a second start, turning off removes it
                File.WriteAllBytes(link, new byte[] { 0x4c, 0, 0, 0 });
                Must(State(a) == (true, true, Const(aa, "FraseAttivoCollegamento")), "the shortcut alone: active");
                var onLink = Set(a, true);
                Must(onLink.Ok && onLink.A && !File.Exists(file) && File.Exists(link), "turning on with the shortcut there writes nothing (it would be a second start)");
                File.WriteAllBytes(file, Encoding.ASCII.GetBytes((string)Call(aa, "Contenuto", exe)!));
                var offBoth = Set(a, false);
                Must(offBoth.Ok && !offBoth.A && !File.Exists(file) && !File.Exists(link) && File.Exists(other) && Directory.GetFiles(dir).Length == 1, "turning off removes BOTH, and only those two: " + string.Join(",", Directory.GetFiles(dir).Select(Path.GetFileName)));
                // faults: a folder that does not let write or delete
                var denied = typeof(DispatchProxy).GetMethod("Create", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)!.MakeGenericMethod(seam, typeof(SeamCheNega)).Invoke(null, null)!;
                ((SeamCheNega)denied).Veri = real;
                var locked = New(true, dir, exe, denied);
                var no = Set(locked, true);
                Must(!no.Ok && !no.A && no.Why is not null && no.Why.StartsWith("L'avvio automatico non si è potuto attivare") && no.Why.Contains("Avvio_automatico_SI.cmd") && !no.Why.Contains(dir) && !File.Exists(file), "writing denied: a sentence with what to do, the true state, no path: " + no);
                File.WriteAllBytes(link, new byte[] { 0x4c });
                var no2 = Set(locked, false);
                Must(!no2.Ok && no2.A && no2.Why is not null && no2.Why.StartsWith("L'avvio automatico non si è potuto togliere") && no2.Why.Contains("Avvio_automatico_NO.cmd") && File.Exists(link), "deleting denied: a sentence, and the state is still «active»: " + no2);
                File.Delete(link);
                var gone = Set(New(true, Path.Combine(dir, "non-esiste"), exe, real), true);
                Must(!gone.Ok && !gone.A && gone.Why is not null, "a Startup folder that does not exist: a sentence, nothing created: " + gone);
                Must(!Directory.Exists(Path.Combine(dir, "non-esiste")), "no folder is created");
                // not available: nothing is touched
                foreach (var na in new[] { New(false, dir, "/usr/share/dotnet/dotnet", real), New(true, dir, @"C:\Program Files\dotnet\dotnet.exe", real), New(true, dir, @"C:\Caffè\SwissFm.Raccoglitore.exe", real), New(true, "", exe, real) })
                {
                    var s = State(na); var r = Set(na, true);
                    Must(!s.D && !s.A && !r.Ok && r.Why == s.F && Directory.GetFiles(dir).Length == 1, "not available: said with a sentence, nothing written: " + s.F);
                }
                var here = Call(aa, "DiQuestoComputer")!;
                if (!OperatingSystem.IsWindows()) Must(State(here) == (false, false, Const(aa, "FraseSoloWindows")), "on this computer (not Windows) the switch is not offered");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception ex) { Console.Error.WriteLine("V0438Checks1: the temporary folder " + dir + " could not be removed (" + ex.Message + ")"); }
            }
        });

        check("CONTRACT v0.4.38 (20.A, 20.J) le due rotte di scrittura nuove (sensori, avvio-automatico): solo POST sotto /pagina/configurazione/, stesse protezioni, mai sotto /api; dalla richiesta dell'avvio arriva solo acceso/spento", () =>
        {
            var rc = T(root, "SwissFm.Collector.Impostazioni.RotteConfigurazione");
            bool W(string p) => (bool)Call(rc, "EScrittura", Path_(p))!;
            var all = (string[])rc.GetField("Scritture", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            Must(all.Take(8).SequenceEqual(new[] { "punto", "sensore", "sensore/togli", "prova-collegamento", "prova-indirizzo", "ascolta-tutto", "sensori", "avvio-automatico" }.Select(p => "/pagina/configurazione/" + p)) && all.Length == 10 && all.All(p => p.StartsWith("/pagina/configurazione/")), "the eight write routes of 0.4.38 first, in their order (ten since 0.4.40, all under /pagina/configurazione/): " + string.Join(" ", all));
            foreach (string p in new[] { "sensori", "avvio-automatico" })
                Must(W("/pagina/configurazione/" + p) && !W("/api/configurazione/" + p) && !W("/api/" + p) && !W("/pagina/" + p) && !W("/pagina/configurazione/" + p + "/x"), "write route, nowhere else: " + p);
            Must(!W("/pagina/configurazione/controlla-indirizzo") && !W("/pagina/configurazione"), "the check of an address is a reading");
            bool? Ask(string body) => (bool?)Call(rc, "RichiestaAvvio", JsonNode.Parse(body)!.AsObject());
            Must(Ask("{\"attivo\":true}") == true && Ask("{\"attivo\":false}") == false, "on and off");
            foreach (string bad in new[] { "{}", "{\"attivo\":\"true\"}", "{\"attivo\":1}", "{\"attivo\":null}", "{\"attivo\":true,\"cartella\":\"C:\\\\x\"}", "{\"attivo\":true,\"nome\":\"x.cmd\"}", "{\"attivo\":true,\"percorso\":\"..\\\\..\"}", "{\"Attivo\":true}", "{\"attivo\":[true]}" })
                Must(Ask(bad) is null, "anything but exactly on/off is refused: " + bad);
            string src = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "RotteConfigurazione.cs"));
            string block = src[src.IndexOf("app.MapPost(Radice+\"/avvio-automatico\"", StringComparison.Ordinal)..];
            Must(block.Contains("if(!await Ammesso(ctx,true))return;") && block.Contains("RichiestaAvvio(body) is not bool on") && !block.Contains("Testo(body") && !block.Contains("body[") && block.Contains("autostart.Imposta(on)"), "the route passes the checks first and reads nothing from the body but on/off");
            string many = src[src.IndexOf("app.MapPost(Radice+\"/sensori\"", StringComparison.Ordinal)..];
            many = many[..many.IndexOf("app.MapPost(", 10, StringComparison.Ordinal)];
            Must(many.Contains("if(!await Ammesso(ctx,true))return;") && many.Contains("await Corpo(ctx)") && many.Split("viva.Modifica(").Length - 1 == 1, "«Registra entrambi»: the same checks, the same body limit, ONE change of the file");
            string auto = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "AvvioAutomatico.cs"));
            Must(auto.Contains("Environment.GetFolderPath(Environment.SpecialFolder.Startup)") && auto.Contains("Environment.ProcessPath") && !auto.Contains("HttpContext") && !auto.Contains("Request"), "folder and executable come from the system, never from a request");
            string web = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Web.cs"));
            Must(web.Contains("private const string Csp=\"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'\";"), "the content security policy is the same, character for character");
        });

        check("CONTRACT v0.4.38 (20.B, 20.C, 20.D, 20.F, 20.G, 20.I, 20.J) i testi e le regole della pagina: ordine dei campi, pulsanti, aiuto di una riga, «Dettagli», una riga di viste che scorre, «Persone presenti», interruttore", () =>
        {
            string imp = Page(root, "impostazioni.js"), js = Page(root, "pagina.js"), css = Page(root, "pagina.css"), acss = Page(root, "analisi.css"), html = Page(root, "index.html"), an = Page(root, "analisi.js");
            int iInd = imp.IndexOf("f.appendChild(ind.wrap);", StringComparison.Ordinal), iProva = imp.IndexOf("f.appendChild(prova);", StringComparison.Ordinal), iNome = imp.IndexOf("singolo.appendChild(nome.wrap);", StringComparison.Ordinal), iTipo = imp.IndexOf("singolo.appendChild(tipo.wrap);", StringComparison.Ordinal);
            Must(iInd > 0 && iInd < iProva && iProva < iNome && iNome < iTipo && !imp.Contains("f.appendChild(nome.wrap)"), "20.B first the address, then the listening with the choice of the value, then the name, then the measure");
            Must(imp.Contains("f.proponiNome(j.nomi_proposti ? j.nomi_proposti[n] : null)") && imp.Contains("if (nomeAMano || !text || nome.input.value === text) return false;"), "20.B the name comes from the program and never replaces one typed by hand");
            Must(imp.Contains("bottone('Ascolta tutto per 30 secondi', { id: prefix + '-ascolta', 'class': 'azione primario' }") && imp.Contains("bottone('Prova questo indirizzo', { id: prefix + '-prova' }") && !imp.Contains("bottone('Prova', "), "20.C the emphasised button and the new name of the other");
            Must(imp.Contains("aiuto: 'Se non lo si conosce, premere «Ascolta tutto».' }") && !imp.Contains("Senza spazi e senza i segni") && imp.Contains("P + '/controlla-indirizzo?indirizzo='"), "20.G one line of help; the rules are asked to the program");
            Must(imp.Contains("el('details', { 'class': 'dettagli-messaggio', id: prefix + '-dettagli' })") && imp.Contains("el('summary', null, 'Dettagli')") && !imp.Contains("testo JSON") && !imp.Contains("Il messaggio contiene"), "20.D the raw message under «Dettagli»; no «JSON» and no second sentence written by the page");
            Must(imp.Contains("numeri.length === 2 ? 'Registra entrambi' : 'Registra tutti e ' + numeri.length") && imp.Contains("prefix === 'n' && numeri.length >= 2 && numeri.length <= (j.massimo_insieme || 8)") && imp.Contains("invia(P + '/sensori', body, undefined, { impronta: imp })"), "20.A the action, only for a new sensor, from 2 to 8 numbers, ONE request");
            Must(acss.Contains("@media (max-width:600px){\n  nav.viste{flex-wrap:nowrap;overflow-x:auto;") && acss.Contains("nav.viste button.vista{flex:none;white-space:nowrap}") && acss.Contains("min-height:44px;min-width:44px") && js.Contains("function vistaInVista(quale)") && an.Contains("if (C.vistaInVista) C.vistaInVista();"), "20.F one row that scrolls sideways; the chosen view is brought into sight");
            foreach (string v in new[] { ">Adesso<", ">Qualità dei dati<", ">Letture scartate<", ">Misurato e previsto<", ">Impostazioni<" }) Must(html.Contains(v), "20.F no view renamed or removed: " + v);
            Must(js.Contains("var conStima = st.sensori.some(function (s) { return s.stima_configurata; });") && html.Contains("id=\"th-persone\"") && css.Contains("#tabella td.senza-stima{display:none}"), "20.I «Persone presenti» only where an estimate is configured");
            Must(css.Contains("#tabella td.con-motivo .motivo-lettura{flex:0 0 100%;max-width:none}") && css.Contains("td.con-motivo .motivo-lettura{display:block;") && css.Contains("text-align:left"), "20.I the reason on a line of its own, left aligned");
            Must(imp.Contains("sw.input.setAttribute('role', 'switch');") && imp.Contains("invia(P + '/avvio-automatico', { attivo: vuole })") && imp.Contains("ref.avvio.wrap.hidden = !a.disponibile;"), "20.J the switch sends only on/off and is shown only where the program says so");
            Must(!imp.Contains("/api/") && !js.Contains("fetch('/api"), "never a path of the interface");
        });

        check("CONTRACT v0.4.38 versione 0.4.38 per il Raccoglitore e la biblioteca; SwissFM Geo resta 0.4.34; LEGGIMI con le novità della 0.4.38 sopra quelle della 0.4.37, ASCII con CRLF", () =>
        {
            Must((string)T(root, "SwissFm.Collector.Program").GetField("Versione")!.GetValue(null)! == "0.4.44.24" && Collector(root).GetName().Version!.ToString(3) == "0.4.44", "Collector version");
            Must(typeof(SwissFm.Analisi.Regole).Assembly.GetName().Version!.ToString(3) == "0.4.44", "library version");
            Must(File.ReadAllText(Path.Combine(root, "Directory.Build.props")).Contains("<VersionPrefix>0.4.44.24</VersionPrefix>"), "SwissFM Geo DEV version");
            string dir = Path.Combine(root, "packaging", "raccoglitore");
            byte[] bytes = File.ReadAllBytes(Path.Combine(dir, "LEGGIMI.txt"));
            string readme = Encoding.ASCII.GetString(bytes);
            Must(bytes.All(b => b < 128) && !readme.Replace("\r\n", "").Contains('\n') && !readme.Replace("\r\n", "").Contains('\r'), "LEGGIMI: ASCII, CRLF only");
            int n38 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.38", StringComparison.Ordinal), n37 = readme.IndexOf("NOVITA DELLA VERSIONE 0.4.37", StringComparison.Ordinal);
            Must(readme.StartsWith("RACCOGLITORE DEI SENSORI - versione 0.4.44.24") && n38 > 0 && n38 < n37, "the title and the news of 0.4.38 above those of 0.4.37");
            Must(readme.Contains("Registra\r\n           entrambi") && readme.Contains("Prova questo\r\n           indirizzo") && readme.Contains("due strade") && readme.Contains("Avvio_automatico_SI.cmd") && readme.Contains("Avvio_automatico_NO.cmd") && readme.Contains("Raccoglitore dei sensori.cmd"), "the first steps of 0.4.38 and both ways of the automatic start");
            foreach (string f in new[] { "Avvia_Raccoglitore.cmd", "Avvio_automatico_SI.cmd", "Avvio_automatico_NO.cmd" }) Must(File.Exists(Path.Combine(dir, f)), f + " stays in the package");
        });
    }
}
