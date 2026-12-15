using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.35 · The pure rules of «Uso semplice» (docs/designs/analisi-telemetria.md sections 16 and 17): changing the configuration from the page without losing the fields the page does not
/// manage, the view with no password and no key, the code proposed from a name, the same sentences from the file and from the form, the rotation of the 20 dated copies, the text of the
/// register of changes, the pure decision that refuses a request that is not from this page (also for a non-loopback address, which a test cannot always simulate), the category of a failed
/// connection, how an address would be read, the state of a sensor (transmits / mute / never), the sentence of the collection point that does not answer, and the start without a
/// configuration. The real program is tried by tools/test_uso_v0435.py and tools/browser_uso_v0435.mjs.
/// </summary>
static class V0435Checks1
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

    // The checks do not reference ASP.NET Core: HostString and PathString are made by reflection from the shared framework of the runtime (found next to the one running).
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

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const string Secret = "segretissima99";
    private const string Key = "chiave-di-prova-lunga-0123456789";
    private static string FileText(string sensors = "", string extra = "", string host = "127.0.0.1")
        => "{\n  \"punto_di_raccolta\": { \"indirizzo\": \"" + host + "\", \"porta\": 1883, \"utente\": \"mario\", \"password\": \"" + Secret + "\", \"tls\": false },\n"
         + "  \"ascolto\": {\n    \"indirizzo\": \"localhost\",\n    \"porta\": 8766,\n    \"chiave\": \"" + Key + "\"\n  },\n"
         + "  \"sensori\": [" + sensors + "],\n  \"stime_occupanti\": [],\n  \"modelli\": []" + extra + "\n}\n";
    private const string S1 = "{\"codice\":\"S1\",\"nome\":\"Sala\",\"indirizzo\":\"a/b\",\"valore\":\"\",\"unita\":\"ppm\",\"tipo\":\"INSTANT\",\"intervallo_atteso_secondi\":300}";
    private static (object? Config, List<string> Errors) Parse(string root, string text)
    {
        var r = Call(T(root, "SwissFm.Collector.LettoreConfigurazione"), "Analizza", text, null, null)!;
        return (r.GetType().GetField("Item1")!.GetValue(r), (List<string>)r.GetType().GetField("Item2")!.GetValue(r)!);
    }
    private static JsonObject Tree(string root, string text) => (JsonObject)Call(T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione"), "Albero", text)!;
    private static string Block(string text, string name)
    {
        int i = text.IndexOf("\"" + name + "\":", StringComparison.Ordinal);
        if (i < 0) return "";
        int d = 0, j = text.IndexOf('{', i);
        for (int k = j; k < text.Length; k++) { if (text[k] == '{') d++; else if (text[k] == '}' && --d == 0) return text[i..(k + 1)]; }
        return "";
    }

    public static void Run(Action<string, Action> check, string root)
    {
        var mod = () => T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione");

        check("CONTRACT v0.4.35 unione: cambiare punto o sensore non perde i campi che la pagina non gestisce (ascolto, chiave, consensi, modelli, stime) e il file resta indentato", () =>
        {
            string text = FileText(S1, ",\n  \"consenti_ascolto_in_chiaro\": false");
            var before = Block(text, "ascolto");
            var tree = Tree(root, text);
            Call(mod(), "ImpostaPunto", tree, new JsonObject { ["indirizzo"] = "192.0.2.9", ["porta"] = 1884, ["utente"] = "anna", ["tls"] = true, ["password_azione"] = "mantieni" });
            var args = new object?[] { tree, new JsonObject { ["nuovo"] = true, ["nome"] = "Temperatura sala", ["indirizzo"] = "a/t", ["tipo_di_misura"] = "temperatura" }, true, null };
            Call(mod(), "ImpostaSensore", args);
            // R0 REV8 · The file is written with the line ending of the system (CRLF on Windows, by design: Testo); the comparison is on the content.
            string after = ((string)Call(mod(), "Testo", tree)!).Replace("\r\n", "\n");
            Must(Block(after, "ascolto") == before, "the block «ascolto» (with the key) is the same, character for character: " + Block(after, "ascolto"));
            Must(after.Contains("\"consenti_ascolto_in_chiaro\": false"), "the consent field is kept");
            Must(after.Contains("\"modelli\": []") && after.Contains("\"stime_occupanti\": []"), "models and estimates are kept");
            Must(after.Contains("\n  \"sensori\": [\n"), "the file stays indented and readable: " + after);
            var (cfg, errors) = Parse(root, after);
            Must(cfg is not null, "the result is a valid configuration: " + string.Join("|", errors));
            var sensors = (JsonArray)tree["sensori"]!;
            Must(sensors.Count == 2 && (string)sensors[0]!["codice"]! == "S1", "the sensor already there is kept");
            Must((string)sensors[1]!["unita"]! == "C" && (string)sensors[1]!["tipo"]! == "INSTANT", "«Temperatura (°C)» sets unit and kind together");
            Must((string)tree["punto_di_raccolta"]!["password"]! == Secret, "«mantieni» keeps the saved password");
            Must((string)args[3]! == "TEMPERATURA-SALA", "the code of the new sensor comes from its name: " + args[3]);
        });

        check("CONTRACT v0.4.35 password: «sostituisci» e «togli»; nel testo del registro non c'è mai la password; togliere un sensore toglie anche la sua stima e tiene le letture (lo dice)", () =>
        {
            var tree = Tree(root, FileText(S1));
            string a = (string)Call(mod(), "ImpostaPunto", tree, new JsonObject { ["indirizzo"] = "127.0.0.1", ["porta"] = "1883", ["password_azione"] = "sostituisci", ["password"] = "nuovissima-77" })!;
            Must((string)tree["punto_di_raccolta"]!["password"]! == "nuovissima-77" && !a.Contains("nuovissima") && !a.Contains(Secret) && a.Contains("sostituita"), "register line for a new password: " + a);
            string b = (string)Call(mod(), "ImpostaPunto", tree, new JsonObject { ["indirizzo"] = "127.0.0.1", ["password_azione"] = "togli" })!;
            Must((string)tree["punto_di_raccolta"]!["password"]! == "" && b.Contains("tolta") && !b.Contains("nuovissima"), "register line for a removed password: " + b);
            string c = (string)Call(mod(), "ImpostaPunto", Tree(root, FileText(S1)), new JsonObject { ["indirizzo"] = "x", ["password_azione"] = "mantieni", ["utente"] = "mario" })!;
            Must(!c.Contains(Secret) && !c.Contains(Key) && !c.Contains("mario"), "no password, key or user name in the line: " + c);
            string r = (string)Call(mod(), "TogliSensore", tree, "S1")!;
            Must(r.Contains("letture restano") && ((JsonArray)tree["sensori"]!).Count == 0, "removal: " + r);
            try { Call(mod(), "TogliSensore", tree, "S1"); Must(false, "removing a missing sensor must say so"); }
            catch (TargetInvocationException e) { Must(e.InnerException!.Message.Contains("non trovato"), "sentence for a missing sensor: " + e.InnerException!.Message); }
            try { Call(mod(), "ImpostaPunto", Tree(root, FileText(S1)), new JsonObject { ["indirizzo"] = "", ["porta"] = 1 }); Must(false, "an empty address must be refused"); }
            catch (TargetInvocationException e) { Must(Prop(e.InnerException!, "Campo") as string == "indirizzo", "the field of the error is «indirizzo»"); }
        });

        check("CONTRACT v0.4.35 vista per la pagina: mai password né chiave, solo password_impostata / chiave_impostata; i sei tipi di misura in italiano", () =>
        {
            var (cfg, errors) = Parse(root, FileText(S1));
            Must(cfg is not null, "valid: " + string.Join("|", errors));
            string json = JsonSerializer.Serialize(Call(mod(), "Vista", cfg)!, Relaxed);
            Must(!json.Contains(Secret) && !json.Contains(Key), "no secret in the view");
            Must(json.Contains("\"password_impostata\":true") && json.Contains("\"chiave_impostata\":true"), "only the two flags: " + json);
            Must(!json.Contains("\"password\"") && !json.Contains("\"chiave\""), "no field named password or chiave");
            foreach (string n in new[] { "CO₂ (ppm)", "Temperatura (°C)", "Umidità (%)", "Potenza (kW)", "Contatore di energia (kWh)", "Contatore d'acqua (m³)", "Acceso/spento", "Altro…" })
                Must(json.Contains(n), "the choice «" + n + "» is in the view");
            var (empty, _) = Parse(root, FileText(S1).Replace(Secret, ""));
            Must(JsonSerializer.Serialize(Call(mod(), "Vista", empty)!, Relaxed).Contains("\"password_impostata\":false"), "no password: the flag is false");
            Must((string)Call(mod(), "TipoDiMisuraDi", "ppm", "INSTANT")! == "co2" && (string)Call(mod(), "TipoDiMisuraDi", "kWh", "CUMULATIVE")! == "energia" && (string)Call(mod(), "TipoDiMisuraDi", "ppm", "CUMULATIVE")! == "altro", "kind of measure from unit and kind");
        });

        check("CONTRACT v0.4.35 codice proposto dal nome: maiuscolo, senza accenti, spazi e segni → «-», unico, mai vuoto", () =>
        {
            string P(string? n, params string[] used) => (string)Call(mod(), "ProponiCodice", n, used)!;
            Must(P("CO₂ sala prova") == "CO2-SALA-PROVA", P("CO₂ sala prova"));
            Must(P("Sala Riunioni è  calda!") == "SALA-RIUNIONI-E-CALDA", P("Sala Riunioni è  calda!"));
            Must(P("CO₂ sala prova", "CO2-SALA-PROVA") == "CO2-SALA-PROVA-2" && P("CO₂ sala prova", "CO2-SALA-PROVA", "CO2-SALA-PROVA-2") == "CO2-SALA-PROVA-3", "unique among the existing ones");
            Must(P("") == "SENSORE" && P(null) == "SENSORE" && P("***") == "SENSORE", "never empty");
            Must(P(new string('a', 100)).Length <= 40, "at most 40 characters");
            foreach (string n in new[] { "Ufficio 1° piano", "Cantina (est)", "È già così", "Temperatura sala" })
            {
                var (cfg, errors) = Parse(root, FileText("{\"codice\":\"" + P(n) + "\",\"nome\":\"x\",\"indirizzo\":\"a/b\",\"valore\":\"\",\"unita\":\"ppm\",\"tipo\":\"INSTANT\"}"));
                Must(cfg is not null, "the proposed code of «" + n + "» is accepted by the file: " + P(n) + " " + string.Join("|", errors));
            }
        });

        check("CONTRACT v0.4.35 validazione riusata: la stessa frase dal file scritto a mano e dal modulo; la frase arriva senza il nome tecnico del campo e col campo del modulo", () =>
        {
            string bad = "{\"codice\":\"S2\",\"nome\":\"Nuovo\",\"indirizzo\":\"a/c\",\"valore\":\"\",\"unita\":\"ppm\",\"tipo\":\"INSTANT\",\"intervallo_atteso_secondi\":5}";
            var (c0, fileErrors) = Parse(root, FileText(S1 + "," + bad));
            Must(c0 is null && fileErrors.Count == 1 && fileErrors[0].StartsWith("Campo «sensori[2].intervallo_atteso_secondi»: "), "the file says: " + string.Join("|", fileErrors));
            var tree = Tree(root, FileText(S1));
            var args = new object?[] { tree, new JsonObject { ["nuovo"] = true, ["nome"] = "Nuovo", ["codice"] = "S2", ["indirizzo"] = "a/c", ["tipo_di_misura"] = "co2", ["intervallo_atteso_secondi"] = "5" }, true, null };
            Call(mod(), "ImpostaSensore", args);
            var (c1, formErrors) = Parse(root, (string)Call(mod(), "Testo", tree)!);
            Must(c1 is null && formErrors.SequenceEqual(fileErrors), "the whole resulting configuration gives the very same sentence: " + string.Join("|", formErrors));
            int? pos = (int?)Call(mod(), "PosizioneSensore", tree, "S2", true);
            Must(pos == 2, "position of the new sensor: " + pos);
            var assoc = Call(mod(), "Associa", formErrors[0], pos)!;
            string field = (string)assoc.GetType().GetField("Item1")!.GetValue(assoc)!, sentence = (string)assoc.GetType().GetField("Item2")!.GetValue(assoc)!;
            Must(field == "intervallo_atteso_secondi" && !sentence.Contains("«") && !sentence.Contains("sensori[") && sentence.Length > 10 && char.IsUpper(sentence[0]), "field and sentence for the form: " + field + " / " + sentence);
            var other = Call(mod(), "Associa", fileErrors[0], 1)!;
            Must(other.GetType().GetField("Item1")!.GetValue(other) is null, "an error about another sensor is not tied to this form's field");
            var punto = Call(mod(), "Associa", "Campo «punto_di_raccolta.porta»: deve essere un numero.", null)!;
            Must((string?)punto.GetType().GetField("Item1")!.GetValue(punto) == "porta", "a field of the collection point");
            var free = Call(mod(), "Associa", "Il file non è scritto come previsto.", 1)!;
            Must(free.GetType().GetField("Item1")!.GetValue(free) is null && (string)free.GetType().GetField("Item2")!.GetValue(free)! == "Il file non è scritto come previsto.", "a sentence without field stays as it is");
        });

        check("CONTRACT v0.4.35 copie datate: nome che si ordina nel tempo; si tengono le ultime 20, si tolgono le più vecchie, si lasciano stare gli altri file", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "v0435copie_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            try
            {
                Must((int)mod().GetField("CopieDaTenere")!.GetRawConstantValue()! == 20, "20 copies are kept");
                var t0 = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);
                var names = new List<string>();
                for (int i = 0; i < 25; i++)
                {
                    string n = (string)Call(mod(), "NomeCopia", "sensori.json", t0.AddMilliseconds(i * 700))!;
                    names.Add(n); File.WriteAllText(Path.Combine(dir, n), "{}");
                }
                File.WriteAllText(Path.Combine(dir, "mio-appunto.txt"), "da non toccare");
                File.WriteAllText(Path.Combine(dir, "sensori_nota.json"), "da non toccare");
                Must(names.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(names), "names sort in time order");
                Must(names[0] == "sensori_20261130_100000_000.json", "the name: " + names[0]);
                int removed = (int)Call(mod(), "PotaCopie", dir, "sensori.json", 20)!;
                var left = Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToList();
                Must(removed == 5, "5 removed: " + removed);
                Must(left.Count(n => n!.StartsWith("sensori_2026")) == 20, "20 copies left");
                Must(names.Skip(5).All(left.Contains) && !left.Contains(names[0]) && !left.Contains(names[4]), "the 5 oldest are the ones removed");
                Must(left.Contains("mio-appunto.txt") && left.Contains("sensori_nota.json"), "files that are not copies are never removed");
                Must((int)Call(mod(), "PotaCopie", dir, "sensori.json", 20)! == 0, "nothing more to remove");
                Must((int)Call(mod(), "PotaCopie", Path.Combine(dir, "non-esiste"), "sensori.json", 20)! == 0, "a missing folder is not an error");
            }
            finally { Directory.Delete(dir, true); }
        });

        check("CONTRACT v0.4.35 rifiuto: Rifiuta decide per indirizzo non loopback, Host, Origin, Sec-Fetch-Site, gettone e Content-Type (anche dove la prova col programma non può simulare)", () =>
        {
            var rc = T(root, "SwissFm.Collector.Impostazioni.RotteConfigurazione");
            var token = Activator.CreateInstance(T(root, "SwissFm.Collector.Impostazioni.Gettone"))!;
            string good = (string)Prop(token, "Valore")!;
            Must(good.Length >= 32 && good != (string)Prop(Activator.CreateInstance(T(root, "SwissFm.Collector.Impostazioni.Gettone"))!, "Valore")!, "the token is long and different at every start");
            (int Stato, string Frase)? D(string remote, string host, string? origin, string? site, string? tok, string? type, bool write = true, int port = 8766)
            {
                var r = Call(rc, "Rifiuta", IPAddress.Parse(remote), Host(host), port, origin, site, tok, token, type, write);
                if (r is null) return null;
                return ((int)r.GetType().GetField("Item1")!.GetValue(r)!, (string)r.GetType().GetField("Item2")!.GetValue(r)!);
            }
            const string H = "127.0.0.1:8766", O = "http://127.0.0.1:8766", J = "application/json";
            Must(D("127.0.0.1", H, O, "same-origin", good, J) is null, "everything right: goes on");
            Must(D("::1", "[::1]:8766", "http://[::1]:8766", "same-origin", good, J) is null, "IPv6 loopback goes on");
            Must(D("127.0.0.1", "localhost:8766", "http://localhost:8766", "same-origin", good, "application/json; charset=utf-8") is null, "localhost and a charset go on");
            Must(D("192.0.2.2", "192.0.2.2:8766", "http://192.0.2.2:8766", "same-origin", good, J)?.Stato == 403, "a request from another computer is refused, even if everything else is coherent");
            Must(D("10.1.2.3", H, O, "same-origin", good, J)?.Stato == 403 && D("203.0.113.9", H, O, "same-origin", good, J, false)?.Stato == 403, "refused from any non-loopback address, also for the reading");
            Must(D("127.0.0.1", "evil.example:8766", "http://evil.example:8766", "same-origin", good, J)?.Stato == 403, "a Host that is not the loopback (DNS rebinding)");
            Must(D("127.0.0.1", "127.0.0.1:9", O, "same-origin", good, J)?.Stato == 403, "a Host with the wrong port");
            Must(D("127.0.0.1", H, "http://evil.example", "same-origin", good, J)?.Stato == 403 && D("127.0.0.1", H, null, "same-origin", good, J)?.Stato == 403, "a foreign or a missing Origin");
            Must(D("127.0.0.1", H, "http://127.0.0.1:1", "same-origin", good, J)?.Stato == 403, "the Origin of another port");
            Must(D("127.0.0.1", H, O, "cross-site", good, J)?.Stato == 403 && D("127.0.0.1", H, O, "same-site", good, J)?.Stato == 403 && D("127.0.0.1", H, O, null, good, J)?.Stato == 403, "Sec-Fetch-Site must be «same-origin» for a write");
            Must(D("127.0.0.1", H, O, "same-origin", null, J)?.Stato == 403 && D("127.0.0.1", H, O, "same-origin", good + "x", J)?.Stato == 403 && D("127.0.0.1", H, O, "same-origin", "", J)?.Stato == 403, "missing, wrong or empty token");
            Must(D("127.0.0.1", H, O, "same-origin", good, "text/plain")?.Stato == 415 && D("127.0.0.1", H, O, "same-origin", good, "application/x-www-form-urlencoded")?.Stato == 415 && D("127.0.0.1", H, O, "same-origin", good, null)?.Stato == 415, "only application/json is accepted");
            Must(D("127.0.0.1", H, null, null, null, null, false) is null && D("127.0.0.1", H, null, "none", null, null, false) is null, "the reading of the configuration: no token needed, typed by hand is fine");
            Must(D("127.0.0.1", H, "http://evil.example", null, null, null, false)?.Stato == 403 && D("127.0.0.1", H, null, "cross-site", null, null, false)?.Stato == 403, "the reading refuses a foreign Origin or a cross-site request");
            Must(D("127.0.0.1", H, null, null, null, null, false, 8766) is null && D("127.0.0.1", "127.0.0.1:8767", null, null, null, null, false, 8766)?.Stato == 403, "the Host must have the port of the page");
            Must(!string.IsNullOrEmpty(D("192.0.2.2", H, O, "same-origin", good, J)?.Frase) && !D("192.0.2.2", H, O, "same-origin", good, J)!.Value.Frase.Contains(good), "a sentence in Italian and never the token");
            Must((bool)Call(rc, "EScrittura", Path_("/pagina/configurazione/punto"))! && !(bool)Call(rc, "EScrittura", Path_("/api/stato"))! && !(bool)Call(rc, "EScrittura", Path_("/pagina/configurazione"))!, "only the five routes of the page write");
            Must((int)rc.GetField("MaxCorpo")!.GetRawConstantValue()! == 64 * 1024, "the body is at most 64 KiB");
        });

        check("CONTRACT v0.4.35 apertura del browser: mai con --senza-browser o RACCOGLITORE_SENZA_BROWSER=1, mai su Linux senza schermo", () =>
        {
            var p = T(root, "SwissFm.Collector.Program");
            bool A(bool no, string? v, bool win, bool mac, string? d, string? w) => (bool)Call(p, "ApriBrowserAmmesso", no, v, win, mac, d, w)!;
            Must(A(false, null, true, false, null, null), "Windows: yes");
            Must(A(false, null, false, true, null, null), "macOS: yes");
            Must(!A(true, null, true, false, null, null) && !A(false, "1", true, false, null, null), "the option and the variable always win");
            Must(A(false, "0", true, false, null, null), "the variable only counts as «1»");
            Must(!A(false, null, false, false, null, null) && !A(false, null, false, false, "", ""), "Linux without a screen: no");
            Must(A(false, null, false, false, ":0", null) && A(false, null, false, false, null, "wayland-0"), "Linux with a screen: yes");
        });

        check("CONTRACT v0.4.35 categoria di un collegamento fallito: raggiungibile / rifiutato / certificato / tempo massimo / altro; mai un segreto nella frase", () =>
        {
            var pr = T(root, "SwissFm.Collector.Impostazioni.Prove");
            string C(Exception? e) => (string)Call(pr, "Categoria", e)!;
            string F(string c) => (string)Call(pr, "Frase", c)!;
            string dir = Path.GetDirectoryName(Collector(root).Location)!;
            var mqtt = Assembly.LoadFrom(Path.Combine(dir, "MQTTnet.dll"));
            Exception Failed(string text) => (Exception)Activator.CreateInstance(mqtt.GetType("MQTTnet.Adapter.MqttConnectingFailedException")!, text, null)!;
            Must(C(new System.Net.Sockets.SocketException(111)) == "irraggiungibile", "refused connection / no route");
            Must(C(new IOException("x", new System.Net.Sockets.SocketException(111))) == "irraggiungibile", "found inside another exception");
            Must(C(Failed("Connecting with MQTT server failed (BadUserNameOrPassword).")) == "rifiutato" && C(Failed("Connecting with MQTT server failed (NotAuthorized).")) == "rifiutato", "user or password refused");
            Must(C(new System.Security.Authentication.AuthenticationException("certificate")) == "certificato", "certificate");
            Must(C(new TimeoutException()) == "tempo_massimo" && C(new OperationCanceledException()) == "tempo_massimo", "time over");
            Must(C(new InvalidOperationException("boh")) == "non_riuscito" && C(null) == "non_riuscito", "anything else");
            foreach (string c in new[] { "collegato", "irraggiungibile", "rifiutato", "certificato", "tempo_massimo", "non_riuscito" })
                Must(F(c).Length > 30 && !F(c).Contains("Exception"), "a sentence for " + c);
            Must(F("irraggiungibile").Contains("raggiungibile") && F("rifiutato").Contains("password") && F("certificato").Contains("ertificato") && F("tempo_massimo").Contains("10 secondi"), "the sentences say what happened");
            Must(((TimeSpan)pr.GetField("TempoMassimoCollegamento")!.GetValue(null)!) == TimeSpan.FromSeconds(10) && ((TimeSpan)pr.GetField("TempoMassimoAscolto")!.GetValue(null)!) == TimeSpan.FromSeconds(30), "10 s for the connection, 30 s for listening");
        });

        check("CONTRACT v0.4.35 come verrebbe letto un messaggio: numero, JSON con i nomi proposti (al massimo 20, solo numeri e vero/falso), messaggio illeggibile", () =>
        {
            var pr = T(root, "SwissFm.Collector.Impostazioni.Prove");
            byte[] B(string s) => System.Text.Encoding.UTF8.GetBytes(s);
            object L(string s, string key) => Call(pr, "Leggi", B(s), key)!;
            var n = L("415.5", "");
            Must((bool)Prop(n, "Leggibile")! && (string)Prop(n, "Valore")! == "415.5" && !(bool)Prop(n, "OraDelSensore")! && ((IReadOnlyList<string>)Prop(n, "NomiValori")!).Count == 0, "a plain number");
            var j = L("{\"co2\":600,\"temperatura\":21.5,\"nota\":\"ciao\",\"acceso\":true}", "");
            Must(!(bool)Prop(j, "Leggibile")! && ((IReadOnlyList<string>)Prop(j, "NomiValori")!).OrderBy(x => x).SequenceEqual(new[] { "acceso", "co2", "temperatura" }), "JSON without a name: names are proposed: " + string.Join(",", (IReadOnlyList<string>)Prop(j, "NomiValori")!));
            // v0.4.38 (design 20.D) · the sentence no longer says «JSON … scegliere»: it says what the sensor sends and asks which one to register
            Must(((string)Prop(j, "Frase")!).Contains("Quale registrare?") && !((string)Prop(j, "Frase")!).Contains("JSON"), "and the sentence asks which one to register, without the word JSON");
            var k = L("{\"co2\":600,\"temperatura\":21.5}", "co2");
            Must((bool)Prop(k, "Leggibile")! && (string)Prop(k, "Valore")! == "600", "JSON with the right name");
            var w = L("{\"co2\":600}", "altro");
            Must(!(bool)Prop(w, "Leggibile")! && ((string)Prop(w, "Frase")!).Contains("non c'è"), "JSON with a name that is not there");
            var t = L("{\"v\":812,\"ts\":\"2026-11-30T10:00:00Z\"}", "v");
            Must((bool)Prop(t, "Leggibile")! && (bool)Prop(t, "OraDelSensore")!, "the clock of the sensor is noticed");
            var g = L("ciao a tutti", "");
            Must(!(bool)Prop(g, "Leggibile")! && ((IReadOnlyList<string>)Prop(g, "NomiValori")!).Count == 0 && ((string)Prop(g, "Frase")!).Length > 10, "text that is not a reading");
            var many = "{" + string.Join(",", Enumerable.Range(0, 40).Select(i => "\"v" + i + "\":" + i)) + "}";
            Must(((List<string>)Call(pr, "NomiProposti", B(many))!).Count == 20, "at most 20 names");
            Must(((List<string>)Call(pr, "NomiProposti", B("[1,2]"))!).Count == 0 && ((List<string>)Call(pr, "NomiProposti", B(""))!).Count == 0, "arrays and empty messages: none");
        });

        check("CONTRACT v0.4.35 stato di un sensore: trasmette (letture non rifiutate nelle ultime 2·T) / muto (da quando) / mai trasmesso", () =>
        {
            var rs = T(root, "SwissFm.Collector.Presentazione.RiepilogoSensori");
            var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
            (string S, DateTime? D) C(DateTime? last, DateTime? usable, int t = 300) { var r = Call(rs, "Classifica", last, usable, t, now)!; return ((string)r.GetType().GetField("Item1")!.GetValue(r)!, (DateTime?)r.GetType().GetField("Item2")!.GetValue(r)); }
            Must(C(null, null) == ("mai", null), "no reading ever: never transmitted");
            Must(C(now.AddSeconds(-10), now.AddSeconds(-10)).S == "trasmette", "a fresh reading");
            Must(C(now.AddSeconds(-600), now.AddSeconds(-600)).S == "trasmette", "exactly 2·T ago: still transmitting");
            var m = C(now.AddSeconds(-601), now.AddSeconds(-601));
            Must(m.S == "muto" && m.D == now.AddSeconds(-1), "mute: since the end of the last 2·T it covered: " + m.D);
            Must(C(now.AddSeconds(-5), null).S == "muto", "only rejected readings: not transmitting");
            Must(C(now.AddHours(-3), now.AddHours(-3), 10800).S == "trasmette", "T of 3 hours: 6 hours of tolerance");
            Must((string)Call(rs, "Istante", now)! == "2026-11-30T12:00:00Z", "the instant is written in UTC");
            Must(((string)rs.GetField("FraseMai")!.GetRawConstantValue()!).Contains("indirizzo") && ((string)rs.GetField("FraseMai")!.GetRawConstantValue()!).Contains("acceso"), "the sentence of a sensor that never transmitted says what to check");
        });

        check("CONTRACT v0.4.35 punto di raccolta che non risponde: «da N minuti» e cosa controllare; mai indirizzo, utente o password", () =>
        {
            var sc = T(root, "SwissFm.Collector.Acquisizione.StatoCollegamento");
            string Q(TimeSpan t) => (string)Call(sc, "DaQuanto", t)!;
            Must(Q(TimeSpan.FromSeconds(20)) == "meno di un minuto" && Q(TimeSpan.FromMinutes(1)) == "1 minuto" && Q(TimeSpan.FromMinutes(37)) == "37 minuti" && Q(TimeSpan.FromHours(3)) == "3 ore" && Q(TimeSpan.FromDays(3)) == "3 giorni", "the time in words");
            string F(int min, string c) => (string)Call(sc, "FraseNonRisponde", TimeSpan.FromMinutes(min), c)!;
            Must(F(37, "unreachable").Contains("da 37 minuti") && F(37, "unreachable").Contains("acceso") && F(37, "unreachable").Contains("indirizzo"), "unreachable: " + F(37, "unreachable"));
            Must(F(5, "refused").Contains("da 5 minuti") && F(5, "refused").Contains("password"), "refused");
            Must(F(5, "certificate").Contains("certificato") && F(5, "timeout").Contains("risposta"), "certificate and timeout");
            // v0.4.35 · the categories that the program really produces are the Italian codes of EsitoProva (a mismatch once sent every failure to the generic sentence)
            Must(F(5, "rifiutato").Contains("rifiuta l'utente o la password") && F(5, "certificato").Contains("certificato") && F(5, "tempo_massimo").Contains("non dà risposta") && F(5, "irraggiungibile").Contains("raggiungibile da questo computer"), "the Italian categories of EsitoProva each have their own sentence");
            Must(F(5, "boh").Contains("da 5 minuti") && F(5, "boh").Contains("Il programma riprova da solo"), "unknown category: all the checks, and that it retries");
        });

        check("CONTRACT v0.4.35 avvio senza configurazione: configurazione vuota valida, punto non impostato, nessun sensore, stato «da configurare»", () =>
        {
            var cfgT = T(root, "SwissFm.Collector.Configurazione");
            var empty = cfgT.GetProperty("Vuota", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            var point = Prop(empty, "Punto")!;
            Must(!(bool)Prop(point, "Impostato")! && ((System.Collections.ICollection)Prop(empty, "Sensori")!).Count == 0 && (int)Prop(point, "Porta")! == 1883, "empty point, no sensor");
            Must((bool)Prop(Prop(empty, "Ascolto")!, "Locale")!, "listening only on this computer");
            string? env = Environment.GetEnvironmentVariable("RACCOGLITORE_PORTA");
            if (string.IsNullOrEmpty(env)) Must((int)Prop(Prop(empty, "Ascolto")!, "Porta")! == 8766 && (int)Call(cfgT, "PortaPredefinita")! == 8766, "the usual port 8766");
            var (cfg, errors) = Parse(root, "{\"punto_di_raccolta\":{\"indirizzo\":\"\"},\"sensori\":[]}");
            Must(cfg is not null && !(bool)Prop(Prop(cfg, "Punto")!, "Impostato")!, "a file with no address and no sensor is valid: " + string.Join("|", errors));
            var (cfg2, e2) = Parse(root, FileText(""));
            Must(cfg2 is not null && (bool)Prop(Prop(cfg2, "Punto")!, "Impostato")!, "no sensors is valid, the point is set: " + string.Join("|", e2));
            var st = Activator.CreateInstance(T(root, "SwissFm.Collector.Acquisizione.StatoCollegamento"))!;
            st.GetType().GetMethod("DaConfigurare")!.Invoke(st, new object[] { true });
            var snap = st.GetType().GetMethod("Istantanea", Type.EmptyTypes)!.Invoke(st, null)!;
            Must((string)Prop(snap, "state")! == "UNCONFIGURED" && ((string)Prop(snap, "sentence")!).Contains("Primi passi"), "state «da configurare» with its sentence: " + Prop(snap, "sentence"));
            st.GetType().GetMethod("DaConfigurare")!.Invoke(st, new object[] { false });
            Must((string)Prop(st.GetType().GetMethod("Istantanea", Type.EmptyTypes)!.Invoke(st, null)!, "state")! != "UNCONFIGURED", "once configured the state changes");
        });

        check("CONTRACT v0.4.35 versione del Raccoglitore e della biblioteca (0.4.43.2 dal 07.12.2026; la biblioteca a tre numeri è sempre 0.4.43); i nomi delle viste nel testo della pagina", () =>
        {
            Must((string)T(root, "SwissFm.Collector.Program").GetField("Versione")!.GetValue(null)! == "0.4.44.24", "Collector version");
            Must(typeof(SwissFm.Analisi.Regole).Assembly.GetName().Version!.ToString(3) == "0.4.44", "library version: " + typeof(SwissFm.Analisi.Regole).Assembly.GetName().Version);
            string html = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", "index.html"));
            foreach (string v in new[] { "Adesso", "Qualità dei dati", "Letture scartate", "Misurato e previsto", "Impostazioni" })
                Must(html.Contains(">" + v + "<"), "the view «" + v + "» is named in the page");
            Must(!html.Contains("/api/"), "the page never writes a path of the interface");
        });
    }
}
