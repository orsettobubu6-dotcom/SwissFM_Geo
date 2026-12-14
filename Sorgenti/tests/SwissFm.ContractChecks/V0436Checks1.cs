using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.36 · The pure rules of «Uso semplice, secondo giro» (docs/designs/analisi-telemetria.md section 18): the three steps of the first start decided in one place (18.10), what
/// «Ascolta tutto» remembers and its limits (18.4: at most 200 addresses, system addresses ignored, only the last message, at most 200 characters shown), the kind of measure proposed from
/// a name, the sentence «nobody answers on this computer» (18.7), the sixth write route with the same protections, and the texts of the page that the ten points promise (read from the
/// files of the page: the real behaviour in a browser is tried by tools/browser_uso_v0436.mjs, the real route by tools/test_uso_v0436.py).
/// </summary>
static class V0436Checks1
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

    private static string Page(string root, string name) => File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", name));
    private static object? Field(object tuple, string item) => tuple.GetType().GetField(item)!.GetValue(tuple);

    public static void Run(Action<string, Action> check, string root)
    {
        var pr = () => T(root, "SwissFm.Collector.Impostazioni.Prove");
        byte[] B(string s) => System.Text.Encoding.UTF8.GetBytes(s);

        check("CONTRACT v0.4.36 (18.10) i tre passi decisi in un solo posto: 1 punto impostato, 2 almeno un sensore, 3 almeno un sensore con una lettura; il passo in corso è il primo non fatto", () =>
        {
            var rs = T(root, "SwissFm.Collector.Presentazione.RiepilogoSensori");
            (bool P, bool S, bool L, int C) Passi(bool point, int sensors, int never) { var r = Call(rs, "PrimiPassi", point, sensors, never)!; return ((bool)Field(r, "Item1")!, (bool)Field(r, "Item2")!, (bool)Field(r, "Item3")!, (int)Field(r, "Item4")!); }
            Must(Passi(false, 0, 0) == (false, false, false, 1), "nothing set: step 1 in progress");
            Must(Passi(true, 0, 0) == (true, false, false, 2), "point set, no sensor: step 2 in progress");
            Must(Passi(true, 1, 1) == (true, true, false, 3), "one sensor that never transmitted: steps 1 and 2 done, step 3 waiting");
            Must(Passi(true, 1, 0) == (true, true, true, 0), "one sensor with a reading: all done");
            // the state of screenshot 06 of v0.4.35 (one transmits, one never did): steps 2 and 3 are DONE (the page said «da fare» for both)
            Must(Passi(true, 2, 1) == (true, true, true, 0), "one sensor transmits and one never did: all done, the steps are not shown");
            Must(Passi(true, 3, 3) == (true, true, false, 3), "three sensors, no reading at all: step 3 waiting");
            Must(Passi(false, 2, 0) == (false, true, true, 1), "sensors written by hand but no collection point: step 1 in progress, the others stay done");
        });

        check("CONTRACT v0.4.36 (18.4) «Ascolta tutto», elenco: conta i messaggi per indirizzo, tiene solo l'ultimo, ordine alfabetico, ultimo messaggio di al massimo 200 caratteri resi sicuri, letto con la regola di «Prova»", () =>
        {
            var list = Activator.CreateInstance(T(root, "SwissFm.Collector.Impostazioni.Prove+ElencoAscolto"))!;
            void Add(string? topic, string payload, bool retained = false, long? length = null) { var b = B(payload); list.GetType().GetMethod("Aggiungi")!.Invoke(list, new object?[] { topic, b, length ?? b.Length, retained }); }
            Add("z/ultimo", "1"); Add("a/clima", "{\"co2\":700,\"temperatura\":20}"); Add("a/clima", "{\"co2\":812,\"temperatura\":21.5}"); Add("a/num", "415.5", true);
            Add("a/lungo", new string('x', 500)); Add("a/controllo", "riga1\nriga2\u0007fine");
            var items = ((System.Collections.IEnumerable)list.GetType().GetMethod("Elenco")!.Invoke(list, null)!).Cast<object>().ToList();
            Must(items.Select(i => (string)Prop(i, "Indirizzo")!).SequenceEqual(new[] { "a/clima", "a/controllo", "a/lungo", "a/num", "z/ultimo" }), "alphabetical order: " + string.Join(",", items.Select(i => Prop(i, "Indirizzo"))));
            var clima = items[0];
            Must((long)Prop(clima, "Messaggi")! == 2 && ((string)Prop(clima, "Contenuto")!).Contains("812") && !((string)Prop(clima, "Contenuto")!).Contains("700"), "two messages counted, only the last one kept: " + Prop(clima, "Contenuto"));
            var read = Prop(clima, "Letto")!;
            Must(!(bool)Prop(read, "Leggibile")! && ((IReadOnlyList<string>)Prop(read, "NomiValori")!).OrderBy(x => x).SequenceEqual(new[] { "co2", "temperatura" }), "the names of the values are proposed as «Prova» does");
            var num = items[3];
            Must((bool)Prop(num, "Ritenuto")! && (bool)Prop(Prop(num, "Letto")!, "Leggibile")! && (string)Prop(Prop(num, "Letto")!, "Valore")! == "415.5" && ((string)Prop(num, "Frase")!).Contains("conservato"), "a retained plain number: read, and said to be retained: " + Prop(num, "Frase"));
            Must(((string)Prop(items[2], "Contenuto")!).Length <= 200, "the message shown is at most 200 characters: " + ((string)Prop(items[2], "Contenuto")!).Length);
            string safe = (string)Prop(items[1], "Contenuto")!;
            Must(!safe.Any(char.IsControl) && safe.Length <= 200, "control characters never reach the page: " + safe);
            Must((int)Prop(list, "Indirizzi")! == 5 && !(bool)Prop(list, "Altri")! && (long)Prop(list, "Ignorati")! == 0, "five addresses, no more, none ignored");
            // a message longer than the program reads: only its head is kept, and it is said
            int keep = (int)Call(T(root, "SwissFm.Collector.Impostazioni.Prove+ElencoAscolto"), "DaTenere", 100000L)!;
            Must(keep == 800 && (int)Call(T(root, "SwissFm.Collector.Impostazioni.Prove+ElencoAscolto"), "DaTenere", 4096L)! == 4096 && (int)Call(T(root, "SwissFm.Collector.Impostazioni.Prove+ElencoAscolto"), "DaTenere", 0L)! == 0, "bytes kept: all up to 4096, then 800: " + keep);
            Add("a/enorme", new string('9', keep), false, 100000);
            var big = ((System.Collections.IEnumerable)list.GetType().GetMethod("Elenco")!.Invoke(list, null)!).Cast<object>().First(i => (string)Prop(i, "Indirizzo")! == "a/enorme");
            Must(!(bool)Prop(Prop(big, "Letto")!, "Leggibile")! && ((string)Prop(Prop(big, "Letto")!, "Frase")!).Contains("troppo lungo") && ((string)Prop(big, "Contenuto")!).Length <= 200, "a message that is too long is not read as a number: " + Prop(Prop(big, "Letto")!, "Frase"));
        });

        check("CONTRACT v0.4.36 (18.4) «Ascolta tutto», limiti: al massimo 200 indirizzi (poi dice che ce ne sono altri), indirizzi di sistema «$…» e indirizzi non utilizzabili ignorati e contati", () =>
        {
            var type = T(root, "SwissFm.Collector.Impostazioni.Prove+ElencoAscolto");
            Must((int)type.GetField("MaxIndirizzi")!.GetRawConstantValue()! == 200, "the limit is 200 addresses");
            var list = Activator.CreateInstance(type)!;
            void Add(string? topic) => type.GetMethod("Aggiungi")!.Invoke(list, new object?[] { topic, B("1"), 1L, false });
            foreach (string bad in new[] { "$SYS/broker/uptime", "$share/x", "", null!, "con spazio/x", "a//b", "/a", "a/", new string('t', 201), "a/+/b", "a/#" }) Add(bad);
            Must((int)Prop(list, "Indirizzi")! == 0 && (long)Prop(list, "Ignorati")! == 11, "system and unusable addresses are ignored and counted: " + Prop(list, "Ignorati"));
            for (int i = 0; i < 200; i++) Add("s/" + i.ToString("000", Inv));
            Must((int)Prop(list, "Indirizzi")! == 200 && !(bool)Prop(list, "Altri")!, "exactly 200: all listed, nothing more");
            Add("s/000"); Add("s/199");
            Must((int)Prop(list, "Indirizzi")! == 200 && !(bool)Prop(list, "Altri")!, "a message on an address already listed is still counted, it is not «more»");
            Add("t/201"); Add("t/202"); Add("$SYS/x");
            Must((int)Prop(list, "Indirizzi")! == 200 && (bool)Prop(list, "Altri")! && (long)Prop(list, "Ignorati")! == 12, "the 201st address is not listed: the list says there are more");
            var items = ((System.Collections.IEnumerable)type.GetMethod("Elenco")!.Invoke(list, null)!).Cast<object>().ToList();
            Must(items.Count == 200 && items.All(i => ((string)Prop(i, "Indirizzo")!).StartsWith("s/")) && (long)Prop(items[0], "Messaggi")! == 2, "the list has the first 200 heard, with their counts");
            string F(int n, bool more) => (string)Call(pr(), "FraseElenco", n, more, 30)!;
            Must(F(0, false).Contains("Nessun messaggio in 30 secondi") && F(1, false).Contains("1 indirizzo") && F(7, false).Contains("7 indirizzi") && !F(7, false).Contains("altri"), "the sentences: " + F(0, false) + " | " + F(1, false));
            Must(F(200, true).Contains("Ce ne sono altri") && F(200, true).Contains("200"), "the sentence says that there are more: " + F(200, true));
            Must(((TimeSpan)pr().GetField("TempoMassimoAscolto")!.GetValue(null)!) == TimeSpan.FromSeconds(30), "30 seconds at most");
        });

        check("CONTRACT v0.4.36 (18.4) tipo di misura proposto dal nome del valore o dall'indirizzo: solo parole intere note, mai un'invenzione; i tipi sono quelli del modulo", () =>
        {
            string? P(string? name, string? address) => (string?)Call(pr(), "ProponiTipoDiMisura", name, address);
            Must(P("co2", null) == "co2" && P("dati.CO2", null) == "co2" && P("eco2", null) == "co2" && P("CO₂", null) == "co2", "CO₂");
            Must(P("temperatura", null) == "temperatura" && P("temp_c", null) == "temperatura" && P("clima.temperature", null) == "temperatura", "temperature");
            Must(P("umidita", null) == "umidita" && P("humidity", null) == "umidita", "humidity");
            Must(P("kwh", null) == "energia" && P("potenza_kw", null) == "potenza", "energy and power only from the unit in the name");
            Must(P("valore", null) is null && P("v", null) is null && P("contatore", null) is null && P("power", null) is null && P("tempo", null) == "temperatura", "an unknown word proposes nothing (and «tempo» is taken as «temp…»: a proposal, the person chooses)");
            Must(P(null, "edificio/sala-1/co2") == "co2" && P("", "edificio/sala/temperatura") == "temperatura" && P(null, "co2/sala/valore") is null, "from the LAST level of the address only");
            Must(P("umidita", "edificio/sala/co2") == "umidita", "the name of the value wins over the address");
            var mod = T(root, "SwissFm.Collector.Impostazioni.ModificheConfigurazione");
            var ids = ((System.Collections.IEnumerable)mod.GetField("TipiDiMisura")!.GetValue(null)!).Cast<object>().Select(t => (string)Prop(t, "Id")!).ToHashSet();
            foreach (string id in new[] { "co2", "temperatura", "umidita", "potenza", "energia" }) Must(ids.Contains(id), "the proposed kind «" + id + "» is one of the kinds of the form");
            var both = Call(pr(), "Proposte", "edificio/sala/clima", new List<string> { "co2", "temperatura", "batteria" })!;
            var byName = (Dictionary<string, string>)Field(both, "Item2")!;
            Must(Field(both, "Item1") is null && byName.Count == 2 && byName["co2"] == "co2" && byName["temperatura"] == "temperatura", "the proposals for a message: one for each known name, none for the others");
        });

        check("CONTRACT v0.4.36 (18.7) «su questo computer nessun punto di raccolta risponde»: solo per localhost / 127.0.0.1 / ::1 e solo se la connessione è rifiutata; dice Mosquitto, mai un collegamento esterno", () =>
        {
            var refused = new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused);
            var unreachable = new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostUnreachable);
            bool Q(Exception? e, string? host) => (bool)Call(pr(), "RifiutataQui", e, host)!;
            string F(Exception? e, string c, string? host) => (string)Call(pr(), "FraseFallimento", e, c, host)!;
            string here = (string)pr().GetField("FraseNessunoQui")!.GetRawConstantValue()!;
            foreach (string h in new[] { "localhost", "LOCALHOST", " localhost ", "127.0.0.1", "::1", "[::1]" })
                Must(Q(refused, h) && Q(new IOException("x", refused), h) && F(new Exception("y", refused), "irraggiungibile", h) == here, "refused on «" + h + "»");
            Must(!Q(refused, "192.0.2.10") && !Q(refused, "broker.example") && !Q(refused, null) && F(refused, "irraggiungibile", "192.0.2.10") == (string)Call(pr(), "Frase", "irraggiungibile")!, "another computer keeps the sentence of v0.4.35");
            Must(!Q(unreachable, "localhost") && !Q(new TimeoutException(), "localhost") && !Q(null, "localhost"), "only a REFUSED connection means that nothing listens");
            Must(F(refused, "rifiutato", "localhost") == (string)Call(pr(), "Frase", "rifiutato")! && F(refused, "tempo_massimo", "localhost") == (string)Call(pr(), "Frase", "tempo_massimo")!, "the other categories keep their sentence");
            Must(here.Contains("Su questo computer nessun punto di raccolta risponde a quella porta") && here.Contains("installare e avviare") && here.Contains("Mosquitto") && here.Contains("broker MQTT"), "the sentence says what to do: " + here);
            Must(!here.Contains("http") && !here.Contains("www.") && !here.Contains("localhost") && !here.Contains("127.0.0.1") && !here.Any(char.IsDigit), "only text: no link, no address, no number");
            Must((string)Call(pr(), "Categoria", refused)! == "irraggiungibile", "the category does not change (the sentence of the state at the top still finds it)");
        });

        check("CONTRACT v0.4.36 (18.4) la sesta rotta di scrittura: /pagina/configurazione/ascolta-tutto è una scrittura (solo POST, stesse protezioni), mai sotto /api; le altre cinque restano", () =>
        {
            var rc = T(root, "SwissFm.Collector.Impostazioni.RotteConfigurazione");
            bool W(string p) => (bool)Call(rc, "EScrittura", Path_(p))!;
            foreach (string p in new[] { "punto", "sensore", "sensore/togli", "prova-collegamento", "prova-indirizzo", "ascolta-tutto" })
                Must(W("/pagina/configurazione/" + p), "write route: " + p);
            Must(!W("/api/configurazione/ascolta-tutto") && !W("/api/ascolta-tutto") && !W("/pagina/ascolta-tutto") && !W("/pagina/configurazione/ascolta-tutto/x") && !W("/pagina/configurazione"), "nowhere else, never under /api");
            var all = (string[])rc.GetField("Scritture", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            // v0.4.38 (design 20.1, 20.3) · two more write routes («sensori», «avvio-automatico»): the six of 0.4.36 are still the first six, and every one is under /pagina/configurazione/
            Must(all.Length == 10 && all.Take(6).SequenceEqual(new[] { "punto", "sensore", "sensore/togli", "prova-collegamento", "prova-indirizzo", "ascolta-tutto" }.Select(p => "/pagina/configurazione/" + p)) && all.All(p => p.StartsWith("/pagina/configurazione/")), "the six write routes of 0.4.36 first (eight in all since 0.4.38, ten since 0.4.40), every one under /pagina/configurazione/: " + string.Join(" ", all));
            // the same pure decision as the other five (it is the route that calls it: see tools/test_uso_v0436.py for the refusals built by hand)
            var token = Activator.CreateInstance(T(root, "SwissFm.Collector.Impostazioni.Gettone"))!;
            object? D(string remote, string host, string? origin, string? site, string? tok, string? type) => Call(rc, "Rifiuta", IPAddress.Parse(remote), Host(host), 8766, origin, site, tok, token, type, true);
            string good = (string)Prop(token, "Valore")!;
            Must(D("127.0.0.1", "localhost:8766", "http://localhost:8766", "same-origin", good, "application/json") is null, "everything right: goes on");
            Must(D("192.0.2.2", "localhost:8766", "http://localhost:8766", "same-origin", good, "application/json") is not null && D("127.0.0.1", "localhost:8766", "http://localhost:8766", "same-origin", "x", "application/json") is not null
                && D("127.0.0.1", "localhost:8766", "http://evil.example", "same-origin", good, "application/json") is not null && D("127.0.0.1", "localhost:8766", "http://localhost:8766", "cross-site", good, "application/json") is not null
                && D("127.0.0.1", "localhost:8766", "http://localhost:8766", "same-origin", good, "text/plain") is not null, "not from this computer, wrong token, foreign origin, cross-site, not JSON: refused");
            string routes = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "RotteConfigurazione.cs"));
            int at = routes.IndexOf("app.MapPost(Radice+\"/ascolta-tutto\"", StringComparison.Ordinal);
            Must(at > 0, "the route is declared as a POST under the root of the family");
            string block = routes[at..];
            int admitted = block.IndexOf("Ammesso(ctx,true)", StringComparison.Ordinal), bodyAt = block.IndexOf("Corpo(ctx)", StringComparison.Ordinal), listen = block.IndexOf("Prove.AscoltaTutto(point", StringComparison.Ordinal);
            Must(admitted > 0 && bodyAt > admitted && listen > bodyAt, "first the refusal, then the body (JSON, at most 64 KiB), then the listening");
            Must(block.Contains("viva.Corrente.Punto") && !block[..listen].Contains("Testo(body") && block.Contains("CompareExchange(ref testAddress"), "only the SAVED collection point (nothing is read from the request) and one listening at a time, in the same place as «Prova»");
            Must(!block.Contains("viva.Modifica") && !block.Contains("archive") && !block.Contains("RegistraModifica") && !block.Contains("log."), "it changes no configuration, writes nothing in the archive, logs nothing");
            string prove = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "Prove.cs"));
            string heard = prove[prove.IndexOf("public static async Task<EsitoAscoltoTutto> AscoltaTutto", StringComparison.Ordinal)..];
            Must(heard.Contains("Opzioni(punto)") && heard.Contains("WithTopic(\"#\")") && !heard.Contains("Archivio.") && !heard.Contains("File."), "a temporary client (random name, clean session: Opzioni), every address, nothing written");
        });

        check("CONTRACT v0.4.36 (18.1, 18.2, 18.9) testi e forme della pagina: «Prima lettura: in attesa / arrivata», mai «Fatto: da fare»; «da fare» è un cerchio vuoto; il triangolo solo per avvisi; grafico con una sola lettura", () =>
        {
            string imp = Page(root, "impostazioni.js"), pag = Page(root, "pagina.js");
            Must(imp.Contains("'Prima lettura', pp.lettura ? 'arrivata' : 'in attesa'") && !imp.Contains("'Fatto'") && !imp.Contains("Fatto: da fare"), "the third step is «Prima lettura: in attesa / arrivata»");
            Must(imp.Contains("pp.punto ? 'fatto' : 'da fare'") && imp.Contains("pp.sensore ? 'fatto' : 'da fare'") && !System.Text.RegularExpressions.Regex.IsMatch(imp, @"passo\([^)]*,\s*false\s*,"), "steps 1 and 2 follow the state of the program (no fixed «false»)");
            Must(imp.Contains("st.primi_passi") && imp.Contains("C.shape(fatto ? true : 'fare')"), "the page reads the steps from the state and draws «da fare» with its own shape");
            int ring = pag.IndexOf("if (ok === 'fare')", StringComparison.Ordinal);
            Must(ring > 0 && pag.Substring(ring, 260).Contains("fill: 'none'") && pag.Substring(ring, 260).Contains("stroke: 'var(--tenue)'") && !pag.Substring(ring, 260).Contains("polygon"), "«da fare»: an empty grey circle, no triangle");
            Must(pag.Contains("cominciare dai «Primi passi».'; ok = 'fare';"), "the summary «Nessun sensore ancora» does not use the warning triangle");
            Must(pag.Contains("state === 'UNCONFIGURED' ? 'fare'"), "«Da configurare» does not use the warning triangle");
            Must(pag.Contains("'Una sola lettura: il grafico compare dalla seconda.'") && pag.Contains("'Nessuna lettura valida nelle ultime 24 ore.'"), "one reading: a sentence; zero readings: the sentence of before");
            int one = pag.IndexOf("pts.length === 1", StringComparison.Ordinal), zero = pag.IndexOf("pts.length === 0", StringComparison.Ordinal), drawing = pag.IndexOf("svg('svg', { 'class': 'grafico'", StringComparison.Ordinal);
            Must(zero > 0 && one > zero && drawing > one, "the two sentences are decided before the drawing is made");
        });

        check("CONTRACT v0.4.36 (18.3) motivo di «da verificare» in «Adesso»: un solo vocabolario dei motivi per tutta la pagina; la frase di ORA_INCERTA; lo stato porta il motivo dell'ultima lettura", () =>
        {
            string pag = Page(root, "pagina.js"), ana = Page(root, "analisi.js"), web = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Web.cs"));
            Must(pag.Contains("ORA_INCERTA: 'ora incerta: arrivata subito dopo il collegamento; le prossime saranno valide'"), "the sentence for ORA_INCERTA in «Adesso»");
            Must(System.Text.RegularExpressions.Regex.Matches(pag + ana, "VALORE_IMPOSSIBILE: '").Count == 1 && ana.Contains("var MOTIVI = C.motivi;") && pag.Contains("motivi: MOTIVI"), "the words of the reasons are written ONCE (pagina.js) and the view «Letture scartate» reads them from there");
            foreach (string code in new[] { "VALORE_IMPOSSIBILE", "INDICE_NEGATIVO", "INDICE_IN_CALO", "INDICE_FUORI_ORDINE", "MOTIVO_NON_REGISTRATO", "ORA_INCERTA" })
                Must(pag.Contains(code + ": '"), "the reason " + code + " has its words");
            Must(pag.Contains("s.ultima.qualita === 'VALID' ? '' : motivoAdesso(s.ultima.motivo)"), "the reason is shown only next to a reading that is not valid");
            Must(web.Contains("SELECT osservata_utc,valore_milli,qualita,motivo FROM letture WHERE codice=@p0 ORDER BY osservata_utc DESC LIMIT 1") && web.Contains("primi_passi=new{punto=steps.Punto,sensore=steps.Sensore,lettura=steps.Lettura,in_corso=steps.InCorso}"), "the state carries the reason of the last reading and the three steps");
            Must(web.Contains("\"SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture WHERE id>@p0"), "the contract GET /api/letture is not touched");
        });

        check("CONTRACT v0.4.36 (18.5, 18.6, 18.7, 18.8, 18.10) modulo del punto di raccolta e passi: localhost e 1883 come valori, un solo pulsante «Prova e salva», «Salva lo stesso», riga fissa «broker MQTT, per esempio Mosquitto», nascosto vuol dire nascosto", () =>
        {
            string imp = Page(root, "impostazioni.js"), css = Page(root, "pagina.css"), html = Page(root, "index.html");
            Must(imp.Contains("set('p', 'indirizzo', p.impostato ? p.indirizzo : 'localhost'); set('p', 'porta', p.impostato ? String(p.porta) : '1883');"), "localhost and 1883 are written as real values when nothing is set");
            Must(!imp.Contains("placeholder: 'localhost'") && !imp.Contains("placeholder: '1883'"), "not as placeholders");
            Must(imp.Contains("id: 'p-prova-salva' }, 'Prova e salva')") && imp.Contains("bottone('Salva lo stesso', { id: 'p-salva-lo-stesso', hidden: 'hidden'") && !imp.Contains("'Prova il collegamento'") && !imp.Contains("'Salva il punto di raccolta'"), "one button, and «Salva lo stesso» hidden until a test fails");
            int test = imp.IndexOf("function provaESalva()", StringComparison.Ordinal), save = imp.IndexOf("function salvaPunto(provato, dati, ist, imp)", StringComparison.Ordinal);
            string flow = imp[test..save];
            Must(flow.IndexOf("invia(P + '/prova-collegamento'", StringComparison.Ordinal) > 0 && flow.Contains("if (r.stato === 200 && r.corpo.riuscita) { delete runs.punto; return salvaPunto(true, b); }") && !flow.Contains("invia(P + '/punto'"), "the saving is called only when the test succeeded");
            Must(flow.Contains("ref.salvaStesso.hidden = false;") && flow.Contains("Non è stato salvato nulla"), "a failed test says so and offers «Salva lo stesso»");
            Must(imp.Contains("Il punto di raccolta è un broker MQTT, per esempio Mosquitto"), "the fixed line under the title");
            Must(!imp.Contains("http://") && !imp.Contains("https://") && !html.Contains("https://") && !Page(root, "pagina.js").Replace("http://www.w3.org/2000/svg", "").Contains("http:") && !Page(root, "pagina.js").Contains("https:") && !Page(root, "analisi.js").Contains("http"), "no external address in the page (the SVG namespace is not a request)");
            Must(css.Contains("[hidden]{display:none!important}"), "what is hidden is hidden whatever class it has (the steps of v0.4.35 stayed on screen)");
            Must(imp.Contains("'Ascolta tutto per 30 secondi'") && imp.Contains("P + '/ascolta-tutto'") && !imp.Contains("/api/"), "the button of «Ascolta tutto», and never a path of the interface");
            Must(html.Contains("<script src=\"/assets/pagina.js\"></script>\n<script src=\"/assets/impostazioni.js\"></script>") && !html.Contains("<script>") && !html.Contains("style="), "no inline code in the page (the content policy stays as it is)");
            string web = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Web.cs"));
            Must(web.Contains("private const string Csp=\"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'\";"), "the content policy is the one of v0.4.35, character for character");
        });

        check("CONTRACT v0.4.36 versione 0.4.36 per il Raccoglitore e la biblioteca; SwissFM Geo resta 0.4.34; i file del pacchetto sono ASCII con CRLF e dicono 0.4.36", () =>
        {
            Must((string)T(root, "SwissFm.Collector.Program").GetField("Versione")!.GetValue(null)! == "0.4.44.24", "Collector version");
            Must(Collector(root).GetName().Version!.ToString(3) == "0.4.44", "Collector assembly version: " + Collector(root).GetName().Version);
            Must(typeof(SwissFm.Analisi.Regole).Assembly.GetName().Version!.ToString(3) == "0.4.44", "library version: " + typeof(SwissFm.Analisi.Regole).Assembly.GetName().Version);
            Must(File.ReadAllText(Path.Combine(root, "Directory.Build.props")).Contains("<VersionPrefix>0.4.44.24</VersionPrefix>"), "SwissFM Geo DEV version");
            string dir = Path.Combine(root, "packaging", "raccoglitore");
            foreach (string name in new[] { "LEGGIMI.txt", "Avvia_Raccoglitore.cmd", "Avvio_automatico_SI.cmd", "Avvio_automatico_NO.cmd" })
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(dir, name));
                string text = System.Text.Encoding.ASCII.GetString(bytes);
                Must(bytes.All(b => b < 128), name + " is ASCII");
                Must(!text.Replace("\r\n", "").Contains('\n') && !text.Replace("\r\n", "").Contains('\r') && text.Contains("\r\n"), name + " has CRLF line ends only");
                Must(text.Contains("0.4.44"), name + " names the version 0.4.43");
            }
            string readme = File.ReadAllText(Path.Combine(dir, "LEGGIMI.txt"));
            Must(readme.StartsWith("RACCOGLITORE DEI SENSORI - versione 0.4.44.24") && readme.Contains("NOVITA DELLA VERSIONE 0.4.36") && readme.Contains("NOVITA DELLA VERSIONE 0.4.35"), "LEGGIMI: the title and the news of 0.4.36, the news of 0.4.35 kept");
            Must(readme.Contains("Prova e salva") && readme.Contains("Ascolta tutto per 30 secondi") && !readme.Contains("premere \"Prova il\r\n"), "LEGGIMI describes the new first steps");
        });
    }
}
