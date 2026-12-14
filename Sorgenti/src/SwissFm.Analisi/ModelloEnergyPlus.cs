using System.Globalization;
using System.Text.RegularExpressions;

namespace SwissFm.Analisi;

/// <summary>
/// v0.4.40 (design 22.2) · The hourly CSV of EnergyPlus / OpenStudio read as a model of a typical year. Pure functions: the file itself is read by the Collector.
/// Rules (the same as our standalone verification page): the time column is called «Date/Time»; the date has NO year («01/21  14:00:00») and tells the END of the
/// interval, so it is moved back one hour to its start («24:00:00» is the midnight that closes the day: hour 23 of the same day); the unit is written in the name of
/// the column («Electricity:Facility [J](Hourly)») and the values are converted to kWh. The year never counts: typical year, as for CityEnergyAnalyst.
/// </summary>
public static class ModelloEnergyPlus
{
    public const string ColonnaTempo = "Date/Time";
    public const string Formato = "ENERGYPLUS";
    public const string FormatoCea = "CEA";
    private static readonly Regex Unit = new(@"\[\s*(J|kJ|MJ|GJ|Wh|kWh|MWh)\s*\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex NoYear = new(@"^(\d{1,2})/(\d{1,2})\s+(\d{1,2}):(\d{2})(?::(\d{2}))?$", RegexOptions.CultureInvariant);
    private static readonly string[] WithYear = { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm" };

    /// <summary>True when the header of the file has the time column of EnergyPlus (any capitals).</summary>
    public static bool Riconosce(IEnumerable<string> intestazione) => intestazione.Any(c => (c ?? "").Trim().Equals(ColonnaTempo, StringComparison.OrdinalIgnoreCase));

    /// <summary>The unit written in the name of a column and the factor that brings its values to kWh; null when no known unit is written there (nothing is guessed).</summary>
    public static (string Unita, decimal Fattore)? Unita(string? colonna)
    {
        var m = Unit.Match(colonna ?? "");
        if (!m.Success) return null;
        return m.Groups[1].Value.ToLowerInvariant() switch
        {
            "j" => ("J", 1m / 3600000m),
            "kj" => ("kJ", 1m / 3600m),
            "mj" => ("MJ", 1m / 3.6m),
            "gj" => ("GJ", 1000m / 3.6m),
            "wh" => ("Wh", 0.001m),
            "kwh" => ("kWh", 1m),
            _ => ("MWh", 1000m)
        };
    }

    /// <summary>The name of a column without what follows the square bracket: «Electricity:Facility [J](Hourly)» → «Electricity:Facility».</summary>
    public static string NomeSenzaUnita(string? colonna)
    {
        string s = colonna ?? "";
        int i = s.IndexOf('[');
        return (i < 0 ? s : s[..i]).Trim();
    }

    /// <summary>The column asked in the configuration is the whole name of the column, or its name without the unit; capitals do not matter.</summary>
    public static bool StessaColonna(string? intestazione, string? chiesta)
    {
        string h = (intestazione ?? "").Trim(), c = (chiesta ?? "").Trim();
        if (c.Length == 0) return false;
        return h.Equals(c, StringComparison.OrdinalIgnoreCase) || NomeSenzaUnita(h).Equals(c, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The START of the hour whose END is written in «testo»: month, day and hour (0…23) of the typical year; null when the text is not a whole hour in one of the accepted
    /// forms. Without a year: «mm/gg  hh:mm[:ss]» with the hour from 0 to 24. With a year (it is ignored): «aaaa-mm-gg hh:mm[:ss]», «gg.mm.aaaa hh:mm[:ss]».
    /// </summary>
    public static (int Mese, int Giorno, int Ora)? InizioIntervallo(string? testo)
    {
        string s = (testo ?? "").Trim();
        var m = NoYear.Match(s);
        DateTime end;
        if (m.Success)
        {
            int mo = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), d = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            int h = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), mi = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            int se = m.Groups[5].Success ? int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) : 0;
            if (mo is < 1 or > 12 || d < 1 || h > 24 || mi != 0 || se != 0) return null;
            // a year that is not a leap year carries the day: 29 February does not exist in the typical year
            if (d > DateTime.DaysInMonth(2001, mo)) return null;
            end = new DateTime(2001, mo, d, 0, 0, 0, DateTimeKind.Utc).AddHours(h);
        }
        else
        {
            if (!DateTime.TryParseExact(s, WithYear, CultureInfo.InvariantCulture, DateTimeStyles.None, out end) || end.Minute != 0 || end.Second != 0) return null;
        }
        var start = end.AddHours(-1);
        return (start.Month, start.Day, start.Hour);
    }

    /// <summary>A value of the file brought to kWh (six decimals, rounded away from zero); null when the text is not a number.</summary>
    public static decimal? Kwh(string? testo, decimal fattore)
    {
        if (!decimal.TryParse((testo ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return null;
        try { return Math.Round(x * fattore, 6, MidpointRounding.AwayFromZero); }
        catch (OverflowException) { return null; }
    }

    /// <summary>
    /// The rows of the file (text of the time column, text of the value column) as rows for <see cref="ModelloOrario.Costruisci"/>: the date is the START of the hour, in a
    /// leap year so that a 29 February can be written (the model leaves it out), the value is in kWh. A row that cannot be read stays unreadable (empty date): it is counted there.
    /// </summary>
    public static List<(string Data, string Valore)> Righe(IEnumerable<(string Data, string Valore)> righe, decimal fattore)
    {
        var list = new List<(string, string)>();
        foreach (var (date, value) in righe)
        {
            var start = InizioIntervallo(date);
            var kwh = Kwh(value, fattore);
            if (start is null || kwh is null) { list.Add(("", "")); continue; }
            list.Add(("2000-" + start.Value.Mese.ToString("00", CultureInfo.InvariantCulture) + "-" + start.Value.Giorno.ToString("00", CultureInfo.InvariantCulture) + " "
                + start.Value.Ora.ToString("00", CultureInfo.InvariantCulture) + ":00:00", kwh.Value.ToString(CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>The sentence that declares the format in every result.</summary>
    public static string Frase(string formato, string? unita) => formato == Formato
        ? "Modello nel formato di EnergyPlus: colonna in " + (unita ?? "kWh") + " portata a kWh, ora di fine intervallo riportata all'inizio, anno tipo."
        : "Modello nel formato di CityEnergyAnalyst.";
}
