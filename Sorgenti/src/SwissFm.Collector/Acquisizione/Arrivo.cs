using SwissFm.Analisi;
using SwissFm.Application;
using SwissFm.Collector.ArchivioDati;

namespace SwissFm.Collector.Acquisizione;

/// <summary>
/// v0.4.33 · The rule of arrival for the quality of a reading AND its reason (design, section 10: the reason is a fact of the arrival, decided here, when the
/// reading is written). The quality is never decided here: it is <see cref="LiveTelemetryService.Quality"/> itself. The reason is found by asking
/// that same function again with part of the data removed, so no threshold is copied and the two cannot drift apart
/// (a check in ContractChecks tries a grid of cases: reason present if and only if the quality is not VALID).
/// </summary>
public static class Arrivo
{
    public const string ValoreImpossibile = "VALORE_IMPOSSIBILE";
    public const string IndiceNegativo = "INDICE_NEGATIVO";
    public const string IndiceInCalo = "INDICE_IN_CALO";
    public const string IndiceFuoriOrdine = "INDICE_FUORI_ORDINE";

    /// <summary>The reason of v0.4.34 (design 15.1): no clock of the sensor, arrived right after a (re)connection. Name in the library, so the page and the report know it.</summary>
    public const string OraIncerta = MotiviEsclusione.OraIncerta;

    /// <summary>
    /// v0.4.34 (design 15.1, aspnet 4) · <see cref="Decidi"/> plus the uncertain time: a reading that would be VALID but has the instant of ARRIVAL and arrived within
    /// <see cref="Regole.FinestraOraIncertaSecondi"/> seconds of a (re)connection to the broker is SUSPECT with reason ORA_INCERTA (it may be a backlog delivered at once).
    /// A reading that is already not valid keeps its own reason. The connection instant is the one the Acquisizione knows (passed in «ora»).
    /// </summary>
    public static (string Qualita, string Motivo) DecidiConOra(string unit, string kind, long valueMilli, long? previousValidMilli, long? nextValidMilli, ProvenienzaOra ora)
    {
        var (quality, reason) = Decidi(unit, kind, valueMilli, previousValidMilli, nextValidMilli);
        if (quality == "VALID" && Regole.OraIncerta(ora.CollegatoUtc, ora.RicevutoUtc, ora.DelSensore)) return ("SUSPECT", OraIncerta);
        return (quality, reason);
    }

    /// <summary>The quality and the reason (empty for a valid reading). Same order of tests as <see cref="LiveTelemetryService.Quality"/>.</summary>
    public static (string Qualita, string Motivo) Decidi(string unit, string kind, long valueMilli, long? previousValidMilli, long? nextValidMilli = null)
    {
        string quality = LiveTelemetryService.Quality(unit, kind, valueMilli, previousValidMilli, nextValidMilli);
        if (quality == "VALID") return (quality, "");
        // Only the value itself (no neighbours): REJECTED as an INSTANT reading means an impossible value for the unit.
        if (LiveTelemetryService.Quality(unit, "INSTANT", valueMilli, null) != "VALID") return (quality, ValoreImpossibile);
        // Value acceptable for the unit but the quality is not VALID with the real kind and no neighbours: a negative meter index.
        if (LiveTelemetryService.Quality(unit, kind, valueMilli, null, null) != "VALID") return (quality, IndiceNegativo);
        // With the previous valid reading only: lower than it, the index fell; otherwise it is higher than the next one (arrived late).
        if (LiveTelemetryService.Quality(unit, kind, valueMilli, previousValidMilli, null) != "VALID") return (quality, IndiceInCalo);
        return (quality, IndiceFuoriOrdine);
    }
}
