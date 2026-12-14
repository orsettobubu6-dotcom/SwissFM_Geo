using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.43.2, phase H (design 27) · MATHEMATICS, MAT-001 … MAT-020 with the NUMBERING of the 0.4.43.2 specification (the checks of 0.4.43.1, with another numbering, are in V04431Checks2 under the
/// names «MAT431-…»; none was removed). Library level, fixed instants only. The classes of the coverage qualification are a PROPOSAL (design 27.2, DA CONFERMARE DAL PROPRIETARIO); they change no number and no
/// word of «verdetto v1» and «verdetto v2». The checks that need the running program (JSON, CSV, page, raw readings, DST over HTTP) are in tools/test_matematica_v04432.py with the same IDs.
/// </summary>
static class V04432Checks1
{
    private static readonly TimeZoneInfo Zurigo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0) => new(y, mo, d, h, 0, 0, DateTimeKind.Utc);
    private static List<CoppiaOraria> Ore(DateTime from, DateTime to, Func<DateTime, (decimal S, decimal? M)> f)
    {
        var list = new List<CoppiaOraria>();
        for (var t = from; t < to; t = t.AddHours(1)) { var (s, m) = f(t); list.Add(new CoppiaOraria(t, s, m)); }
        return list;
    }
    private static RisultatoVerdetto Cal(List<CoppiaOraria> p, DateTime da, DateTime a, VersioneVerdetto v) => Verdetto.Calcola(p, da, a, a.AddDays(5), Zurigo, v, RegolaQualificazione.V1);   // v0.4.43.3: these checks assert the rule of 0.4.43.2, now «qualificazione v1» (selectable); the rule v2 is checked in V04433Checks2.cs
    private static TimeZoneInfo Z => Zurigo;
    private static DateTime Loc(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Zurigo);
    /// <summary>The qualification of n hours from 01.01.2025 00:00Z of which «measured(i)» have a certain measured energy.</summary>
    private static QualificazioneCopertura Q(int n, Func<int, bool> measured)
    {
        var t0 = U(2025, 1, 1);
        var hours = Enumerable.Range(0, n).Select(i => (t0.AddHours(i), measured(i))).ToList();
        return Qualificazione.Calcola(hours, t0, n, new List<PeriodoVerdetto>(), Zurigo, RegolaQualificazione.V1);   // v0.4.43.3: rule v1 (0.4.43.2) explicit
    }
    private static readonly DateTime Feb0 = U(2026, 1, 31, 23), Feb1 = U(2026, 2, 28, 23);   // February 2026 Swiss: 28 days, 672 hours
    private static readonly DateTime Q0 = U(2025, 12, 31, 23), Q1 = U(2026, 3, 31, 22);      // 01.01.2026 00:00 … 01.04.2026 00:00 Swiss minus one hour: 2159 hours (the one of the 0.4.43.1 checks)

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.43.2 MAT-001 copertura nulla: gennaio 2026 (744 ore) senza un'ora misurata → classe «insufficiente», 0.0 %, un buco di 744 ore (fascia «oltre 168 ore»), nessun mese contato, nessun declassamento; v1 e v2 «non calcolabile»", () =>
        {
            var da = U(2025, 12, 31, 23); var a = U(2026, 1, 31, 23);
            var pairs = Ore(da, a, t => (1m, null));
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var r = Cal(pairs, da, a, ver); var q = r.Qualificazione!;
                Must(q.ClasseComplessiva == ClasseQualificazione.Insufficiente && q.ClasseFinale == ClasseQualificazione.Insufficiente && !q.Declassata && q.MesiContatiInsufficienti.Count == 0, "class " + ver);
                Must(q.Mesi.Count == 1 && q.Mesi[0].OreTeoriche == 744 && q.Mesi[0].OreComparabili == 0 && q.Mesi[0].CoperturaPct == 0m && !q.Mesi[0].Contato, "month");
                Must(q.Buchi.Single(b => b.Fascia == "oltre 168 ore").Numero == 1 && q.Buchi.Single(b => b.Fascia == "oltre 168 ore").Ore == 744, "gap band");
                Must(r.Esito == EsitoVerdetto.NonCalcolabile, "not computable " + ver);
            }
        });

        check("CONTRACT v0.4.43.2 MAT-002 copertura del 25 %: febbraio 2026, ore pari dei primi 14 giorni (168 su 672 = 25.0 %) → «insufficiente»; il mese conta (14 giorni su 28) ma la sua copertura propria è sotto il 50 %: è nominato (2026-02); v2 «non calcolabile», v1 giudica sui giorni", () =>
        {
            var pairs = Ore(Feb0, Feb1, t => (1.05m, Loc(t).Day <= 14 && Loc(t).Hour % 2 == 0 ? 1.0m : null));
            var v1 = Cal(pairs, Feb0, Feb1, VersioneVerdetto.V1); var v2 = Cal(pairs, Feb0, Feb1, VersioneVerdetto.V2); var q = v2.Qualificazione!;
            Must(q.Mesi.Single().OreComparabili == 168 && q.Mesi.Single().CoperturaPct == 25.0m && q.Mesi.Single().Classe == ClasseQualificazione.Insufficiente && q.Mesi.Single().Contato, "month 25 %");
            Must(q.ClasseComplessiva == ClasseQualificazione.Insufficiente && q.MesiContatiInsufficienti.SequenceEqual(new[] { "2026-02" }) && !q.Declassata, "named, not downgraded (already the lowest class)");
            Must(v2.Esito == EsitoVerdetto.NonCalcolabile && v1.Esito != EsitoVerdetto.NonCalcolabile && v1.Base == "giorno", "the verdict words are those of 0.4.43.1");
        });

        check("CONTRACT v0.4.43.2 MAT-003 copertura del 49.99 %: 4999 ore su 10000 → «insufficiente» anche se mostrata come 50.0 % (la classe si decide sui numeri interi, mai sul numero arrotondato); 5000 su 10000 → «parziale»", () =>
        {
            var q = Q(10000, i => i < 4999);
            Must(q.ClasseComplessiva == ClasseQualificazione.Insufficiente, "4999/10000 is below 50 %");
            Must(Qualificazione.Classe(4999, 10000) == ClasseQualificazione.Insufficiente && Qualificazione.Classe(5000, 10000) == ClasseQualificazione.Parziale, "boundary on integers");
            Must(Verdetto.PctCopertura(4999, 10000, 50m) == "49.99 %", "the sentence never shows 50.0 for 49.99: " + Verdetto.PctCopertura(4999, 10000, 50m));
        });

        check("CONTRACT v0.4.43.2 MAT-004 copertura del 50 %: 1 su 2, 5000 su 10000, 336 su 672 → «parziale, con riserva» (50 % compreso, ≥); 49 su 100 → «insufficiente»", () =>
        {
            Must(Qualificazione.Classe(1, 2) == ClasseQualificazione.Parziale && Qualificazione.Classe(336, 672) == ClasseQualificazione.Parziale && Qualificazione.Classe(49, 100) == ClasseQualificazione.Insufficiente, "50 %");
            Must(Q(48, i => i % 2 == 0).ClasseComplessiva == ClasseQualificazione.Parziale, "48 hours, half measured");
            Must(Qualificazione.Nome(ClasseQualificazione.Parziale) == "parziale, con riserva", "name");
        });

        check("CONTRACT v0.4.43.2 MAT-005 copertura dell'80 %: 80 su 100 e 1600 su 2000 → «buona» (80 % compreso); 7999 su 10000 (79.99 %) → «parziale»; gli intervalli non si sovrappongono: ogni percentuale intera da 0 a 100 ha UNA sola classe e le classi non calano mai al salire della copertura", () =>
        {
            Must(Qualificazione.Classe(80, 100) == ClasseQualificazione.Buona && Qualificazione.Classe(1600, 2000) == ClasseQualificazione.Buona && Qualificazione.Classe(7999, 10000) == ClasseQualificazione.Parziale, "80 %");
            var last = ClasseQualificazione.Insufficiente;
            for (int p = 0; p <= 100; p++)
            {
                var c = Qualificazione.Classe(p, 100);
                Must(c <= last || p == 0, "monotonic at " + p);   // enum order: Alta(0) < Buona < Parziale < Insufficiente: the class number never grows with the coverage
                last = c;
                bool inAlta = p >= 95, inBuona = p >= 80 && p < 95, inParz = p >= 50 && p < 80, inIns = p < 50;
                Must((inAlta ? 1 : 0) + (inBuona ? 1 : 0) + (inParz ? 1 : 0) + (inIns ? 1 : 0) == 1 && c == (inAlta ? ClasseQualificazione.Alta : inBuona ? ClasseQualificazione.Buona : inParz ? ClasseQualificazione.Parziale : ClasseQualificazione.Insufficiente), "one class at " + p);
            }
        });

        check("CONTRACT v0.4.43.2 MAT-006 copertura del 95 %: 95 su 100 → «alta» (95 % compreso); 9499 su 10000 (94.99 %) → «buona»; 94 su 100 → «buona»", () =>
        {
            Must(Qualificazione.Classe(95, 100) == ClasseQualificazione.Alta && Qualificazione.Classe(9499, 10000) == ClasseQualificazione.Buona && Qualificazione.Classe(94, 100) == ClasseQualificazione.Buona, "95 %");
            Must(Q(20, i => i != 0).ClasseComplessiva == ClasseQualificazione.Alta, "19 of 20 hours");
        });

        check("CONTRACT v0.4.43.2 MAT-007 copertura completa: febbraio 2026 con tutte le 672 ore → «alta», 100.0 %, nessun buco (tutte le fasce a 0), 24 ore del giorno al 100 %, 28 giorni «alta»; il verdetto è quello di sempre (coerente per misure uguali al modello)", () =>
        {
            var r = Cal(Ore(Feb0, Feb1, t => (1.0m, 1.0m)), Feb0, Feb1, VersioneVerdetto.V2); var q = r.Qualificazione!;
            Must(q.ClasseComplessiva == ClasseQualificazione.Alta && q.ClasseFinale == ClasseQualificazione.Alta && !q.Declassata && q.Buchi.All(b => b.Numero == 0 && b.Ore == 0), "class and gaps");
            Must(q.PercentualePerOraDelGiorno.Count == 24 && q.PercentualePerOraDelGiorno.All(x => x == 100.0m) && q.GiorniPerClasse[ClasseQualificazione.Alta] == 28, "hours of the day and days");
            Must(r.Esito == EsitoVerdetto.Coerente && r.Base == "giorno", "verdict " + r.Frase);
        });

        check("CONTRACT v0.4.43.2 MAT-008 mesi con coperture differenti: gennaio e febbraio completi, marzo con 16 giorni e 20 ore su 24 (43.1 % delle sue ore): la copertura complessiva è 80.4 % («buona») ma marzo, che conta, è «insufficiente»: la qualificazione è declassata a «parziale, con riserva» e la frase nomina 2026-03; i numeri e la parola del verdetto sono quelli senza qualificazione", () =>
        {
            var pairs = Ore(Q0, Q1, t => (1.0m, Loc(t).Month != 3 || (Loc(t).Day <= 16 && Loc(t).Hour < 20) ? 1.0m : null));
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var r = Cal(pairs, Q0, Q1, ver); var q = r.Qualificazione!;
                Must(r.Mensile.Contati == 3 && r.Base == "mese" && r.Esito == EsitoVerdetto.Coerente, "the verdict judges the three months: " + r.Frase);
                Must(q.Mesi.Select(m => m.Nome).SequenceEqual(new[] { "2026-01", "2026-02", "2026-03" }) && q.Mesi[0].Classe == ClasseQualificazione.Alta && q.Mesi[1].Classe == ClasseQualificazione.Alta && q.Mesi[2].Classe == ClasseQualificazione.Insufficiente, "month classes");
                Must(q.Mesi[2].OreTeoriche == 743 && q.Mesi[2].OreComparabili == 320 && q.Mesi[2].CoperturaPct == 43.1m && q.Mesi.All(m => m.Contato), "march 320/743");
                Must(q.ClasseComplessiva == ClasseQualificazione.Buona && q.ClasseFinale == ClasseQualificazione.Parziale && q.Declassata && q.MesiContatiInsufficienti.SequenceEqual(new[] { "2026-03" }) && q.Frase.Contains("2026-03 (43.1 %)") && q.Frase.Contains("DA CONFERMARE DAL PROPRIETARIO"), q.Frase);
                Must(q.Mesi.Sum(m => m.OreTeoriche) == r.Copertura!.OreTeoriche && q.Mesi.Sum(m => m.OreComparabili) == r.Copertura.OreComparabili, "the months add up to the total");
            }
        });

        check("CONTRACT v0.4.43.2 MAT-009 lacune concentrate: 48 ore con le ore 12–35 mancanti di fila → 50.0 %, «parziale», un solo buco di 24 ore nella fascia «7-24 ore»", () =>
        {
            var q = Q(48, i => i is < 12 or >= 36);
            Must(q.ClasseComplessiva == ClasseQualificazione.Parziale && q.Buchi.Single(b => b.Numero > 0).Fascia == "7-24 ore" && q.Buchi.Single(b => b.Numero > 0).Ore == 24, "one gap band");
            var longGap = Q(500, i => i < 100);
            Must(longGap.Buchi.Single(b => b.Numero > 0).Fascia == "oltre 168 ore" && longGap.Buchi.Single(b => b.Numero > 0).Ore == 400, "400 hours: beyond a week");
        });

        check("CONTRACT v0.4.43.2 MAT-010 lacune distribuite: le stesse 48 ore con le ore dispari mancanti → la stessa copertura e la stessa classe, ma 24 buchi nella fascia «1 ora»; la distribuzione è riportata, non decide la classe", () =>
        {
            var d = Q(48, i => i % 2 == 0); var c = Q(48, i => i is < 12 or >= 36);
            Must(d.ClasseComplessiva == c.ClasseComplessiva && d.Buchi.Single(b => b.Fascia == "1 ora").Numero == 24 && d.Buchi.Single(b => b.Fascia == "1 ora").Ore == 24 && d.Buchi.Where(b => b.Fascia != "1 ora").All(b => b.Numero == 0), "distributed gaps");
            Must(d.Buchi.Sum(b => b.Ore) == 24 && c.Buchi.Sum(b => b.Ore) == 24, "the bands hold exactly the missing hours");
        });

        check("CONTRACT v0.4.43.2 MAT-011 intervalli temporali incompatibili: periodo capovolto (da dopo a) e periodo nel futuro → 0 ore, classe «insufficiente», nessun mese, nessuna divisione per zero; coppie di un altro periodo (marzo per un periodo di febbraio) → 0 ore comparabili e un buco, mai ore «non del periodo»", () =>
        {
            foreach (var (da, a, adesso) in new[] { (Feb1, Feb0, Feb1.AddDays(9)), (Feb0, Feb1, Feb0.AddDays(-9)) })
            {
                var r = Verdetto.Calcola(new List<CoppiaOraria>(), da, a, adesso, Zurigo, VersioneVerdetto.V2);
                Must(r.Qualificazione!.ClasseFinale == ClasseQualificazione.Insufficiente && r.Qualificazione.Mesi.Count == 0 && r.Copertura!.OreTeoriche == 0 && r.Esito == EsitoVerdetto.NonCalcolabile, "empty interval " + r.Frase);
            }
            var other = Ore(U(2026, 2, 28, 23), U(2026, 3, 31, 22), t => (1m, 1m));
            var o = Verdetto.Calcola(other, Feb0, Feb1, Feb1.AddDays(5), Zurigo, VersioneVerdetto.V2);
            Must(o.Copertura!.OreTeoriche == 672 && o.Copertura.OreComparabili == 0 && o.Copertura.BuchiNumero == 1 && o.Qualificazione!.Mesi.Single().OreComparabili == 0, "pairs of another period do not count");
        });

        check("CONTRACT v0.4.43.2 MAT-012 osservazioni insufficienti: due mesi contati → mesi «non calcolabili» (ne servono 3); un solo periodo con v2 → gradi di libertà 0, CV(RMSE) e RMSE assenti (mai un numero), MAE e scarto medio riportati; v1 con n = 1: gradi di libertà 1", () =>
        {
            var two = Verdetto.Risoluzione("mese", new List<(decimal, decimal)> { (100m, 90m), (100m, 110m) }, 3, 5m, 15m, false, VersioneVerdetto.V2);
            Must(!two.Calcolabile && two.Parola == "non calcolabile", "two months");
            var m2 = Verdetto.Metriche(new List<(decimal, decimal)> { (100m, 90m) }, VersioneVerdetto.V2);
            Must(m2.N == 1 && m2.GradiLiberta == 0 && m2.ParametriStimati == 1 && m2.CvRmsePct is null && m2.RmseKwh is null && m2.MaeKwh == 10.000m && m2.BiasKwh == 10.000m, $"n=1 v2: df {m2.GradiLiberta}");
            var m1 = Verdetto.Metriche(new List<(decimal, decimal)> { (100m, 90m) }, VersioneVerdetto.V1);
            Must(m1.GradiLiberta == 1 && m1.ParametriStimati == 0 && m1.RmseKwh == 10.000m && m1.CvRmsePct == 10.0m, "n=1 v1");
        });

        check("CONTRACT v0.4.43.2 MAT-013 media nulla: tre mesi misurati a 0 → NMBE e CV(RMSE) assenti con la frase «zero o negativa» (v1 e v2); MAE, RMSE e scarto medio restano riportati (non dividono per la media); la classe di copertura descrive i dati, non la qualità del modello (100 % → «alta»)", () =>
        {
            var zero = new List<(decimal, decimal)> { (0m, 5m), (0m, 5m), (0m, 5m) };
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var m = Verdetto.Metriche(zero, ver);
                Must(m.NmbePct is null && m.CvRmsePct is null && m.MaeKwh == 5.000m && m.BiasKwh == -5.000m, "zero mean " + ver);
                var r = Verdetto.Risoluzione("mese", zero, 3, 5m, 15m, false, ver);
                Must(!r.Calcolabile && r.Motivo!.Contains("zero o negativa"), "reason " + ver);
            }
            var da = U(2025, 12, 31, 23); var a = U(2026, 1, 31, 23);
            Must(Cal(Ore(da, a, t => (1m, 0m)), da, a, VersioneVerdetto.V2).Qualificazione!.ClasseFinale == ClasseQualificazione.Alta, "coverage describes the data");
        });

        check("CONTRACT v0.4.43.2 MAT-014 denominatore nullo: n = 0 → nessuna metrica e nessuna eccezione (gradi di libertà 0); Σm = 0 con valori che si annullano (5;0) (−5;0) → nessuna NMBE; 0 ore teoriche → 0.0 % senza divisione per zero e classe «insufficiente»", () =>
        {
            var e = Verdetto.Metriche(new List<(decimal, decimal)>(), VersioneVerdetto.V2);
            Must(e.N == 0 && e.GradiLiberta == 0 && e.RmseKwh is null && e.MaeKwh is null && e.BiasKwh is null && e.NmbePct is null, "n = 0");
            var c = Verdetto.Metriche(new List<(decimal, decimal)> { (5m, 0m), (-5m, 0m) }, VersioneVerdetto.V1);
            Must(c.NmbePct is null && c.CvRmsePct is null && c.MaeKwh == 5.000m && c.BiasKwh == 0m, "Σm = 0");
            Must(Q(0, i => true).ClasseFinale == ClasseQualificazione.Insufficiente && Qualificazione.Classe(0, 0) == ClasseQualificazione.Insufficiente, "no hours");
        });

        check("CONTRACT v0.4.43.2 MAT-015 valori non finiti: l'aritmetica decimale non ha NaN né infinito; dove i numeri sono troppo grandi (somma dei quadrati oltre 7.9e28: tre mesi (1e15;0)) NMBE, CV(RMSE), RMSE, MAE e scarto medio sono assenti con il motivo, nessuna eccezione, nessun numero inventato; il rifiuto di NaN e Infinity nel file del modello è provato da MAT431-011", () =>
        {
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var big = new List<(decimal, decimal)> { (1e15m, 0m), (1e15m, 0m), (1e15m, 0m) };
                var m = Verdetto.Metriche(big, ver);
                Must(m.NmbePct is null && m.CvRmsePct is null && m.RmseKwh is null && m.MaeKwh is null && m.BiasKwh is null && m.Motivo!.Contains("troppo grandi"), "overflow " + ver);
                var r = Verdetto.Risoluzione("mese", big, 3, 5m, 15m, false, ver);
                Must(!r.Calcolabile && r.Parola == "non calcolabile", "word " + ver);
            }
        });

        check("CONTRACT v0.4.43.2 MAT-016 confronto con calcolo indipendente: 40 serie (seme fisso) di 3–60 periodi, RMSE, MAE e scarto medio uguali (a 0.001 kWh) a un calcolo in doppia precisione scritto qui senza il codice del programma, per v1 (n) e v2 (n−1); gradi di libertà e parametri stimati dichiarati. Il ricalcolo dalle LETTURE GREZZE è in tools/test_matematica_v04432.py", () =>
        {
            var rnd = new Random(43202);
            for (int k = 0; k < 40; k++)
            {
                int n = 3 + rnd.Next(58);
                var pairs = new List<(decimal, decimal)>();
                for (int i = 0; i < n; i++) pairs.Add((Math.Round((decimal)(50 + rnd.NextDouble() * 100), 3), Math.Round((decimal)(50 + rnd.NextDouble() * 100), 3)));
                foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
                {
                    int p = ver == VersioneVerdetto.V2 ? 1 : 0;
                    double sd = pairs.Sum(x => (double)x.Item1 - (double)x.Item2), sa = pairs.Sum(x => Math.Abs((double)x.Item1 - (double)x.Item2)), sq = pairs.Sum(x => Math.Pow((double)x.Item1 - (double)x.Item2, 2));
                    var m = Verdetto.Metriche(pairs, ver);
                    Must(Math.Abs((double)m.RmseKwh! - Math.Sqrt(sq / (n - p))) < 1.0e-3 && Math.Abs((double)m.MaeKwh! - sa / n) < 1.0e-3 && Math.Abs((double)m.BiasKwh! - sd / n) < 1.0e-3 && m.GradiLiberta == n - p && m.ParametriStimati == p, $"series {k} {ver}");
                    double mean = pairs.Average(x => (double)x.Item1);
                    Must(Math.Abs((double)m.CvRmseEsattaPct! - Math.Sqrt(sq / (n - p)) / mean * 100) < 1.0e-6, $"CV {k} {ver}");
                }
            }
        });

        check("CONTRACT v0.4.43.2 MAT-017 compatibilità del metodo V1: (100;90) (100;110) (100;100): v1 ha NMBE 0.0 e CV(RMSE) con divisore n = √(200/3)/100 = 8.2 (8.165 non arrotondato), nomi, parole e testo dei limiti di «verdetto v1» identici a quelli della 0.4.43.1 (impronta sha256 del testo)", () =>
        {
            var data = new List<(decimal, decimal)> { (100m, 90m), (100m, 110m), (100m, 100m) };
            var m = Verdetto.Metriche(data, VersioneVerdetto.V1);
            Must(m.NmbePct == 0.0m && m.CvRmsePct == 8.2m && m.DivisoreCvRmse == "n" && Math.Abs((double)m.CvRmseEsattaPct! - Math.Sqrt(200.0 / 3)) < 1e-9, $"v1 numbers {m.CvRmsePct}");
            Must(Verdetto.Metodo == "verdetto v1" && Verdetto.MetodoV2 == "verdetto v2" && Verdetto.ParolaCoerente == "coerente" && Verdetto.ParolaDaRivedere == "da rivedere" && Verdetto.ParolaNonCalcolabile == "non calcolabile", "names");
            Must(Verdetto.LimiteNmbeMese == 5.0m && Verdetto.LimiteCvMese == 15.0m && Verdetto.LimiteNmbeGiorno == 10.0m && Verdetto.LimiteCvGiorno == 30.0m && Verdetto.MinimoMesi == 3 && Verdetto.MinimoGiorni == 14 && Verdetto.SogliaCoperturaComplessivaPct == 50m, "thresholds never lowered");
            Must(Sha(Verdetto.Limiti) == "d9af1580b5530e1e9c5a4273679fdbaeb307628f8f7bd4d68921ccf92b7dbe2c" && Sha(Verdetto.LimitiV2) == "aa237f560b6aa8981bf982f1f66850597ef18fdd1ea92de7fbe3f7e98bbbc6c1", "texts: v1 " + Sha(Verdetto.Limiti) + " v2 " + Sha(Verdetto.LimitiV2));
        });

        check("CONTRACT v0.4.43.2 MAT-018 riproducibilità del metodo V2: lo stesso input (anche in ordine diverso) dà lo stesso risultato campo per campo (serializzazione JSON identica) e la stessa qualificazione; i numeri di v2 non dipendono dalla qualificazione (stessi numeri con coppie a copertura piena)", () =>
        {
            var pairs = Ore(Q0, Q1, t => (1.0m + (decimal)((t.Day * 7 + t.Hour) % 5) / 100m, Loc(t).Month != 3 || Loc(t).Day <= 16 ? 1.0m : null));
            var shuffled = pairs.OrderBy(x => (x.OraUtc.Ticks / 3600000000L * 2654435761L) % 1009).ToList();
            var a = System.Text.Json.JsonSerializer.Serialize(Cal(pairs, Q0, Q1, VersioneVerdetto.V2)); var b = System.Text.Json.JsonSerializer.Serialize(Cal(shuffled, Q0, Q1, VersioneVerdetto.V2));
            Must(a == b && a.Length > 1000, "same result");
            var full = Ore(Q0, Q1, t => (1.0m, 1.0m));
            var r = Cal(full, Q0, Q1, VersioneVerdetto.V2);
            Must(r.Mensile.Metriche!.NmbePct == 0m && r.Mensile.Metriche.CvRmsePct == 0m && r.Mensile.Metriche.DivisoreCvRmse == "n−1" && r.Mensile.Metriche.GradiLiberta == 2 && r.Mensile.Metriche.ParametriStimati == 1, "v2 numbers");
        });

        check("CONTRACT v0.4.43.2 MAT-019 cambio dell'ora legale: periodo a cavallo del 29.03.2026 (giorno di 23 ore) e del 25.10.2026 (25 ore): i giorni hanno 23 e 25 ore, tutte comparabili (100 %, «alta»), le ore teoriche sono quelle del calendario (24·giorni ∓ 1), il mese di marzo ha 743 ore e quello di ottobre 745, l'ora locale 02 ha un'ora in meno nel giorno di marzo e due in ottobre", () =>
        {
            var da = U(2026, 3, 27, 23); var a = U(2026, 3, 30, 22);   // 28.03 00:00 … 31.03 00:00 Swiss? 28.03, 29.03 (23 h), 30.03: 71 hours
            var r = Cal(Ore(da, a, t => (1.0m, 1.0m)), da, a, VersioneVerdetto.V2);
            var d29 = r.Giorni.Single(x => x.Nome == "2026-03-29");
            Must(d29.Parti == 23 && d29.PartiUsate == 23 && d29.Contato && r.Copertura!.OreTeoriche == 71 && r.Copertura.CoperturaOrariaPct == 100.0m && r.Qualificazione!.ClasseFinale == ClasseQualificazione.Alta, $"march: {d29.Parti} hours, total {r.Copertura!.OreTeoriche}");
            Must(r.Qualificazione!.PercentualePerOraDelGiorno.All(x => x == 100.0m), "a missing local hour is not a gap");
            var d2 = U(2026, 10, 24, 22); var a2 = U(2026, 10, 27, 23);   // 25.10 00:00 … 27.10 24:00 CET: 25.10 has 25 hours
            var r2 = Cal(Ore(d2, a2, t => (1.0m, 1.0m)), d2, a2, VersioneVerdetto.V2);
            var d25 = r2.Giorni.Single(x => x.Nome == "2026-10-25");
            Must(d25.Parti == 25 && d25.PartiUsate == 25 && r2.Copertura!.OreTeoriche == 73 && r2.Qualificazione!.ClasseFinale == ClasseQualificazione.Alta && r2.Qualificazione.Mesi.Single().OreTeoriche == 73, $"october: {d25.Parti} hours, total {r2.Copertura!.OreTeoriche}");
            var march = Cal(Ore(Q0, Q1.AddHours(1), t => (1.0m, 1.0m)), Q0, Q1.AddHours(1), VersioneVerdetto.V2).Qualificazione!.Mesi.Single(x => x.Nome == "2026-03");
            Must(march.OreTeoriche == 743 && march.CoperturaPct == 100.0m, "march 743 hours: " + march.OreTeoriche);
            // a real hole in the day of the change is still a hole: the hour 02:00 local of 25.10 counted twice, one of the two missing
            var holed = Cal(Ore(d2, a2, t => (1.0m, t == U(2026, 10, 25, 1) ? null : 1.0m)), d2, a2, VersioneVerdetto.V2);
            Must(holed.Copertura!.OreComparabili == 72 && holed.Giorni.Single(x => x.Nome == "2026-10-25").PartiUsate == 24 && holed.Qualificazione!.PercentualePerOraDelGiorno[2] is { } h2 && h2 < 100.0m, "a hole on the 25-hour day");
        });

        check("CONTRACT v0.4.43.2 MAT-020 anno climatico reale e anno tipo: il modello è un anno tipo; le misure di un anno più freddo (gennaio e febbraio +30 %) danno «da rivedere» contro lo stesso modello che con misure tipiche è «coerente», e la copertura è «alta» in entrambi i casi: il verdetto non sa separare il clima dal difetto del modello (LIMITE NOTO, scritto nei limiti del verdetto: «anno tipo con il suo clima, non il clima reale»)", () =>
        {
            Func<decimal, Func<DateTime, (decimal, decimal?)>> f = k => t => (1.0m, Loc(t).Month <= 2 ? 1.0m * k : 1.0m);
            var typical = Cal(Ore(Q0, Q1, f(1.0m)), Q0, Q1, VersioneVerdetto.V2);
            var cold = Cal(Ore(Q0, Q1, f(1.3m)), Q0, Q1, VersioneVerdetto.V2);
            Must(typical.Esito == EsitoVerdetto.Coerente && cold.Esito == EsitoVerdetto.DaRivedere && typical.Qualificazione!.ClasseFinale == ClasseQualificazione.Alta && cold.Qualificazione!.ClasseFinale == ClasseQualificazione.Alta, "typical vs cold " + cold.Frase);
            Must(Verdetto.LimitiV2.Any(x => x.Contains("anno tipo con il suo clima, non il clima reale")), "the limit is written");
            Console.WriteLine("LIMITE_NOTO MAT-020 NESSUNO {\"anno\":\"tipo\",\"verdetto_clima_reale\":\"da rivedere\",\"verdetto_clima_tipico\":\"coerente\"}");
        });

        check("CONTRACT v0.4.43.2 MAT431-REGRESSIONE le classi di copertura non cambiano nessun numero di v1 e di v2: su 6 serie diverse (coperture da 0 % a 100 %) il verdetto con la qualificazione ha le stesse parole, basi e metriche del calcolo dei soli numeri (Risoluzione su somme esatte)", () =>
        {
            foreach (int pct in new[] { 100, 90, 70, 55, 40, 10 })
            {
                var pairs = Ore(Q0, Q1, t => (1.0m, (t - Q0).TotalHours % 100 < pct ? 1.04m : null));
                foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
                {
                    var r = Cal(pairs, Q0, Q1, ver);
                    var again = Verdetto.Risoluzione("mese", r.Mesi.Where(x => x.Contato).Select(x => (x.MisuratoKwh!.Value, x.ModelloKwh!.Value)).ToList(), Verdetto.MinimoMesi, Verdetto.LimiteNmbeMese, Verdetto.LimiteCvMese, false, ver);
                    if (r.Mensile.Calcolabile) Must(again.Parola == r.Mensile.Parola, $"{pct} % {ver}");
                    Must(r.Qualificazione!.ClasseComplessiva == Qualificazione.Classe(r.Copertura!.OreComparabili, r.Copertura.OreTeoriche), "class of the same hours");
                }
            }
        });

        // ---- v0.4.43.2 correction cycle 1 (G-16): a month with NO measure caps the class (additive; DA CONFERMARE DAL PROPRIETARIO) ----
        check("CONTRACT v0.4.43.2 MAT-008 un mese senza nessuna misura declassa (G-16): 12 mesi del 2025, giugno vuoto e gli altri completi, copertura complessiva 91.8 % («buona»): la classe finale è «parziale, con riserva», giugno è nominato come «senza nessuna misura» (0.0 %) e non fra i mesi contati sotto il 50 %", () =>
        {
            int n = 8759;   // 01.01.2025 00:00Z .. 31.12.2025 22:00Z = local 01.01 01:00 .. 31.12 23:00: twelve months, no one-hour sliver of 2026
            var q = Q(n, i => Loc(U(2025, 1, 1).AddHours(i)).Month != 6);
            Must(q.ClasseComplessiva == ClasseQualificazione.Buona && q.ClasseFinale == ClasseQualificazione.Parziale && q.Declassata, "classes " + q.ClasseComplessiva + "/" + q.ClasseFinale);
            Must(q.MesiSenzaMisure!.SequenceEqual(new[] { "2025-06" }) && q.MesiContatiInsufficienti.Count == 0, "empty months " + string.Join(",", q.MesiSenzaMisure ?? new List<string>()));
            Must(q.Mesi.Count == 12 && q.Mesi.Single(m => m.Nome == "2025-06").OreComparabili == 0 && q.Mesi.Single(m => m.Nome == "2025-06").CoperturaPct == 0.0m, "june row");
            Must(q.Frase.Contains("Declassata a «parziale, con riserva» perché un mese del periodo non ha nessuna misura: 2025-06 (0.0 %).") && q.Frase.Contains("91.8 %") && !q.Frase.Contains("contati hanno"), q.Frase);
        });

        check("CONTRACT v0.4.43.2 MAT-008 senza mesi vuoti la qualificazione e la frase restano quelle di prima (G-16 è additiva): 12 mesi completi → «alta», nessun elenco di mesi senza misure, nessuna parola nuova nella frase", () =>
        {
            var q = Q(8760, _ => true);
            Must(q.ClasseFinale == ClasseQualificazione.Alta && !q.Declassata && q.MesiSenzaMisure!.Count == 0, "complete year");
            Must(!q.Frase.Contains("nessuna misura") && q.Frase.EndsWith("«alta» (95 % o più)."), q.Frase);
            // the counted-month rule of 0.4.43.2 is untouched: its sentence is the same one (a counted month under 50 % with a good total)
            var pairs = Ore(Q0, Q1, t => (1.0m, Loc(t).Month != 3 || (Loc(t).Day <= 16 && Loc(t).Hour < 20) ? 1.0m : null));
            var r = Cal(pairs, Q0, Q1, VersioneVerdetto.V2); var q2 = r.Qualificazione!;
            Must(q2.Declassata && q2.MesiSenzaMisure!.Count == 0 && q2.Frase.Contains("Declassata a «parziale, con riserva» perché un mese contato ha una copertura oraria propria sotto il 50 %: 2026-03 (43.1 %).") && !q2.Frase.Contains("nessuna misura"), q2.Frase);
        });

        check("CONTRACT v0.4.43.2 MAT-008 limiti della regola del mese vuoto (G-16): un mese di 24 ore senza misure (un giorno intero) declassa; di 23 ore no; con UNA sola ora misurata non è «senza misure»; un totale già «parziale» o «insufficiente» non cambia", () =>
        {
            // January 2025 complete (743 local hours from 01.01 01:00) followed by the first 24 / 23 hours of February (local 00:00 is index 743)
            var q24 = Q(743 + 24, i => i < 743);
            Must(q24.Mesi.Last().OreTeoriche == 24 && q24.Mesi.Last().OreComparabili == 0 && q24.ClasseComplessiva == ClasseQualificazione.Alta && q24.ClasseFinale == ClasseQualificazione.Parziale && q24.MesiSenzaMisure!.SequenceEqual(new[] { "2025-02" }), "24 hours: " + q24.Frase);
            var q23 = Q(743 + 23, i => i < 743);
            Must(q23.Mesi.Last().OreTeoriche == 23 && q23.ClasseFinale == ClasseQualificazione.Alta && !q23.Declassata && q23.MesiSenzaMisure!.Count == 0, "23 hours: " + q23.Frase);
            var q1h = Q(743 + 24, i => i < 743 || i == 743);
            Must(q1h.Mesi.Last().OreComparabili == 1 && q1h.ClasseFinale == ClasseQualificazione.Alta && q1h.MesiSenzaMisure!.Count == 0, "one measured hour: " + q1h.Frase);
            // a total already below «buona» keeps its class (the cap is a ceiling, never a raise): March empty on a year that is only «parziale»
            var qp = Q(8760, i => Loc(U(2025, 1, 1).AddHours(i)).Month is not (3 or 4 or 5 or 6) );
            Must(qp.ClasseComplessiva == ClasseQualificazione.Parziale && qp.ClasseFinale == ClasseQualificazione.Parziale && !qp.Declassata && qp.MesiSenzaMisure!.Count == 4, "partial total: " + qp.ClasseComplessiva + " " + qp.Frase);
            var qi = Q(8760, i => i < 1000);
            Must(qi.ClasseComplessiva == ClasseQualificazione.Insufficiente && qi.ClasseFinale == ClasseQualificazione.Insufficiente && !qi.Declassata, "insufficient total stays insufficient");
        });

        check("CONTRACT v0.4.43.2 MAT-008 il verdetto non cambia per il mese vuoto (G-16): su 12 mesi con uno vuoto i numeri e la parola di v1 e di v2 sono quelli del calcolo dei soli mesi contati", () =>
        {
            var a0 = U(2024, 12, 31, 23); var a1 = U(2025, 12, 31, 23);
            var pairs = Ore(a0, a1, t => (1.0m, Loc(t).Month != 6 ? 1.03m : null));
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var r = Cal(pairs, a0, a1, ver);
                Must(r.Mensile.Contati == 11 && r.Qualificazione!.MesiSenzaMisure!.SequenceEqual(new[] { "2025-06" }), "counted " + r.Mensile.Contati);
                var senza = Verdetto.Risoluzione("mese", r.Mesi.Where(x => x.Contato).Select(x => (x.MisuratoKwh!.Value, x.ModelloKwh!.Value)).ToList(), Verdetto.MinimoMesi, Verdetto.LimiteNmbeMese, Verdetto.LimiteCvMese, false, ver);
                Must(senza.Parola == r.Mensile.Parola && !r.Frase.Contains("nessuna misura"), "verdict " + r.Mensile.Parola + " / " + r.Frase);
            }
        });
    }

    private static string Sha(IReadOnlyList<string> lines) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)))).ToLowerInvariant();
}
