using System.Globalization;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.43.3 · PHASE H (design 28, rule G-16): the rule that limits a good coverage total because of a badly measured month, «qualificazione v1» (0.4.43.2, selectable) against «qualificazione v2»
/// (default). Library level, fixed instants only. IDs «G16-0nn». The same cases on the running program, with the raw readings recomputed independently, are in tools/test_matematica_v04433.py.
/// PHASE G (RR-27, design 28.x): the fingerprint of the configuration (text of the page and library). Nothing here changes a number or a word of «verdetto v1» or «verdetto v2».
/// </summary>
static class V04433Checks1
{
    private static readonly TimeZoneInfo Zurigo = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int y, int mo, int d, int h = 0) => new(y, mo, d, h, 0, 0, DateTimeKind.Utc);
    private static DateTime Loc(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Zurigo);
    private static readonly DateTime T0 = U(2025, 1, 1);   // 01.01.2025 00:00Z = local 01:00
    private const int IdxDic = 8015;                        // hours from T0 to local 01.12.2025 00:00 (= 30.11.2025 23:00Z)

    /// <summary>The qualification of n hours from T0, of which «measured(i)» have a certain measured energy, with the rule chosen.</summary>
    private static QualificazioneCopertura Q(int n, Func<int, bool> measured, RegolaQualificazione r)
        => Qualificazione.Calcola(Enumerable.Range(0, n).Select(i => (T0.AddHours(i), measured(i))).ToList(), T0, n, new List<PeriodoVerdetto>(), Zurigo, r);
    /// <summary>Jan–Nov 2025 complete, then k hours of December with the given measured pattern.</summary>
    private static (QualificazioneCopertura V1, QualificazioneCopertura V2) Dic(int k, Func<int, bool> dic)
    {
        Func<int, bool> m = i => i < IdxDic || dic(i - IdxDic);
        return (Q(IdxDic + k, m, RegolaQualificazione.V1), Q(IdxDic + k, m, RegolaQualificazione.V2));
    }
    private static string F(ClasseQualificazione c) => Qualificazione.Codice(c);

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.43.3 G16-001 la lunghezza vera dei mesi svizzeri (ore): 672, 696 (2028 bisestile), 720, 744, e 743 / 745 con il cambio dell'ora", () =>
        {
            Must(Qualificazione.OreDelMese("2026-02", Zurigo) == 672 && Qualificazione.OreDelMese("2028-02", Zurigo) == 696 && Qualificazione.OreDelMese("2026-04", Zurigo) == 720 && Qualificazione.OreDelMese("2026-01", Zurigo) == 744, "plain months");
            Must(Qualificazione.OreDelMese("2026-03", Zurigo) == 743 && Qualificazione.OreDelMese("2026-10", Zurigo) == 745 && Qualificazione.OreDelMese("2025-03", Zurigo) == 743 && Qualificazione.OreDelMese("2025-10", Zurigo) == 745, "clock changes");
            Must(Qualificazione.OreDelMese("non-un-mese", Zurigo) is null, "not a month");
        });

        check("CONTRACT v0.4.43.3 G16-002 il gradino a 24 ore: undici mesi completi e 23 / 24 / 25 / 48 ore vuote di dicembre (bordo del periodo): v1 declassa da 24 ore in su, v2 non declassa (il mese e' una scheggia) e la nomina", () =>
        {
            foreach (var k in new[] { 23, 24, 25, 48 })
            {
                var (a, b) = Dic(k, _ => false);
                Must(a.ClasseComplessiva == ClasseQualificazione.Alta && b.ClasseComplessiva == ClasseQualificazione.Alta, k + " h: same overall class");
                Must(k < 24 ? a.ClasseFinale == ClasseQualificazione.Alta : a.ClasseFinale == ClasseQualificazione.Parziale && a.Declassata, "v1 at " + k + " h: " + F(a.ClasseFinale));
                Must(b.ClasseFinale == ClasseQualificazione.Alta && !b.Declassata && b.Regola == "qualificazione v2", "v2 at " + k + " h: " + F(b.ClasseFinale));
                Must(k < 24 ? b.MesiMarginali!.SequenceEqual(new[] { "2025-12" }) && !b.Frase.Contains("Ai margini") : b.MesiMarginali!.SequenceEqual(new[] { "2025-12" }) && b.Frase.Contains("Ai margini del periodo") && b.Frase.Contains("2025-12 (" + k + " ore)"), "marginal named at " + k + " h: " + b.Frase);
                Must(b.MesiSenzaMisure!.Count == 0 && b.MesiNonContatiInsufficienti!.Count == 0, "no judged empty month");
            }
        });

        check("CONTRACT v0.4.43.3 G16-003 la soglia e' la meta' delle ore del mese: dicembre (744 ore) con 371 ore vuote non declassa, con 372 si (v2); v1 declassa in tutti e due i casi", () =>
        {
            var (a1, b1) = Dic(371, _ => false); var (a2, b2) = Dic(372, _ => false);
            Must(a1.ClasseFinale == ClasseQualificazione.Parziale && a2.ClasseFinale == ClasseQualificazione.Parziale, "v1 caps both");
            Must(b1.ClasseFinale == ClasseQualificazione.Alta && b1.MesiMarginali!.Count == 1, "v2 371: sliver, not judged: " + b1.Frase);
            Must(b2.ClasseComplessiva == ClasseQualificazione.Alta && b2.ClasseFinale == ClasseQualificazione.Parziale && b2.Declassata && b2.MesiSenzaMisure!.SequenceEqual(new[] { "2025-12" }) && b2.MesiMarginali!.Count == 0, "v2 372 judged: " + b2.Frase);
            Must(b2.Frase.Contains("Declassata a «parziale, con riserva» perché un mese del periodo non ha nessuna misura: 2025-12 (0.0 %)."), b2.Frase);
        });

        check("CONTRACT v0.4.43.3 G16-004 il gradino fra 0 e 1 ora misurata sparisce: dicembre intero (372 ore del periodo) con 0 ore misurate e con 1 ora misurata dichiara lo stesso (v2); in v1 con 1 ora misurata non declassava", () =>
        {
            var (a0, b0) = Dic(372, _ => false); var (a1, b1) = Dic(372, j => j == 0);
            Must(a0.ClasseFinale == ClasseQualificazione.Parziale && a1.ClasseFinale == ClasseQualificazione.Alta, "v1: 0 hours caps, 1 hour does not (the step)");
            Must(b0.ClasseFinale == ClasseQualificazione.Parziale && b1.ClasseFinale == ClasseQualificazione.Parziale, "v2: both cap");
            Must(b1.MesiNonContatiInsufficienti!.SequenceEqual(new[] { "2025-12" }) && b1.MesiSenzaMisure!.Count == 0 && b1.Frase.Contains("un mese del periodo, non contato, ha una copertura oraria propria sotto il 50 %: 2025-12 (0.3 %)."), b1.Frase);
        });

        check("CONTRACT v0.4.43.3 G16-005 buchi concentrati e distribuiti: dicembre intero con 7 ore al giorno misurate (distribuito, nessun giorno conta, 30 %) declassa in v2 e non in v1; con i primi 20 giorni pieni e gli ultimi 11 vuoti (concentrato, 64 %, il mese conta) non declassa in nessuna", () =>
        {
            var (a, b) = Dic(744, j => j % 24 < 7);
            Must(a.ClasseComplessiva == ClasseQualificazione.Buona && a.ClasseFinale == ClasseQualificazione.Buona && !a.Declassata, "v1 distributed: no cap (" + F(a.ClasseFinale) + ")");
            Must(b.ClasseFinale == ClasseQualificazione.Parziale && b.Declassata && b.MesiNonContatiInsufficienti!.SequenceEqual(new[] { "2025-12" }), "v2 distributed caps: " + b.Frase);
            var (c, d) = Dic(744, j => j < 480);
            Must(c.ClasseFinale == ClasseQualificazione.Alta && d.ClasseFinale == ClasseQualificazione.Alta && !c.Declassata && !d.Declassata && c.Frase == d.Frase , "concentrated: counted month at 64.5 %, same in both");
        });

        check("CONTRACT v0.4.43.3 G16-006 mesi parziali ai bordi del periodo e un dicembre che comincia a meta': il mese e' giudicato se almeno meta' delle sue ore e' nel periodo (2028, anno bisestile: febbraio 696 ore, soglia 348)", () =>
        {
            // February 2028: local 01.02.2028 00:00 = 31.01.2028 23:00Z; the period ends k hours after it, a full January before (complete)
            var t0 = U(2027, 12, 31, 23); int idxFeb = (int)(U(2028, 1, 31, 23) - t0).TotalHours;   // local 01.01.2028 00:00 .. 01.02.2028 00:00 = 744
            foreach (var (k, judged) in new[] { (347, false), (348, true), (336, false), (696, true) })
            {
                var hours = Enumerable.Range(0, idxFeb + k).Select(i => (t0.AddHours(i), i < idxFeb)).ToList();
                var v2 = Qualificazione.Calcola(hours, t0, idxFeb + k, new List<PeriodoVerdetto>(), Zurigo, RegolaQualificazione.V2);
                var v1 = Qualificazione.Calcola(hours, t0, idxFeb + k, new List<PeriodoVerdetto>(), Zurigo, RegolaQualificazione.V1);
                Must(v1.ClasseFinale == ClasseQualificazione.Parziale || v1.ClasseComplessiva != ClasseQualificazione.Alta && v1.ClasseComplessiva != ClasseQualificazione.Buona, "v1 " + k);
                bool cappable = v2.ClasseComplessiva is ClasseQualificazione.Alta or ClasseQualificazione.Buona;
                Must(!cappable || (v2.Declassata == judged), "leap Feb 2028, " + k + " h: judged=" + judged + " but " + F(v2.ClasseComplessiva) + "→" + F(v2.ClasseFinale) + " | " + v2.Frase);
                Must(judged ? v2.MesiMarginali!.Count == 0 : v2.MesiMarginali!.SequenceEqual(new[] { "2028-02" }), "marginal at " + k);
            }
        });

        check("CONTRACT v0.4.43.3 G16-007 giorni di 23 e di 25 ore: marzo 2026 ha 743 ore (soglia 372), ottobre 2026 ne ha 745 (soglia 373); la soglia segue le ore vere del mese, non 24 · giorni", () =>
        {
            foreach (var (mese, y, mo, idxFrom, span, soglia) in new[] { ("2026-03", 2026, 3, 0, 743, 372), ("2026-10", 2026, 10, 0, 745, 373) })
            {
                var start = TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), Zurigo);   // a year that begins with a complete January… to the month asked
                var mFrom = TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, mo, 1, 0, 0, 0, DateTimeKind.Unspecified), Zurigo);
                int idx = (int)(mFrom - start).TotalHours;
                foreach (var k in new[] { soglia - 1, soglia })
                {
                    var hours = Enumerable.Range(0, idx + k).Select(i => (start.AddHours(i), i < idx)).ToList();
                    var v2 = Qualificazione.Calcola(hours, start, idx + k, new List<PeriodoVerdetto>(), Zurigo, RegolaQualificazione.V2);
                    Must(v2.Mesi.Last().Nome == mese && v2.Mesi.Last().OreTeoriche == k, mese + " " + k);
                    bool alta = v2.ClasseComplessiva is ClasseQualificazione.Alta or ClasseQualificazione.Buona;
                    if (alta) Must(v2.Declassata == (k == soglia), mese + ": " + k + " hours of " + span + " → " + (v2.Declassata ? "capped" : "not capped"));
                }
            }
        });

        check("CONTRACT v0.4.43.3 G16-008 un intervallo stagionale (settembre-marzo) con tutti i mesi misurati non declassa in nessuna regola; con un mese morto in mezzo declassa in tutte e due; i mesi fuori dall'intervallo non esistono", () =>
        {
            var start = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2025, 9, 1, 0, 0, 0, DateTimeKind.Unspecified), Zurigo);
            var end = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Unspecified), Zurigo);
            int n = (int)(end - start).TotalHours;
            var all = Enumerable.Range(0, n).Select(i => (start.AddHours(i), true)).ToList();
            var dead = Enumerable.Range(0, n).Select(i => (start.AddHours(i), Loc(start.AddHours(i)).Month != 1)).ToList();
            foreach (var r in new[] { RegolaQualificazione.V1, RegolaQualificazione.V2 })
            {
                var full = Qualificazione.Calcola(all, start, n, new List<PeriodoVerdetto>(), Zurigo, r);
                Must(full.Mesi.Select(x => x.Nome).SequenceEqual(new[] { "2025-09", "2025-10", "2025-11", "2025-12", "2026-01", "2026-02", "2026-03" }) && full.ClasseFinale == ClasseQualificazione.Alta && !full.Declassata, "full season " + r);
                var gap = Qualificazione.Calcola(dead, start, n, new List<PeriodoVerdetto>(), Zurigo, r);
                Must(gap.ClasseComplessiva == ClasseQualificazione.Buona && gap.ClasseFinale == ClasseQualificazione.Parziale && gap.MesiSenzaMisure!.SequenceEqual(new[] { "2026-01" }), "dead month " + r + ": " + gap.Frase);
            }
        });

        check("CONTRACT v0.4.43.3 G16-009 senza una situazione nuova la frase di v2 e' quella di v1, parola per parola: anno completo, mese vuoto a meta' periodo, totale gia' parziale (senza mesi parziali non contati) e mese CONTATO sotto il 50 % (tutti uguali)", () =>
        {
            foreach (var m in new Func<int, bool>[] { _ => true, i => Loc(T0.AddHours(i)).Month != 6, i => Loc(T0.AddHours(i)).Month is not (3 or 4 or 5 or 6) })
            {
                var a = Q(8759, m, RegolaQualificazione.V1); var b = Q(8759, m, RegolaQualificazione.V2);
                Must(a.Frase == b.Frase && a.ClasseFinale == b.ClasseFinale && a.ClasseComplessiva == b.ClasseComplessiva && a.Declassata == b.Declassata && a.MesiContatiInsufficienti.SequenceEqual(b.MesiContatiInsufficienti) && a.MesiSenzaMisure!.SequenceEqual(b.MesiSenzaMisure!), "v1 vs v2:\n" + a.Frase + "\n" + b.Frase);
            }
            // a COUNTED month under 50 % (the first rule of 0.4.43.2, known to the verdict): the same sentence
            var q0 = U(2025, 12, 31, 23); var q1 = U(2026, 3, 31, 22);
            var pairs = new List<CoppiaOraria>();
            for (var t = q0; t < q1; t = t.AddHours(1)) pairs.Add(new CoppiaOraria(t, 1.0m, Loc(t).Month != 3 || (Loc(t).Day <= 16 && Loc(t).Hour < 20) ? 1.0m : null));
            var v1 = Verdetto.Calcola(pairs, q0, q1, q1.AddDays(5), Zurigo, VersioneVerdetto.V2, RegolaQualificazione.V1).Qualificazione!; var v2 = Verdetto.Calcola(pairs, q0, q1, q1.AddDays(5), Zurigo, VersioneVerdetto.V2, RegolaQualificazione.V2).Qualificazione!;
            Must(v1.Declassata && v1.Frase == v2.Frase && v1.MesiContatiInsufficienti.SequenceEqual(new[] { "2026-03" }) && v2.MesiContatiInsufficienti.SequenceEqual(v1.MesiContatiInsufficienti), "counted month: " + v1.Frase + "\n" + v2.Frase);
        });

        check("CONTRACT v0.4.43.3 G16-010 il verdetto non cambia con la regola: stessi numeri, stessa parola, stessa frase, stesse metriche, con v1 e con v2, su un anno con un dicembre per meta' vuoto", () =>
        {
            var da = U(2024, 12, 31, 23); var a = U(2025, 12, 15, 11);
            var pairs = new List<CoppiaOraria>();
            for (var t = da; t < a; t = t.AddHours(1)) pairs.Add(new CoppiaOraria(t, 1.0m, Loc(t).Month == 12 && Loc(t).Day > 7 ? null : 1.1m));
            foreach (var ver in new[] { VersioneVerdetto.V1, VersioneVerdetto.V2 })
            {
                var x = Verdetto.Calcola(pairs, da, a, a.AddDays(5), Zurigo, ver, RegolaQualificazione.V1); var y = Verdetto.Calcola(pairs, da, a, a.AddDays(5), Zurigo, ver, RegolaQualificazione.V2); var z = Verdetto.Calcola(pairs, da, a, a.AddDays(5), Zurigo, ver);
                Must(x.Parola == y.Parola && x.Frase == y.Frase && x.Base == y.Base && x.Esito == y.Esito && x.Mensile.Metriche!.NmbePct == y.Mensile.Metriche!.NmbePct && x.Mensile.Metriche.CvRmsePct == y.Mensile.Metriche.CvRmsePct
                    && x.Giornaliera.Metriche!.NmbePct == y.Giornaliera.Metriche!.NmbePct && x.Copertura == y.Copertura && x.Giorni.Count == y.Giorni.Count && x.Mesi.Count == y.Mesi.Count, "verdict " + ver);
                Must(z.Qualificazione!.Regola == "qualificazione v2" && x.Qualificazione!.Regola == "qualificazione v1", "default is v2");
            }
        });

        check("CONTRACT v0.4.43.3 G16-011 i quattro concetti restano separati: qualita' della copertura (classi), affidabilita' statistica (mesi contati e minimi), coerenza energetica (la parola del verdetto) e disponibilita' dei dati (mesi senza misure, ai margini) sono campi diversi; la regola non tocca ne' le classi dei mesi ne' i buchi", () =>
        {
            var (a, b) = Dic(372, _ => false);
            Must(a.Mesi.SequenceEqual(b.Mesi) && a.Buchi.Select(x => (x.Fascia, x.Numero, x.Ore)).SequenceEqual(b.Buchi.Select(x => (x.Fascia, x.Numero, x.Ore))) && a.ClasseComplessiva == b.ClasseComplessiva && a.GiorniPerClasse.OrderBy(x => x.Key).SequenceEqual(b.GiorniPerClasse.OrderBy(x => x.Key)), "same months, gaps, classes");
            Must(a.PercentualePerOraDelGiorno.SequenceEqual(b.PercentualePerOraDelGiorno), "same hours of the day");
        });

        // ---- phase G (RR-27): the fingerprint of the configuration, library and text of the page ----
        check("CONTRACT v0.4.43.3 PRE-L1 l'impronta della configurazione (testo del programma; la prova vera e' tools/test_precondizione_v04433.py): SHA-256 del testo, primi 32 caratteri esadecimali minuscoli, «vuota» senza file; controllata sotto lo stesso blocco della scrittura, dopo il controllo del file non valido; le scritture senza intestazione non cambiano", () =>
        {
            string viva = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "ConfigurazioneViva.cs")), rotte = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "RotteConfigurazione.cs"));
            Must(viva.Contains("text is null?\"vuota\":Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant()"), "fingerprint definition");
            Must(viva.Contains("if(impronta is not null&&!string.Equals(impronta,ImprontaDi(oldText),StringComparison.Ordinal))return EsitoModifica.ConflittoDiConfigurazione"), "the check is skipped without header and is exact");
            Must(rotte.Contains("IntestazioneImpronta=\"X-Impronta-Configurazione\"") && rotte.Contains("conflitto=true") && rotte.Contains("impronta_attuale"), "header and conflict answer");
            Must(System.Text.RegularExpressions.Regex.Matches(rotte, "impronta:Impronta\\(ctx\\)|,Impronta\\(ctx\\)\\)").Count == 4, "four writes take the header");
        });

        check("CONTRACT v0.4.43.3 PRE-L2 (H-8) la configurazione e l'impronta che una scrittura restituisce sono prese DENTRO la sezione critica della scrittura (EsitoModifica.Dopo), nel successo e nel conflitto; le rotte non rileggono l'impronta fuori dal blocco (testo del programma; la prova sul programma e' in tools/test_precondizione_v04433.py)", () =>
        {
            string rotte = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "RotteConfigurazione.cs")), viva2 = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Impostazioni", "ConfigurazioneViva.cs"));
            Must(viva2.Contains("EsitoModifica.Ok with{Dopo=new FotografiaConfigurazione(cfg,ImprontaDi(text))}") && viva2.Contains("ConflittoDiConfigurazione with{Dopo=new FotografiaConfigurazione(current,ImprontaDi(oldText))}"), "both answers are photographed inside Modifica");
            Must(System.Text.RegularExpressions.Regex.Matches(rotte, "impronta=ImprontaDopo\\(e,viva\\)").Count == 4, "the four write answers use the photograph");
            Must(!rotte.Contains("impronta=viva.ImprontaConfigurazione()}") && !rotte.Contains("impronta_attuale=viva.ImprontaConfigurazione()"), "no write answer reads the fingerprint outside the lock");
        });

        check("CONTRACT v0.4.43.3 UX-T1 la pagina delle impostazioni (testo): macchina a stati, numero di sequenza e AbortController delle letture, limite di 15 secondi, impronta, conflitto, beforeunload e nessuna perdita silenziosa", () =>
        {
            string js = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", "impostazioni.js"));
            foreach (var s in new[] { "INITIAL_LOADING", "'READY'", "'DIRTY'", "'SAVING'", "'SAVED'", "'ERROR'", "'CONFLICT'", "seqLettura", "new AbortController()", "TEMPO_MAX_MS = 15000", "X-Impronta-Configurazione", "beforeunload", "impronta_attuale", "Salva lo stesso, sovrascrivendo", "NON è salvato", "scartate" })
                Must(js.Contains(s, StringComparison.Ordinal), "the page has «" + s + "»");
            Must(System.Text.RegularExpressions.Regex.Matches(js, "TEMPO_MAX_MS = ").Count == 1, "the time limit is written in one place");
            string html = File.ReadAllText(Path.Combine(root, "src", "SwissFm.Collector", "Presentazione", "Pagina", "index.html"));
            Must(html.Contains("id=\"avviso-modifiche\""), "the warning of the unsaved changes when the view is left");
        });
    }
}
