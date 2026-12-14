namespace SwissFm.Analisi;

// v0.4.32 · The fixed numbers of the methods. A change of any of them is a NEW version of the method (design, rule 3), never a silent edit.
public static class Regole
{
    public const string MetodoCopertura = "copertura v1";
    public const string MetodoSuperamenti = "superamenti v1";
    // v0.4.33 · methods of the second and third family (excluded readings, side-by-side comparison, comparison with the model)
    public const string MetodoEscluse = "escluse v1";
    public const string MetodoRaffronto = "raffronto v1";
    public const string MetodoConfronto = "confronto v1";
    // v0.4.39 (design, section 21) · the methods of the six additions: counters, totals per day and month, freshness, events and silence, chart reduction
    public const string MetodoContatore = "contatore v1";
    public const string MetodoTotali = "totali v1";
    public const string MetodoMinMediaMax = "min-media-max v1";
    public const string MetodoFreschezza = "freschezza v1";
    public const string MetodoEventi = "superamenti v2";
    public const string MetodoSilenzio = "silenzio v1";
    public const string MetodoRiduzione = "riduzione v1";
    /// <summary>v0.4.39 (21.5) · The pause between two events of a threshold: from 0 (every episode is an event) to this many minutes.</summary>
    public const int PausaMassimaMinuti = 1440;
    /// <summary>v0.4.39 (21.5) · «silenzio_minuti» of a sensor: from 1 to this many minutes (7 days), and at least 2·T.</summary>
    public const int SilenzioMassimoMinuti = 10080;
    /// <summary>v0.4.39 (21.6) · The most points the chart of the page asks for.</summary>
    public const int PuntiGrafico = 500;
    /// <summary>v0.4.39 · Lists of events, silences and increments that are not counted hold at most this many rows (the number of all of them is always given).</summary>
    public const int MaxRigheElenco = 200;
    /// <summary>A model file must hold one typical year: this many valid hours (month-day-hour keys, 29 February left out). Fewer: refused.</summary>
    public const int OreAnnoTipo = 8760;
    /// <summary>A model is compared only if at least this share of the hours of the period could be measured (same 50 % rule as the coverage).</summary>
    public const int OreMinimePct = 50;
    /// <summary>The declared limits of the comparison with the model (design, section 13): shown on screen, in the API and in the report, always.</summary>
    public static readonly IReadOnlyList<string> LimitiConfronto = new[]
    {
        "Il modello è un anno tipo con il suo clima, non il clima reale di quei giorni: lo scarto di un'ora o di un giorno dice poco, quello di settimane e mesi di più.",
        "Il modello non conosce guasti, ferie e occupazione reale.",
        "Lo scarto non è un errore del sensore né del modello: è una differenza da spiegare.",
        "Non provato con un file prodotto da CEA: solo con file costruiti nel formato documentato."
    };
    /// <summary>v0.4.34 (design 15.1) · The window after a (re)connection in which a reading without the clock of the sensor has an uncertain time (declared, fixed).</summary>
    public const int FinestraOraIncertaSecondi = 30;
    /// <summary>
    /// v0.4.34 (design 15.1) · True when a reading has the instant of ARRIVAL (no usable clock of the sensor) and arrived at most
    /// <see cref="FinestraOraIncertaSecondi"/> seconds after the connection to the broker (null: never connected, so no backlog): it may be a backlog delivered all at once.
    /// A reading that arrives before the connection instant (clock skew) or later than the window is not uncertain. The instants are those of the Acquisizione.
    /// </summary>
    public static bool OraIncerta(DateTime? collegatoUtc, DateTime ricevutoUtc, bool oraDelSensore)
    {
        if (oraDelSensore || collegatoUtc is not DateTime c) return false;
        double s = (ricevutoUtc - c).TotalSeconds;
        return s >= 0 && s <= FinestraOraIncertaSecondi;
    }
    /// <summary>Below this coverage of the period a result is "not computable": no total, never a zero (design, rule 2).</summary>
    public const int CoperturaMinimaPct = 50;
    /// <summary>A reading covers the 2·T that follow it (declared, fixed tolerance).</summary>
    public const int FattoreTolleranza = 2;
    /// <summary>From this coverage on the class is "buona".</summary>
    public const int CoperturaBuonaPct = 95;
    public const int MaxBuchiRestituiti = 20;
    public const int IntervalloMinimoSecondi = 10;
    public const int IntervalloMassimoSecondi = 86400;
    public const int IntervalloPredefinitoSecondi = 300;
    public const int DurataMinimaMassimaMinuti = 1440;
    public const int DurataMinimaPredefinitaMinuti = 10;

    /// <summary>Stable names of the classes for the HTTP interface and the reports.</summary>
    public static string NomeClasse(ClasseCopertura c)=>c switch
    {
        ClasseCopertura.Buona=>"BUONA",
        ClasseCopertura.ConBuchi=>"CON_BUCHI",
        _=>"INSUFFICIENTE"
    };

    internal static long Secondi(DateTime from,DateTime to)=>(to.Ticks-from.Ticks)/TimeSpan.TicksPerSecond;
    internal static DateTime Utc(DateTime t)=>DateTime.SpecifyKind(t,DateTimeKind.Utc);
    internal static void ControllaIntervallo(int t)
    {
        if(t<IntervalloMinimoSecondi||t>IntervalloMassimoSecondi)
            throw new ArgumentOutOfRangeException(nameof(t),"The expected interval must be from "+IntervalloMinimoSecondi+" to "+IntervalloMassimoSecondi+" seconds.");
    }
}

public enum ClasseCopertura { Buona, ConBuchi, Insufficiente }
public enum Confronto { Sopra, Sotto }

/// <summary>The readings that are not certain: counted and shown, never part of a calculation.</summary>
public readonly record struct LettureEscluse(long DaVerificare,long Rifiutate)
{
    public long Totale=>DaVerificare+Rifiutate;
}

/// <summary>
/// v0.4.34 · Where the instant of a reading comes from (design, section 15.1): the clock of the sensor, the instant of arrival at the collector,
/// or not recorded (a reading written before v0.4.34: the source is never rebuilt).
/// </summary>
public enum OraFonte { NonRegistrata = 0, Sensore = 1, Arrivo = 2 }

/// <summary>v0.4.34 · How many of the readings of a basis have the instant of arrival (not the clock of the sensor), and how many have an unrecorded source.</summary>
public readonly record struct ConteggioOra(long Arrivo, long NonRegistrata);

/// <summary>The basis written next to every result: period, valid readings, coverage, method (design, rule 1). v0.4.34: plus the readings that have the instant of arrival (15.1).</summary>
public sealed record Base(DateTime DaUtc,DateTime AUtc,long LettureValide,decimal? CoperturaPct,string Metodo,ConteggioOra Ora=default);

// ---------------- v0.4.33 ----------------

/// <summary>The three families of results, never mixed (design, section 9). The name is written in every result of the HTTP interface.</summary>
public static class Famiglie
{
    public const string DatiCerti = "DATI_CERTI";
    public const string Raffronto = "RAFFRONTO";
    public const string Escluse = "ESCLUSE";
}

/// <summary>Why a reading was not accepted as valid (decided at arrival, design section 10). «NonRegistrato» = a reading written before v0.4.33: the reason is not rebuilt.</summary>
public static class MotiviEsclusione
{
    public const string ValoreImpossibile = "VALORE_IMPOSSIBILE";
    public const string IndiceNegativo = "INDICE_NEGATIVO";
    public const string IndiceInCalo = "INDICE_IN_CALO";
    public const string IndiceFuoriOrdine = "INDICE_FUORI_ORDINE";
    public const string NonRegistrato = "MOTIVO_NON_REGISTRATO";
    /// <summary>
    /// v0.4.34 (design 15.1) · A reading without the clock of the sensor that arrived within <see cref="Regole.FinestraOraIncertaSecondi"/> of a (re)connection to the broker:
    /// it may be a backlog delivered all at once. SUSPECT, never valid. It is NOT in <see cref="Tutti"/> (the fixed list of the v0.4.33 contract): when it
    /// occurs it is added after the fixed ones, like any other reason. The rule is <see cref="Regole.OraIncerta"/>.
    /// </summary>
    public const string OraIncerta = "ORA_INCERTA";
    /// <summary>
    /// v0.4.39 (design 21.1, 21.2) · Reasons of an INCREMENT of a counter (the difference of two readings), not of a reading: same register, one vocabulary, but never in
    /// <see cref="Tutti"/> (the reasons of the readings, «escluse v1», do not change). «Fuori limite»: the hourly rate is outside the physical limits of the sensor.
    /// «Dopo calo»: between the two valid readings the counter went down. «A cavallo»: the increment spans a hole AND the border of the period: reported apart, never spread or dropped.
    /// A decrease between two readings of the series uses the existing <see cref="IndiceInCalo"/>.
    /// </summary>
    public const string IncrementoFuoriLimite = "INCREMENTO_FUORI_LIMITE";
    public const string IncrementoDopoCalo = "INCREMENTO_DOPO_CALO";
    public const string IncrementoACavallo = "INCREMENTO_A_CAVALLO";
    /// <summary>v0.4.39 · The reasons of an increment that is not counted, in a fixed order (for the counts of the answers and of the report).</summary>
    public static readonly IReadOnlyList<string> DegliAumenti = new[] { IncrementoFuoriLimite, IncrementoDopoCalo, IndiceInCalo, IncrementoACavallo };
    /// <summary>Fixed order, used for every list of counts.</summary>
    public static readonly IReadOnlyList<string> Tutti = new[] { ValoreImpossibile, IndiceNegativo, IndiceInCalo, IndiceFuoriOrdine, NonRegistrato };
}

/// <summary>Why a message did not become a reading (the register of discards, design section 10).</summary>
public static class MotiviScarto
{
    public const string Illeggibile = "ILLEGGIBILE";
    public const string Doppione = "DOPPIONE";
    public const string TroppoVicina = "TROPPO_VICINA";
    public const string Ripetuta = "RIPETUTA";
    public const string IndirizzoSconosciuto = "INDIRIZZO_SCONOSCIUTO";
    public static readonly IReadOnlyList<string> Tutti = new[] { Illeggibile, Doppione, TroppoVicina, Ripetuta, IndirizzoSconosciuto };
}

public enum QualitaLettura { Valida, DaVerificare, Rifiutata }

/// <summary>One reading of any quality. «Motivo» is empty or null for a valid one and for an excluded one written before v0.4.33.</summary>
public readonly record struct Lettura(DateTime Utc,long Milli,QualitaLettura Qualita,string? Motivo = null,OraFonte Fonte = OraFonte.NonRegistrata);

/// <summary>Small helpers shared by the v0.4.33 rules (the input is never modified: copies are made).</summary>
internal static class Utilita
{
    /// <summary>A sorted copy, one reading per instant (the first wins: a sensor has one reading per instant in the archive).</summary>
    public static Lettura[] Prepara(IReadOnlyList<Lettura> letture)
    {
        var copy = new Lettura[letture.Count];
        for (int i = 0; i < copy.Length; i++) copy[i] = letture[i];
        var sorted = copy.OrderBy(x => x.Utc).ToArray();   // stable
        var list = new List<Lettura>(sorted.Length);
        foreach (var r in sorted) if (list.Count == 0 || list[^1].Utc != r.Utc) list.Add(r);
        return list.ToArray();
    }
    public static (DateTime Utc, long Milli)[] SoloValide(Lettura[] sorted)
        => sorted.Where(r => r.Qualita == QualitaLettura.Valida).Select(r => (r.Utc, r.Milli)).ToArray();
    public static (DateTime Utc, long Milli)[] Tutte(Lettura[] sorted) => sorted.Select(r => (r.Utc, r.Milli)).ToArray();

    /// <summary>v0.4.34 · How many of the readings in [from, to) (and of the quality asked, if any) have the instant of arrival / an unrecorded source.</summary>
    public static ConteggioOra ContaOra(Lettura[] sorted, DateTime from, DateTime to, QualitaLettura? solo = null)
    {
        long arrival = 0, unknown = 0;
        foreach (var r in sorted)
        {
            if (r.Utc < from || r.Utc >= to) continue;
            if (solo is QualitaLettura q && r.Qualita != q) continue;
            if (r.Fonte == OraFonte.Arrivo) arrival++; else if (r.Fonte == OraFonte.NonRegistrata) unknown++;
        }
        return new ConteggioOra(arrival, unknown);
    }

    /// <summary>Nearest-rank percentile (declared, deterministic, never interpolated): the value at rank ceil(p·n/100) of the ascending list (1-based, at least 1).</summary>
    public static T PercentileRangoPiuVicino<T>(T[] ascending, int p)
    {
        int n = ascending.Length;
        int rank = (int)(((long)p * n + 99) / 100);
        if (rank < 1) rank = 1;
        if (rank > n) rank = n;
        return ascending[rank - 1];
    }

    public static string NomeGiorno(DateTime localDate) => localDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public static DateTime DaLocale(DateTime utc, TimeZoneInfo fuso) => TimeZoneInfo.ConvertTimeFromUtc(Regole.Utc(utc), fuso);
}
