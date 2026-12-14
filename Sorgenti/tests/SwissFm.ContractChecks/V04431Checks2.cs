using System.Globalization;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.43.1, phase D (design 26.3) · MATHEMATICS, MAT-001 … MAT-020 with the meanings of the specification: «verdetto v2» against «verdetto v1» (v0.4.42, numbers unchanged and still computable).
/// The independent recomputation from the CSV (second half of MAT-015) and the page, the JSON and the CSV (MAT-019 over HTTP) are in tools/test_verdetto_v04431.py. Every number is worked out BY HAND in the
/// comment next to it. Fixed instants only (never the clock). Notation: m measured, s model, d = m − s; NMBE = 100 · Σd / Σm (n cancels); CV(RMSE) = √(Σd² / (n − p)) / mean(m) · 100, p = 0 in v1, p = 1 in v2.
/// </summary>
static class V04431Checks2
{
    private static readonly TimeZoneInfo Zurigo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0) => new(y, mo, d, h, 0, 0, DateTimeKind.Utc);
    private static List<(decimal, decimal)> P(params (decimal M, decimal S)[] x) => x.ToList();
    private static List<CoppiaOraria> Ore(DateTime from, DateTime to, Func<DateTime, (decimal S, decimal? M)> f)
    {
        var list = new List<CoppiaOraria>();
        for (var t = from; t < to; t = t.AddHours(1)) { var (s, m) = f(t); list.Add(new CoppiaOraria(t, s, m)); }
        return list;
    }
    private static RisultatoVerdetto Cal(List<CoppiaOraria> p, DateTime da, DateTime a, VersioneVerdetto v, DateTime? adesso = null) => Verdetto.Calcola(p, da, a, adesso ?? a.AddDays(5), Zurigo, v);
    private static readonly DateTime Feb0 = U(2026, 1, 31, 23), Feb1 = U(2026, 2, 28, 23);   // 01.02.2026 00:00 Swiss (CET, UTC+1) … 01.03.2026 00:00: 28 days, 672 hours, no change of the clock
    private static int LocalDay(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Zurigo).Day;
    private static int LocalHour(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Zurigo).Hour;
    private static CoperturaVerdetto Cov(int n, Func<int, bool> measured) => Verdetto.CalcolaCopertura(Ore(U(2026, 1, 1), U(2026, 1, 1).AddHours(n), t => (1m, measured((int)(t - U(2026, 1, 1)).TotalHours) ? 1m : null)), new List<PeriodoVerdetto>(), new List<PeriodoVerdetto>());

    public static void Run(Action<string, Action> check, string root)
    {
        // ------------------------------------------------------------------------------------------------ MAT-001
        check("CONTRACT v0.4.43.1 MAT431-001 copertura effettiva del 25 %: febbraio 2026 (28 giorni, 672 ore), le ore locali pari di 14 giorni (12 ore su 24 ciascuno) → 168 ore su 672 = 25.0 %: v1 giudica sui giorni (14 giorni contati, il buco), v2 dice «non calcolabile» con la frase della copertura; lo stesso con tre mesi (552 su 2159 = 25.6 %)", () =>
        {
            var pairs = Ore(Feb0, Feb1, t => (1.05m, LocalDay(t) <= 14 && LocalHour(t) % 2 == 0 ? 1.0m : null));
            var v1 = Cal(pairs, Feb0, Feb1, VersioneVerdetto.V1); var v2 = Cal(pairs, Feb0, Feb1, VersioneVerdetto.V2);
            Must(v1.Giornaliera.Contati == 14 && v1.Mensile.Contati == 1 && v1.Base == "giorno" && v1.Esito != EsitoVerdetto.NonCalcolabile, "v1 judges on a quarter of the hours: " + v1.Frase);
            var c = v2.Copertura!;
            Must(c.OreTeoriche == 672 && c.OreComparabili == 168 && c.CoperturaOrariaPct == 25.0m && !c.SopraSoglia && c.GiorniContati == 14 && c.GiorniTotali == 28, $"coverage {c.OreComparabili}/{c.OreTeoriche}");
            Must(v2.Esito == EsitoVerdetto.NonCalcolabile && v2.Base == "nessuna" && v2.Frase.Contains("copertura oraria complessiva è 25.0 %") && v2.Frase.Contains("DA CONFERMARE DAL PROPRIETARIO"), "v2: " + v2.Frase);
            // three months: January with 16 days, February 14, March 16 (each at least half of its days), 12 hours a day
            var da = U(2025, 12, 31, 23); var a = U(2026, 3, 31, 22); int[] limit = { 0, 16, 14, 16 };
            var p3 = Ore(da, a, t => { var loc = TimeZoneInfo.ConvertTimeFromUtc(t, Zurigo); return (1.05m, loc.Day <= limit[loc.Month] && loc.Hour % 2 == 0 ? 1.0m : null); });
            var w1 = Cal(p3, da, a, VersioneVerdetto.V1); var w2 = Cal(p3, da, a, VersioneVerdetto.V2);
            Must(w1.Mensile.Contati == 3 && w1.Esito != EsitoVerdetto.NonCalcolabile && p3.Count == 2159 && w2.Copertura!.OreComparabili == 552 && w2.Copertura.CoperturaOrariaPct == 25.6m && w2.Esito == EsitoVerdetto.NonCalcolabile, $"3 months: {w2.Copertura!.OreComparabili}/{p3.Count} {w2.Frase}");
        });

        // ------------------------------------------------------------------------------------------------ MAT-002
        check("CONTRACT v0.4.43.1 MAT431-002 copertura nulla: gennaio 2026 (744 ore) senza un'ora misurata → 0 ore comparabili, 0.0 %, un solo buco di 744 ore (100.0 % delle ore mancanti), 0 giorni su 31, 0 mesi su 1; v1 e v2 «non calcolabile», v2 con la frase della copertura", () =>
        {
            var da = U(2025, 12, 31, 23); var a = U(2026, 1, 31, 23);
            var pairs = Ore(da, a, t => (1m, null));
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var r = Cal(pairs, da, a, ver); var c = r.Copertura!;
                Must(c.OreTeoriche == 744 && c.OreComparabili == 0 && c.CoperturaOrariaPct == 0m && c.BuchiNumero == 1 && c.BuchoPiuLungoOre == 744 && c.QuotaBucoMaggiorePct == 100.0m && c.GiorniContati == 0 && c.GiorniTotali == 31 && c.MesiContati == 0 && c.MesiTotali == 1 && !c.SopraSoglia && c.OsservazioniUtili == 0, "" + ver);
                Must(r.Esito == EsitoVerdetto.NonCalcolabile && r.OreUsate == 0, "not computable " + ver + ": " + r.Frase);
            }
            Must(Cal(pairs, da, a, VersioneVerdetto.V2).Frase.Contains("copertura oraria complessiva è 0.0 %"), "the sentence of v2 names the coverage");
            var none = Cal(new List<CoppiaOraria>(), da, a, VersioneVerdetto.V2).Copertura!;
            Must(none.OreTeoriche == 744 && none.OreComparabili == 0 && none.BuchiNumero == 1 && none.BuchoPiuLungoOre == 744, "no pair at all: the hours of the period are still 744, all holes (never fewer hours)");
        });

        // ------------------------------------------------------------------------------------------------ MAT-003
        check("CONTRACT v0.4.43.1 MAT431-003 copertura completa: febbraio 2026 con tutte le 672 ore → 100.0 %, nessun buco (nessuna quota), 28 giorni su 28, 1 mese su 1, 672 osservazioni; v2 giudica (sui giorni: 1 solo mese) e con misure uguali al modello dice «coerente»", () =>
        {
            var pairs = Ore(Feb0, Feb1, t => (1.0m, 1.0m));
            var r = Cal(pairs, Feb0, Feb1, VersioneVerdetto.V2); var c = r.Copertura!;
            Must(c.OreComparabili == 672 && c.CoperturaOrariaPct == 100.0m && c.BuchiNumero == 0 && c.BuchoPiuLungoOre == 0 && c.QuotaBucoMaggiorePct is null && c.GiorniContati == 28 && c.MesiContati == 1 && c.OsservazioniUtili == 672 && c.SopraSoglia, "figures");
            Must(r.Esito == EsitoVerdetto.Coerente && r.Base == "giorno" && r.Giornaliera.Metriche!.NmbePct == 0m && r.Giornaliera.Metriche.CvRmsePct == 0m, "verdict: " + r.Frase);
        });

        // ------------------------------------------------------------------------------------------------ MAT-004
        check("CONTRACT v0.4.43.1 MAT431-004 copertura esattamente sulla soglia: 14 giorni interi su 28 = 336 su 672 = 50.0 % → raggiunta (≥), v2 giudica; 14 giorni con 23 ore su 24 = 322 su 672 = 47.9 % → sotto, v1 giudica e v2 no; 1000 su 2000 sì, 999 su 2000 (49.95 %, mostrato 50.0) no", () =>
        {
            var half = Ore(Feb0, Feb1, t => (1.0m, LocalDay(t) <= 14 ? 1.0m : null));
            var h = Cal(half, Feb0, Feb1, VersioneVerdetto.V2);
            Must(h.Copertura!.OreComparabili == 336 && h.Copertura.CoperturaOrariaPct == 50.0m && h.Copertura.SopraSoglia && h.Esito == EsitoVerdetto.Coerente && h.Giornaliera.Contati == 14, "exactly 50 %: " + h.Frase);
            var below = Ore(Feb0, Feb1, t => (1.0m, LocalDay(t) <= 14 && LocalHour(t) != 0 ? 1.0m : null));
            var b1 = Cal(below, Feb0, Feb1, VersioneVerdetto.V1); var b2 = Cal(below, Feb0, Feb1, VersioneVerdetto.V2);
            Must(b2.Copertura!.OreComparabili == 322 && b2.Copertura.CoperturaOrariaPct == 47.9m && !b2.Copertura.SopraSoglia && b1.Giornaliera.Contati == 14 && b1.Esito != EsitoVerdetto.NonCalcolabile && b2.Esito == EsitoVerdetto.NonCalcolabile, "47.9 %: " + b2.Frase);
            Must(Cov(2000, i => i < 1000).SopraSoglia && !Cov(2000, i => i < 999).SopraSoglia && Cov(2000, i => i < 999).CoperturaOrariaPct == 50.0m, "the threshold is tested on the integers, not on the shown number");
            Must(!Cov(0, i => true).SopraSoglia, "no hour at all: below");
        });

        // ------------------------------------------------------------------------------------------------ MAT-005 / MAT-006
        check("CONTRACT v0.4.43.1 MAT431-005 lacune concentrate: 48 ore con le 24 ore 12–35 mancanti di fila → copertura 50.0 %, 1 buco, il più lungo 24 ore, quota 100.0 % delle ore mancanti", () =>
        {
            var c = Cov(48, i => i is < 12 or >= 36);
            Must(c.OreComparabili == 24 && c.CoperturaOrariaPct == 50.0m && c.BuchiNumero == 1 && c.BuchoPiuLungoOre == 24 && c.QuotaBucoMaggiorePct == 100.0m, $"{c.BuchiNumero} {c.BuchoPiuLungoOre} {c.QuotaBucoMaggiorePct}");
            var edge = Cov(6, i => i is not (0 or 5));
            Must(edge.BuchiNumero == 2 && edge.BuchoPiuLungoOre == 1 && edge.QuotaBucoMaggiorePct == 50.0m, "a gap at each end of the period: two gaps of 1 hour, share 1/2 = 50.0 %");
        });
        check("CONTRACT v0.4.43.1 MAT431-006 lacune distribuite: le stesse 48 ore con le ore dispari mancanti → la stessa copertura (50.0 %), ma 24 buchi da 1 ora, il più lungo 1, quota 1/24 = 4.2 %; la soglia complessiva giudica la copertura, non la forma delle lacune (la distribuzione è mostrata, non decide)", () =>
        {
            var c = Cov(48, i => i % 2 == 0);
            Must(c.OreComparabili == 24 && c.CoperturaOrariaPct == 50.0m && c.BuchiNumero == 24 && c.BuchoPiuLungoOre == 1 && c.QuotaBucoMaggiorePct == 4.2m, $"{c.BuchiNumero} {c.BuchoPiuLungoOre} {c.QuotaBucoMaggiorePct}");
            Must(c.SopraSoglia == Cov(48, i => i is < 12 or >= 36).SopraSoglia, "same coverage, same outcome of the threshold, whatever the shape of the gaps");
        });

        // ------------------------------------------------------------------------------------------------ MAT-007
        check("CONTRACT v0.4.43.1 MAT431-007 media osservata nulla: tre mesi (0;5): Σm = 0, media 0 → né NMBE né CV(RMSE) (v1 e v2), la risoluzione è «non calcolabile» con «zero o negativa»; febbraio con tutte le ore misurate a 0.0 → «non calcolabile», nessun numero", () =>
        {
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var m = Verdetto.Metriche(Enumerable.Repeat((0m, 5m), 3).ToList(), ver);
                Must(m.NmbePct is null && m.CvRmsePct is null && m.MediaMisurato == 0m, "metrics " + ver);
                var r = Verdetto.Risoluzione("mese", Enumerable.Repeat((0m, 5m), 3).ToList(), 3, 5.0m, 15.0m, false, ver);
                Must(!r.Calcolabile && r.Esito == EsitoVerdetto.NonCalcolabile && r.Motivo!.Contains("zero o negativa"), "resolution " + ver);
            }
            var zero = Ore(Feb0, Feb1, t => (1.0m, 0.0m));
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 }) Must(Cal(zero, Feb0, Feb1, ver).Esito == EsitoVerdetto.NonCalcolabile, "month of zeros " + ver);
        });

        // ------------------------------------------------------------------------------------------------ MAT-008
        check("CONTRACT v0.4.43.1 MAT431-008 denominatore nullo: n = 0 → niente; Σm = 0 con valori che si annullano (5;0) (−5;0) → nessuna NMBE; con n = 1 il divisore n−1 vale 0 → CV(RMSE) di v2 non calcolabile (null), la NMBE sì (+10.0), v1 dà |d|/media = 10.0", () =>
        {
            var e = Verdetto.Metriche(new List<(decimal, decimal)>(), VersioneVerdetto.V2);
            Must(e.N == 0 && e.NmbePct is null && e.CvRmsePct is null, "n = 0");
            var z = Verdetto.Metriche(P((5m, 0m), (-5m, 0m)), VersioneVerdetto.V2);
            Must(z.NmbePct is null && z.CvRmsePct is null, "Σm = 0");
            var one = P((100m, 90m));
            var b = Verdetto.Metriche(one, VersioneVerdetto.V2);
            Must(b.NmbePct == 10.0m && b.CvRmsePct is null && b.CvRmseEsattaPct is null && Verdetto.Metriche(one, VersioneVerdetto.V1).CvRmsePct == 10.0m, "n = 1");
        });

        // ------------------------------------------------------------------------------------------------ MAT-009
        check("CONTRACT v0.4.43.1 MAT431-009 osservazioni insufficienti: due mesi contati → «non calcolabile» sui mesi (ne servono 3), 13 giorni → «non calcolabile» sui giorni (ne servono 14), anche con v2 e con la copertura piena; 14 giorni calcolabile; febbraio con 13 giorni interi → v2 non calcolabile con i due motivi", () =>
        {
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var m2 = Verdetto.Risoluzione("mese", Enumerable.Repeat((100m, 100m), 2).ToList(), 3, 5.0m, 15.0m, false, ver);
                var d13 = Verdetto.Risoluzione("giorno", Enumerable.Repeat((100m, 100m), 13).ToList(), 14, 10.0m, 30.0m, true, ver);
                var d14 = Verdetto.Risoluzione("giorno", Enumerable.Repeat((100m, 100m), 14).ToList(), 14, 10.0m, 30.0m, true, ver);
                Must(!m2.Calcolabile && m2.Motivo!.Contains("servono almeno 3") && !d13.Calcolabile && d13.Motivo!.Contains("servono almeno 14") && d14.Calcolabile, "minimums " + ver);
            }
            var pairs = Ore(Feb0, Feb1, t => (1.0m, LocalDay(t) <= 13 ? 1.0m : null));   // 13 whole days = 312 h of 672 = 46.4 %
            var r = Cal(pairs, Feb0, Feb1, VersioneVerdetto.V2);
            Must(r.Esito == EsitoVerdetto.NonCalcolabile && r.Frase.Contains("Mesi: servono almeno 3 mesi contati") && r.Frase.Contains("Giorni: servono almeno 14 giorni contati"), r.Frase);
        });

        // ------------------------------------------------------------------------------------------------ MAT-010
        check("CONTRACT v0.4.43.1 MAT431-010 valori negativi, secondo la semantica della grandezza: l'energia consumata non è negativa (un contatore che cala è escluso a monte, non è un valore del verdetto); se la media del misurato è negativa il verdetto non si calcola; un valore negativo dentro una somma positiva conta col segno: (300;100) (−50;100) (300;100): d = 200, −150, 200, Σd = 250, Σm = 550 → NMBE 45.5; un modello negativo è un file rifiutato", () =>
        {
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                Must(Verdetto.Metriche(P((-10m, 5m), (-20m, 5m), (-30m, 5m)), ver).NmbePct is null, "negative mean " + ver);
                var m = Verdetto.Metriche(P((300m, 100m), (-50m, 100m), (300m, 100m)), ver);
                Must(m.NmbePct == 45.5m && m.MediaMisurato == 183.333m, $"signed sums {ver}: {m.NmbePct} {m.MediaMisurato}");
            }
            // the model: a negative value is a row that cannot be read (the file is refused when it is one of the 8760 hours)
            var rows = Enumerable.Range(0, 8760).Select(i => (Data: new DateTime(2001, 1, 1).AddHours(i).ToString("yyyy-MM-dd HH:mm", Inv), Valore: i == 5 ? "-1.0" : "1.0")).ToList();
            var (model, why, valid, bad) = ModelloOrario.Costruisci(rows, false);
            Must(model is null && valid == 8759 && bad == 1 && why!.Contains("8759"), "negative model value: " + why);
        });

        // ------------------------------------------------------------------------------------------------ MAT-011
        check("CONTRACT v0.4.43.1 MAT431-011 NaN e infinito: una riga del modello con NaN, Infinity, −Infinity o 1e999 non è leggibile (mai uno zero in silenzio): con quella ora il file è rifiutato e la riga è contata; le metriche del verdetto non sono mai NaN né infinite: sono un numero decimale o null", () =>
        {
            foreach (string text in new[] { "NaN", "Infinity", "-Infinity", "1e999", "∞", "1,0e", "" })
            {
                var rows = Enumerable.Range(0, 8760).Select(i => (Data: new DateTime(2001, 1, 1).AddHours(i).ToString("yyyy-MM-dd HH:mm", Inv), Valore: i == 100 ? text : "1.0")).ToList();
                var (model, why, valid, bad) = ModelloOrario.Costruisci(rows, false);
                Must(model is null && valid == 8759 && bad == 1 && why!.Contains("non è leggibile"), $"«{text}»: {why}");
            }
            var all = Enumerable.Range(0, 8760).Select(i => (Data: new DateTime(2001, 1, 1).AddHours(i).ToString("yyyy-MM-dd HH:mm", Inv), Valore: "1.0")).Append((Data: "2001-01-01 00:00", Valore: "NaN")).ToList();
            var extra = ModelloOrario.Costruisci(all, false);
            Must(extra.Modello is not null && extra.RigheNonValide == 1 && extra.Modello.Valori[0] == 1.0m, "a NaN row after a complete year is a bad row (counted, reported) and never replaces the value of that hour");
            var rnd = new Random(7);
            for (int k = 0; k < 200; k++)
            {
                var data = Enumerable.Range(0, rnd.Next(0, 6)).Select(_ => ((decimal)rnd.Next(-5000, 5000) / 10m, (decimal)rnd.Next(-5000, 5000) / 10m)).ToList();
                foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
                {
                    var m = Verdetto.Metriche(data, ver);
                    Must(m.NmbePct is null || Math.Abs(m.NmbePct.Value) < 1e12m, "finite NMBE");
                    Must(m.CvRmsePct is null || (m.CvRmsePct.Value >= 0 && m.CvRmsePct.Value < 1e12m), "finite CV(RMSE)");
                }
            }
        });

        // ------------------------------------------------------------------------------------------------ MAT-012
        check("CONTRACT v0.4.43.1 MAT431-012 overflow numerico: tre mesi (1e15;0) → d² = 1e30 supera il limite di 7.9e28 dell'aritmetica decimale: nessuna eccezione, le metriche sono «non calcolabili» con la frase «troppo grandi»; la somma delle misure oltre il limite lo stesso; con 1e13 (d² = 1e26) il calcolo riesce", () =>
        {
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var big = Verdetto.Risoluzione("mese", Enumerable.Repeat((1e15m, 0m), 3).ToList(), 3, 5.0m, 15.0m, false, ver);
                Must(!big.Calcolabile && big.Esito == EsitoVerdetto.NonCalcolabile && big.Motivo!.Contains("troppo grandi"), "squares overflow " + ver + ": " + big.Motivo);
                var sum = Verdetto.Risoluzione("mese", Enumerable.Repeat((6e28m, 0m), 3).ToList(), 3, 5.0m, 15.0m, false, ver);
                Must(!sum.Calcolabile && sum.Motivo!.Contains("troppo grandi"), "sum overflow " + ver);
                var ok = Verdetto.Risoluzione("mese", Enumerable.Repeat((1e13m, 0m), 3).ToList(), 3, 5.0m, 15.0m, false, ver);
                Must(ok.Calcolabile && ok.Metriche!.NmbePct == 100.0m, "1e13 still computes " + ver);
            }
            var pairs = Ore(Feb0, Feb1, t => (0m, 1e15m));
            var r = Cal(pairs, Feb0, Feb1, VersioneVerdetto.V2);   // no exception on the whole path
            Must(r.Esito == EsitoVerdetto.NonCalcolabile && r.Frase.Contains("troppo grandi"), r.Frase);
        });

        // ------------------------------------------------------------------------------------------------ MAT-013
        check("CONTRACT v0.4.43.1 MAT431-013 valori subito sotto e sopra le soglie, sui numeri non arrotondati: NMBE 5.04 (v1 mostra 5.0 «coerente», v2 «da rivedere» con la frase dell'arrotondamento), 5.05 (entrambi «da rivedere», mostrato 5.1), 5.00 e −5.00 (dentro), CV(RMSE) 15.04 (v1 12.3 dentro, v2 mostrato 15.0 ma 15.04 oltre), giorni NMBE 10.04 (v1 dentro, v2 oltre)", () =>
        {
            Must(Run1(Enumerable.Repeat((100m, 94.96m), 4), VersioneVerdetto.V1).Esito == EsitoVerdetto.Coerente, "5.04 v1");
            var v2 = Run1(Enumerable.Repeat((100m, 94.96m), 4), VersioneVerdetto.V2);
            Must(v2.Esito == EsitoVerdetto.DaRivedere && v2.Metriche!.NmbePct == 5.0m && v2.Metriche.NmbeEsattaPct == 5.04m && v2.Frase.Contains("non arrotondato") && v2.Frase.Contains("+5.04 %") && v2.Frase.Contains("lo scarto medio."), "5.04 v2: " + v2.Frase);
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var o = Run1(Enumerable.Repeat((100m, 94.95m), 4), ver);
                Must(o.Esito == EsitoVerdetto.DaRivedere && o.Metriche!.NmbePct == 5.1m && o.Metriche.NmbeEsattaPct == (ver == VersioneVerdetto.V2 ? 5.05m : 5.05m) && !o.Frase.Contains("non arrotondato"), "5.05 " + ver + ": " + o.Frase);
                Must(Run1(Enumerable.Repeat((100m, 95m), 4), ver).Esito == EsitoVerdetto.Coerente && Run1(Enumerable.Repeat((100m, 105m), 4), ver).Esito == EsitoVerdetto.Coerente, "the limit is inside " + ver);
            }
            var c = P((100m, 84.96m), (100m, 115.04m), (100m, 100m));   // d = 15.04, −15.04, 0: Σd = 0; v1 √(2·15.04²/3) = 12.29; v2 √(2·15.04²/2) = 15.04
            var a1 = Run1(c, VersioneVerdetto.V1); var a2 = Run1(c, VersioneVerdetto.V2);
            Must(a1.Esito == EsitoVerdetto.Coerente && a1.Metriche!.CvRmsePct == 12.3m, "CV v1: " + a1.Frase);
            Must(a2.Esito == EsitoVerdetto.DaRivedere && a2.Metriche!.CvRmsePct == 15.0m && a2.Metriche.CvRmseEsattaPct is > 15.039m and < 15.041m && a2.Frase.Contains("la dispersione.") && a2.Frase.Contains("15.04 %"), "CV v2: " + a2.Frase);
            var d = Enumerable.Repeat((100m, 89.96m), 14).ToList();
            var g1 = Verdetto.Risoluzione("giorno", d, 14, 10.0m, 30.0m, true, VersioneVerdetto.V1); var g2 = Verdetto.Risoluzione("giorno", d, 14, 10.0m, 30.0m, true, VersioneVerdetto.V2);
            Must(g1.Esito == EsitoVerdetto.Coerente && g2.Esito == EsitoVerdetto.DaRivedere && g2.Provvisorio && g2.Metriche!.CvRmsePct == 10.4m, $"days: {g1.Frase} | {g2.Frase}");   // v2 CV = 10.04 · √(14/13) = 10.419
        });

        // ------------------------------------------------------------------------------------------------ MAT-014
        check("CONTRACT v0.4.43.1 MAT431-014 differenze fra le convenzioni statistiche n, n−1, n−p: (100;90) (100;110) (100;100): Σd² = 200 → n: √(200/3) = 8.165 → 8.2; n−1: √(200/2) = 10.0; con n = 2: n 10.0, n−1 14.1; con p = 0 il divisore è n (v1), con p = 1 è n−1 (v2): lo scarto fra i due è √(n/(n−1)); NMBE uguale (n si semplifica); la versione e il divisore sono nel risultato", () =>
        {
            var c = P((100m, 90m), (100m, 110m), (100m, 100m));
            var a = Verdetto.Metriche(c, VersioneVerdetto.V1); var b = Verdetto.Metriche(c, VersioneVerdetto.V2);
            Must(a.NmbePct == 0m && b.NmbePct == 0m && a.CvRmsePct == 8.2m && b.CvRmsePct == 10.0m && a.DivisoreCvRmse == "n" && b.DivisoreCvRmse == "n−1", $"{a.CvRmsePct} / {b.CvRmsePct}");
            var two = P((100m, 90m), (100m, 110m));
            Must(Verdetto.Metriche(two, VersioneVerdetto.V1).CvRmsePct == 10.0m && Verdetto.Metriche(two, VersioneVerdetto.V2).CvRmsePct == 14.1m, "n = 2");
            Must(Verdetto.Metriche(c).CvRmsePct == 8.2m, "the call without version is v1 (the numbers of v0.4.42)");
            decimal ratio = b.CvRmseEsattaPct!.Value / a.CvRmseEsattaPct!.Value;
            Must(Math.Abs((double)ratio - Math.Sqrt(3.0 / 2.0)) < 1e-9, "v2 / v1 = √(n/(n−1)) = √1.5: " + ratio);
            Must(Verdetto.LimitiV2.Any(x => x.Contains("(n − 1)")) && Verdetto.Limiti.Any(x => x.Contains("senza sottrarre parametri (p = 0)")), "the declared limits of each version name their divisor");
        });

        // ------------------------------------------------------------------------------------------------ MAT-015
        check("CONTRACT v0.4.43.1 MAT431-015 confronto con un calcolo indipendente: 40 serie (generatore con seme fisso) di 3–60 periodi: NMBE e CV(RMSE) di v1 e v2 uguali a quelli di una formula scritta qui in aritmetica double (due passate: media, poi scarti), scarto relativo < 1e-9 (decimale esatto contro double); il ricalcolo dal CSV del programma vero è in tools/test_verdetto_v04431.py", () =>
        {
            var rnd = new Random(20260312);
            for (int k = 0; k < 40; k++)
            {
                int n = rnd.Next(3, 61);
                var data = Enumerable.Range(0, n).Select(_ => { decimal m = rnd.Next(1000, 90000) / 10m; return (m, Math.Round(m * (0.7m + rnd.Next(0, 600) / 1000m), 3)); }).ToList();
                double mean = data.Average(x => (double)x.m);
                double sd = data.Sum(x => (double)(x.m - x.Item2)), sm = data.Sum(x => (double)x.m);
                double nmbe = 100.0 * sd / sm;
                double ss = data.Sum(x => Math.Pow((double)(x.m - x.Item2), 2));
                foreach (var (ver, df) in new[] { (VersioneVerdetto.V1, n), (VersioneVerdetto.V2, n - 1) })
                {
                    double cv = Math.Sqrt(ss / df) / mean * 100.0;
                    var m = Verdetto.Metriche(data.Select(x => (x.m, x.Item2)).ToList(), ver);
                    Must(Math.Abs((double)m.NmbeEsattaPct! - nmbe) <= 1e-9 * Math.Max(1.0, Math.Abs(nmbe)), $"NMBE {k} {ver}: {m.NmbeEsattaPct} vs {nmbe}");
                    Must(Math.Abs((double)m.CvRmseEsattaPct! - cv) <= 1e-9 * Math.Max(1.0, cv), $"CV {k} {ver}: {m.CvRmseEsattaPct} vs {cv}");
                    Must(m.NmbePct == Math.Round((decimal)nmbe, 1, MidpointRounding.AwayFromZero) || Math.Abs(nmbe * 10 - Math.Round(nmbe * 10)) > 0.49999, "displayed NMBE is the rounded one");
                }
            }
        });

        // ------------------------------------------------------------------------------------------------ MAT-016
        check("CONTRACT v0.4.43.1 MAT431-016 anni climatici differenti: un modello è un anno tipo e il suo anno scritto nel file non conta: lo stesso file con le righe datate 2001 o 2004 (bisestile, con le righe del 29.02 messe da parte) dà gli stessi 8760 valori; il 29.02.2028 usa il 28.02 (22.810 kWh alle 10 solari); due modelli diversi (1.0 e 1.1 kWh) danno verdetti diversi sulle stesse misure, ciascuno ripetibile", () =>
        {
            decimal V(int m, int d, int h) => (m * 10000 + d * 100 + h) / 1000m;
            List<(string, string)> Rows(int year) => Enumerable.Range(0, 366 * 24).Select(i => new DateTime(year, 1, 1).AddHours(i)).Where(t => t.Year == year)
                .Select(t => (t.ToString("yyyy-MM-dd HH:mm", Inv), V(t.Month, t.Day, t.Hour).ToString("0.###", Inv))).ToList();
            var m2001 = ModelloOrario.Costruisci(Rows(2001), false); var m2004 = ModelloOrario.Costruisci(Rows(2004), false);
            Must(m2001.Modello is not null && m2004.Modello is not null && m2001.Modello.Valori.SequenceEqual(m2004.Modello.Valori), "the year in the file does not matter");
            Must(m2004.Modello!.Valore(U(2028, 2, 29, 9), Zurigo) == 22.810m && m2004.Modello.Valore(U(2028, 2, 28, 9), Zurigo) == 22.810m, "29 February uses 28 February: " + m2004.Modello.Valore(U(2028, 2, 29, 9), Zurigo));
            var meas = Ore(Feb0, Feb1, t => (1.0m, 1.0m)); var modelB = Ore(Feb0, Feb1, t => (1.1m, 1.0m));
            var a = Cal(meas, Feb0, Feb1, VersioneVerdetto.V2); var b = Cal(modelB, Feb0, Feb1, VersioneVerdetto.V2);
            Must(a.Giornaliera.Metriche!.NmbePct == 0m && b.Giornaliera.Metriche!.NmbePct == -10.0m, "model B 1.1 vs measured 1.0: d = −0.1, Σd/Σm = −10.0 %: " + b.Giornaliera.Metriche!.NmbePct);
            Must(b.Esito == EsitoVerdetto.Coerente && Cal(modelB, Feb0, Feb1, VersioneVerdetto.V2).Frase == b.Frase, "−10.0 is the limit and it is inside; the same input gives the same sentence");
        });

        // ------------------------------------------------------------------------------------------------ MAT-017
        check("CONTRACT v0.4.43.1 MAT431-017 intervalli temporali non coincidenti: un periodo di febbraio (672 ore) con coppie solo per le prime 100 ore → le ore teoriche sono 672 (dall'intervallo, non dalle coppie) e le altre 572 sono un buco; un periodo che finisce a metà giorno (adesso = 12:00 locali del 1° febbraio) ha 12 ore teoriche e il giorno conta con 12 su 24 (la metà), con 11 ore (adesso = 11:00) no, e la frase dice che una parte del giorno non è ancora passata; il mese di 29.02.2028 ha 24 ore", () =>
        {
            var some = Ore(Feb0, Feb0.AddHours(100), t => (1.0m, 1.0m));
            var r = Cal(some, Feb0, Feb1, VersioneVerdetto.V2); var c = r.Copertura!;
            Must(c.OreTeoriche == 672 && c.OreComparabili == 100 && c.BuchiNumero == 1 && c.BuchoPiuLungoOre == 572 && c.QuotaBucoMaggiorePct == 100.0m && !c.SopraSoglia, $"{c.OreTeoriche} {c.OreComparabili} {c.BuchoPiuLungoOre}");
            var day = Ore(Feb0, Feb0.AddHours(12), t => (1.0m, 1.0m));
            var h12 = Verdetto.Calcola(day, Feb0, Feb1, U(2026, 2, 1, 11), Zurigo, VersioneVerdetto.V2);   // 11:00Z = 12:00 local: the cut is 12 hours after the start of the day
            Must(h12.Copertura!.OreTeoriche == 12 && h12.Copertura.OreComparabili == 12 && h12.Giorni.Count == 1 && h12.Giorni[0].Contato && h12.Giorni[0].Parti == 24 && h12.Giorni[0].PartiUsate == 12, "12 of 24 counts: " + h12.Giorni[0].Motivo);
            var day11 = Ore(Feb0, Feb0.AddHours(11), t => (1.0m, 1.0m));
            var h11 = Verdetto.Calcola(day11, Feb0, Feb1, U(2026, 2, 1, 10), Zurigo, VersioneVerdetto.V2);
            Must(h11.Giorni.Count == 1 && !h11.Giorni[0].Contato && h11.Giorni[0].Motivo!.Contains("11 su 24") && h11.Giorni[0].Motivo!.Contains("non è ancora passata") && h11.Copertura!.OreTeoriche == 11, "11 of 24 does not: " + h11.Giorni[0].Motivo);
            var leapDa = U(2028, 2, 28, 23); var leapA = U(2028, 2, 29, 23);
            var leap = Cal(Ore(leapDa, leapA, t => (1m, 1m)), leapDa, leapA, VersioneVerdetto.V2);
            Must(leap.Giorni.Count == 1 && leap.Giorni[0].Parti == 24 && leap.Giorni[0].Nome == "2028-02-29" && leap.Copertura!.OreTeoriche == 24, "29.02.2028: one day of 24 hours");
            var dstDa = U(2027, 3, 27, 23); var dstA = U(2027, 3, 28, 22);   // 28.03.2027: 23 hours
            var dst = Cal(Ore(dstDa, dstA, t => (1m, 1m)), dstDa, dstA, VersioneVerdetto.V2);
            Must(dst.Giorni[0].Parti == 23 && dst.Copertura!.OreTeoriche == 23 && dst.Copertura.CoperturaOrariaPct == 100.0m, "23-hour day: 23 theoretical hours, 100.0 %");
        });

        // ------------------------------------------------------------------------------------------------ MAT-018
        check("CONTRACT v0.4.43.1 MAT431-018 valori estremi ma validi: energie di 1e12 kWh con scarto 1 kWh → NMBE ≈ 1e-10 % (mostrata 0.0), nessun errore; energie di 0.001 kWh con modello 0.002 → NMBE −100.0 %; una sola ora con un valore enorme fra ore normali non rompe il conteggio; 8760 coppie (un anno) si calcolano", () =>
        {
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var huge = Verdetto.Metriche(Enumerable.Repeat((1e12m, 1e12m - 1m), 3).ToList(), ver);
                Must(huge.NmbePct == 0.0m && huge.NmbeEsattaPct > 0 && huge.NmbeEsattaPct < 1e-9m && huge.CvRmsePct == 0.0m, $"1e12 {ver}: {huge.NmbeEsattaPct}");
                var tiny = Verdetto.Metriche(Enumerable.Repeat((0.001m, 0.002m), 3).ToList(), ver);
                Must(tiny.NmbePct == -100.0m, $"tiny {ver}: {tiny.NmbePct}");
            }
            var spike = Ore(Feb0, Feb1, t => (1.0m, t == Feb0.AddHours(300) ? 1e9m : 1.0m));
            var r = Cal(spike, Feb0, Feb1, VersioneVerdetto.V2);
            Must(r.Copertura!.OreComparabili == 672 && r.Giornaliera.Contati == 28 && r.Esito == EsitoVerdetto.DaRivedere, "a spike counts as a value: " + r.Frase);
            var year = Ore(U(2025, 12, 31, 23), U(2026, 12, 31, 23), t => (1.0m, 1.0m));
            Must(Cal(year, U(2025, 12, 31, 23), U(2026, 12, 31, 23), VersioneVerdetto.V2).Mensile.Contati == 12, "a whole year: 12 months");
        });

        // ------------------------------------------------------------------------------------------------ MAT-019
        check("CONTRACT v0.4.43.1 MAT431-019 riproducibilità dei risultati: lo stesso input dà la stessa frase, le stesse metriche, la stessa copertura e lo stesso elenco di periodi, anche con le coppie in un altro ordine e con otto calcoli in parallelo; verdetto v1 e v2 non si influenzano (nessuno stato condiviso). Il rapporto JSON/CSV/pagina sullo stesso input è provato in tools/test_verdetto_v04431.py", () =>
        {
            var da = U(2025, 12, 31, 23); var a = U(2026, 3, 31, 22);
            var pairs = Ore(da, a, t => (1.0m + (t.Hour % 5) * 0.01m, 1.0m + (t.Hour % 3) * 0.02m));
            string Sig(RisultatoVerdetto r) => string.Join("|", r.Metodo, r.Frase, r.Mensile.Metriche, r.Giornaliera.Metriche, r.Copertura, string.Join(",", r.Giorni.Select(x => x.Nome + x.MisuratoKwh)), string.Join(",", r.Mesi.Select(x => x.Nome + x.DifferenzaKwh)), string.Join(";", r.Indizi.Select(x => x.Frase)));
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                string one = Sig(Cal(pairs, da, a, ver));
                var shuffled = pairs.OrderBy(x => (x.OraUtc.Ticks * 2654435761L) % 1000003).ToList();
                Must(one == Sig(Cal(shuffled, da, a, ver)), "another order " + ver);
                var results = new string[8];
                Parallel.For(0, 8, i => results[i] = Sig(Cal(pairs, da, a, i % 2 == 0 ? ver : (ver == VersioneVerdetto.V1 ? VersioneVerdetto.V2 : VersioneVerdetto.V1))));
                Must(Enumerable.Range(0, 8).Where(i => i % 2 == 0).All(i => results[i] == one), "eight parallel runs " + ver);
            }
        });

        // ------------------------------------------------------------------------------------------------ MAT-020
        check("CONTRACT v0.4.43.1 MAT431-020 assenza di regressioni nelle analisi precedenti: l'esempio E di 24.8 con verdetto v1 dà ancora i numeri della 0.4.42 (modello 0.9 / 1.0 / 1.1 kWh all'ora in gen/feb/mar, misure 1.0: mesi NMBE 0.0, CV(RMSE) 8.4, «coerente»; giorni CV 8.3), con v2 solo il CV(RMSE) cambia (10.3, ×√(3/2)); i limiti, i minimi e il conteggio dei periodi sono quelli di prima; il resto (confronto, totali, copertura, superamenti) è nei test delle versioni precedenti, tutti nel giro completo", () =>
        {
            var da = U(2025, 12, 31, 23); var a = U(2026, 3, 31, 22);
            var pairs = Ore(da, a, t => { int mo = TimeZoneInfo.ConvertTimeFromUtc(t, Zurigo).Month; return (mo == 1 ? 0.9m : mo == 2 ? 1.0m : 1.1m, 1.0m); });
            // by hand: Jan m = 744, s = 669.6, d = 74.4; Feb m = s = 672, d = 0; Mar (743 hours: the clock changes on 29.03) m = 743, s = 817.3, d = −74.3; Σd = 0.1, Σm = 2159 → NMBE 0.0046 → 0.0;
            // v1 CV = √((74.4² + 74.3²) / 3) / (2159/3) · 100 = √3685.28 / 719.667 · 100 = 8.43 → 8.4; v2 = √(11055.85 / 2) / 719.667 · 100 = 10.33 → 10.3
            var v1 = Cal(pairs, da, a, VersioneVerdetto.V1); var v2 = Cal(pairs, da, a, VersioneVerdetto.V2);
            Must(v1.Metodo == "verdetto v1" && v1.Mensile.Contati == 3 && v1.Mensile.Metriche!.NmbePct == 0.0m && v1.Mensile.Metriche.CvRmsePct == 8.4m && v1.Esito == EsitoVerdetto.Coerente && v1.Base == "mese", "v1 months: " + v1.Frase);
            Must(v1.Giornaliera.Contati == 90 && v1.Giornaliera.Metriche!.CvRmsePct == 8.3m, "v1 days: " + v1.Giornaliera.Metriche!.CvRmsePct);
            Must(v2.Mensile.Metriche!.NmbePct == 0.0m && v2.Mensile.Metriche.CvRmsePct == 10.3m && v2.Esito == EsitoVerdetto.Coerente && v2.Mensile.Contati == 3 && v2.Giornaliera.Contati == 90, "v2: " + v2.Frase);
            Must(v1.Mensile.LimiteNmbePct == 5.0m && v1.Mensile.LimiteCvRmsePct == 15.0m && v1.Giornaliera.LimiteNmbePct == 10.0m && v1.Giornaliera.LimiteCvRmsePct == 30.0m && Verdetto.MinimoMesi == 3 && Verdetto.MinimoGiorni == 14, "limits and minimums unchanged");
            Must(ReferenceEquals(v1.Limiti, Verdetto.Limiti) && v1.Frase.Contains("entro i limiti (NMBE fra −5 % e +5 %, CV(RMSE) al più 15 %)"), "the sentence of v1 is the one of v0.4.42");
        });
        // ------------------------------------------------------------------------------------------------ correction 1, F-6
        check("CONTRACT v0.4.43.1 F-6 frase di v2 sotto la soglia: 1079 ore misurate su 2160 sono 49.9537 %: arrotondate a un decimale darebbero «50.0 %», uguale alla soglia, e la frase sarebbe «50.0 %, sotto la soglia di 50 %»; si mostrano i decimali che servono (49.95 %), 1080 su 2160 (50 % esatto) e' sopra la soglia e non e' «non calcolabile»; PctCopertura mai uguale alla soglia quando e' sotto", () =>
        {
            var da = U(2025, 12, 31, 23); var a = da.AddHours(2160);
            var below = Ore(da, a, t => (1m, (t - da).TotalHours < 1079 ? 1m : null));
            var r = Cal(below, da, a, VersioneVerdetto.V2); var c = r.Copertura!;
            Must(c.OreTeoriche == 2160 && c.OreComparabili == 1079 && c.CoperturaOrariaPct == 50.0m && !c.SopraSoglia, $"coverage {c.OreComparabili}/{c.OreTeoriche} {c.CoperturaOrariaPct} (the rounded number IS the threshold, the comparison is on the integers)");
            Must(r.Esito == EsitoVerdetto.NonCalcolabile && r.Frase.Contains("la copertura oraria complessiva è 49.95 % (1’079 ore con un'energia misurata certa su 2’160), sotto la soglia di 50 %") && !r.Frase.Contains("50.0 %"), "sentence: " + r.Frase);
            var at = Ore(da, a, t => (1m, (t - da).TotalHours < 1080 ? 1m : null));
            var q = Cal(at, da, a, VersioneVerdetto.V2);
            Must(q.Copertura!.SopraSoglia && q.Copertura.CoperturaOrariaPct == 50.0m && !q.Frase.Contains("sotto la soglia"), "exactly at the threshold: not below: " + q.Frase);
            Must(Verdetto.PctCopertura(1079, 2160, 50m) == "49.95 %" && Verdetto.PctCopertura(1080, 2160, 50m) == "50.0 %" && Verdetto.PctCopertura(168, 672, 50m) == "25.0 %" && Verdetto.PctCopertura(0, 0, 50m) == "0.0 %", "one decimal when it is enough");
            Must(Verdetto.PctCopertura(4999, 10000, 50m) == "49.99 %" && Verdetto.PctCopertura(49999, 100000, 50m) == "49.999 %" && Verdetto.PctCopertura(499999, 1000000, 50m) == "49.9999 %", "decimals grow until the number differs from the threshold");
            Must(Verdetto.PctCopertura(4999999, 10000000, 50m) == "49.9999 %", "beyond four decimals the number is truncated, never rounded up to the threshold: " + Verdetto.PctCopertura(4999999, 10000000, 50m));
        });

        check("CONTRACT v0.4.43.1 F-6 nessun frammento vuoto «Mesi:  Giorni: »: tre mesi calcolabili ma con il 25.6 % di copertura (552 ore su 2159) e giorni calcolabili: la frase di v2 non contiene «Mesi:» ne' «Giorni:»; se solo i mesi non bastano compare solo «Mesi: …» con la sua ragione; se nessuna risoluzione basta compaiono tutte e due con le loro ragioni", () =>
        {
            var da = U(2025, 12, 31, 23); var a = U(2026, 3, 31, 22); int[] limit = { 0, 16, 14, 16 };
            var p3 = Ore(da, a, t => { var loc = TimeZoneInfo.ConvertTimeFromUtc(t, Zurigo); return (1.05m, loc.Day <= limit[loc.Month] && loc.Hour % 2 == 0 ? 1.0m : null); });
            var r = Cal(p3, da, a, VersioneVerdetto.V2);
            Must(r.Mensile.Calcolabile && r.Giornaliera.Calcolabile && r.Esito == EsitoVerdetto.NonCalcolabile && r.Frase.StartsWith("Non calcolabile: la copertura oraria complessiva è 25.6 %") && !r.Frase.Contains("Mesi:") && !r.Frase.Contains("Giorni:") && !r.Frase.EndsWith(" "), "both computable: " + r.Frase);
            var f0 = U(2026, 1, 31, 23);
            var feb = Ore(f0, U(2026, 2, 28, 23), t => (1m, LocalDay(t) <= 14 && LocalHour(t) % 2 == 0 ? 1m : null));
            var s = Cal(feb, f0, U(2026, 2, 28, 23), VersioneVerdetto.V2);
            Must(!s.Mensile.Calcolabile && s.Giornaliera.Calcolabile && s.Frase.Contains("Mesi: ") && !s.Frase.Contains("Giorni:") && !s.Frase.Contains("Mesi:  ") && !s.Frase.Contains("Mesi: Giorni"), "only months: " + s.Frase);
            var none = Cal(Ore(f0, U(2026, 2, 28, 23), t => (1m, null)), f0, U(2026, 2, 28, 23), VersioneVerdetto.V2);
            Must(none.Frase.Contains("Mesi: ") && none.Frase.Contains("Giorni: ") && !none.Frase.Contains("Mesi:  ") && !none.Frase.Contains("Mesi: Giorni"), "none: " + none.Frase);
            var v1 = Cal(Ore(f0, U(2026, 2, 28, 23), t => (1m, null)), f0, U(2026, 2, 28, 23), VersioneVerdetto.V1);
            Must(v1.Frase.StartsWith("Non calcolabile.") && v1.Frase.Contains("Mesi: ") && v1.Frase.Contains("Giorni: ") && !v1.Frase.Contains("Mesi:  "), "v1: " + v1.Frase);
        });
    }

    private static RisoluzioneVerdetto Run1(IEnumerable<(decimal, decimal)> data, VersioneVerdetto v) => Verdetto.Risoluzione("mese", data.ToList(), 3, 5.0m, 15.0m, false, v);
}
