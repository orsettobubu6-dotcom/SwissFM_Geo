using System.Globalization;
using System.Reflection;

/// <summary>
/// v0.4.37 · The corrections after the review of 03.12.2026: one limit of 30 seconds for a whole test of listening, connection included (SP-1); «Prova e salva» saves what was tested
/// (SP-2, text of the page: the real behaviour is tried by tools/browser_correzioni_v0437.mjs); an address that is not usable is never one of the «others» after the 200th (SP-3).
/// The real times with a late CONNACK are tried by tools/test_correzioni_v0437.py.
/// </summary>
static class V0437Checks1
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static void Must(bool cond, string what) { if (!cond) throw new InvalidOperationException(what); }
    private static Assembly Collector(string root)
    {
        foreach (string cfg in new[] { "Release", "Debug" })
        {
            string p = Path.Combine(root, "src", "SwissFm.Collector", "bin", cfg, "net10.0", "SwissFm.Raccoglitore.dll");
            if (File.Exists(p)) return Assembly.LoadFrom(p);
        }
        throw new InvalidOperationException("the collector is not built");
    }

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.37 (SP-1) un solo limite per tutta la prova di ascolto: mai oltre 30 secondi, il collegamento mai oltre il totale, all'ascolto resta solo il tempo non ancora speso", () =>
        {
            var prove = Collector(root).GetType("SwissFm.Collector.Impostazioni.Prove", true)!;
            TimeSpan S(double s) => TimeSpan.FromSeconds(s);
            TimeSpan Totale(TimeSpan? t) => (TimeSpan)prove.GetMethod("LimiteTotale")!.Invoke(null, new object?[] { t })!;
            TimeSpan Coll(TimeSpan t) => (TimeSpan)prove.GetMethod("LimiteCollegamento")!.Invoke(null, new object?[] { t })!;
            TimeSpan Resto(TimeSpan t, TimeSpan e) => (TimeSpan)prove.GetMethod("TempoResiduo")!.Invoke(null, new object?[] { t, e })!;
            Must(Totale(null) == S(30) && Totale(S(45)) == S(30) && Totale(S(2)) == S(2) && Totale(S(-1)) == TimeSpan.Zero, "the whole limit: 30 s, never more, what is asked when shorter");
            Must(Coll(S(30)) == S(10) && Coll(S(2)) == S(2), "the connection: 10 s, never more than the whole test");
            Must(Resto(S(30), S(2.5)) == S(27.5) && Resto(S(30), S(30)) == TimeSpan.Zero && Resto(S(30), S(41)) == TimeSpan.Zero && Resto(S(30), TimeSpan.Zero) == S(30), "what is left: total minus spent, never negative");
            string src = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "Prove.cs"));
            foreach (string name in new[] { "public static async Task<EsitoAscolto> ProvaIndirizzo", "public static async Task<EsitoAscoltoTutto> AscoltaTutto" })
            {
                string body = src[src.IndexOf(name, StringComparison.Ordinal)..];
                body = body[..body.IndexOf("\n    }\n", StringComparison.Ordinal)];
                Must(body.Contains("Stopwatch.StartNew()", StringComparison.Ordinal) && body.Contains("TempoResiduo(", StringComparison.Ordinal) && body.Contains("LimiteCollegamento(", StringComparison.Ordinal), name + ": the clock starts at the entry and the listening uses what is left");
                Must(!body.Contains("CancelAfter(TempoMassimoCollegamento)", StringComparison.Ordinal) && !body.Contains("Task.Delay(time,ct)", StringComparison.Ordinal) && !body.Contains("CancelAfter(maxListen??TempoMassimoAscolto)", StringComparison.Ordinal), name + ": no limit that is added to another");
            }
        });

        check("CONTRACT v0.4.37 (SP-3) «Ascolta tutto» dopo il 200° indirizzo: un indirizzo non utilizzabile (ogni forma) e' ignorato e contato, mai uno degli «altri»", () =>
        {
            var type = Collector(root).GetType("SwissFm.Collector.Impostazioni.Prove+ElencoAscolto", true)!;
            object? P(object o, string n) => o.GetType().GetProperty(n)!.GetValue(o);
            var list = Activator.CreateInstance(type)!;
            void Add(string? topic) => type.GetMethod("Aggiungi")!.Invoke(list, new object?[] { topic, new byte[] { (byte)'1' }, 1L, false });
            for (int i = 0; i < 200; i++) Add("s/" + i.ToString("000", Inv));
            string?[] bad = { "non valido//x", "con spazio/x", "a//b", "/a", "a/", "a/+/b", "a/#", "$SYS/x", "", null, new string('t', 201) };
            foreach (string? b in bad) Add(b);
            Must((int)P(list, "Indirizzi")! == 200 && !(bool)P(list, "Altri")! && (long)P(list, "Ignorati")! == bad.Length, "200 listed, none «other», " + bad.Length + " ignored: altri=" + P(list, "Altri") + " ignorati=" + P(list, "Ignorati"));
            Add("s/000");
            Must(!(bool)P(list, "Altri")!, "a message on an address already listed is not «other»");
            Add("t/valido");
            Must((int)P(list, "Indirizzi")! == 200 && (bool)P(list, "Altri")! && (long)P(list, "Ignorati")! == bad.Length, "a USABLE 201st address is «other», and nothing else is counted as ignored");
        });

        check("CONTRACT v0.4.37 (SP-2) «Prova e salva»: alla rotta del salvataggio vanno i dati letti PRIMA della prova, non i campi di adesso (testo della pagina)", () =>
        {
            string js = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", "impostazioni.js"));
            Must(js.Contains("return salvaPunto(true, b);", StringComparison.Ordinal), "after a successful test the snapshot «b» is passed on");
            Must(js.Contains("function salvaPunto(provato, dati, ist, imp)", StringComparison.Ordinal) && js.Contains("var b = dati || datiPunto();", StringComparison.Ordinal) && js.Contains("invia(P + '/punto', b, undefined, { impronta: imp })", StringComparison.Ordinal), "the saving sends the snapshot when it has one");
            Must(!js.Contains("return salvaPunto(true);", StringComparison.Ordinal), "no path saves after a test without the snapshot");
        });

        check("CONTRACT v0.4.37 versione del Raccoglitore e della biblioteca (0.4.43 dal 06.12.2026)", () =>
        {
            foreach (string f in new[] { "src/SwissFm.Collector/SwissFm.Collector.csproj", "src/SwissFm.Analisi/SwissFm.Analisi.csproj" })
                Must(File.ReadAllText(Path.Combine(root, f)).Contains("<VersionPrefix>0.4.44.24</VersionPrefix>", StringComparison.Ordinal), f);   // v0.4.43.1: both projects say four numbers (the assembly version has three, see V0435Checks1)
        });
    }
}
