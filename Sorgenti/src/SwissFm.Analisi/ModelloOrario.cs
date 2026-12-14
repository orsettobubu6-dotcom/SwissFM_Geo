using System.Globalization;

namespace SwissFm.Analisi;

/// <summary>
/// v0.4.33 · An hourly model of a typical year (design, section 13): 8760 values in kWh, one for every month-day-hour of a year that is not a leap year.
/// The library receives the rows already read from the file (the file itself is read by the Collector); it only checks them and aligns instants to them.
/// Rule of alignment: the instant is moved to the hour of the model («solare» = UTC+1 all year, no time zone needed; «legale» = Swiss time with the
/// summer hour, from the time zone handed in) and its month, day and hour pick the row, whatever the year; 29 February uses 28 February.
/// In the autumn hour that repeats, both real hours meet the same row of the model; the spring hour that does not exist is never met.
/// </summary>
public sealed class ModelloOrario
{
    private static readonly int[] DaysBefore = { 0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334 };
    private static readonly string[] Formats =
    {
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm",
        "dd.MM.yyyy HH:mm:ss", "dd.MM.yyyy HH:mm", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm"
    };
    private readonly decimal[] values;

    private ModelloOrario(decimal[] v, bool legale) { values = v; Legale = legale; }

    /// <summary>True: «legale» (Swiss time with the summer hour). False: «solare» (UTC+1 all year).</summary>
    public bool Legale { get; }
    public int Ore => values.Length;

    /// <summary>The key of an hour of the typical year: 0 … 8759 (day of a non-leap year · 24 + hour).</summary>
    public static int Chiave(int month, int day, int hour)
    {
        if (month == 2 && day == 29) day = 28;
        return (DaysBefore[month - 1] + day - 1) * 24 + hour;
    }

    /// <summary>The key for the hour that starts at the UTC instant «oraUtc» (it must be a whole hour).</summary>
    public static int Chiave(DateTime oraUtc, bool legale, TimeZoneInfo? fuso)
    {
        DateTime local;
        if (legale)
        {
            if (fuso is null) throw new ArgumentNullException(nameof(fuso), "The time zone is needed for the hour «legale».");
            local = Utilita.DaLocale(oraUtc, fuso);
        }
        else local = oraUtc.AddHours(1);
        return Chiave(local.Month, local.Day, local.Hour);
    }

    /// <summary>The model value (kWh) for the hour that starts at «oraUtc».</summary>
    public decimal Valore(DateTime oraUtc, TimeZoneInfo? fuso) => values[Chiave(oraUtc, Legale, fuso)];

    /// <summary>
    /// Checks the rows (date text, value text). A row counts only if the date is a whole hour in one of the accepted forms
    /// (aaaa-mm-gg hh:mm[:ss], aaaa-mm-ggThh:mm[:ss], gg.mm.aaaa hh:mm[:ss], gg/mm/aaaa hh:mm[:ss]) and the value is a number with a point, not negative.
    /// Rows of 29 February are left out. Fewer than 8760 distinct valid hours: refused. The same month-day-hour twice: refused (a typical year has each hour once).
    /// </summary>
    public static (ModelloOrario? Modello, string? Motivo, int OreValide, int RigheNonValide) Costruisci(IReadOnlyList<(string Data, string Valore)> righe, bool legale)
    {
        var v = new decimal?[Regole.OreAnnoTipo];
        int valid = 0, bad = 0;
        foreach (var (date, text) in righe)
        {
            if (!DateTime.TryParseExact((date ?? "").Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) || t.Minute != 0 || t.Second != 0)
            { bad++; continue; }
            if (!decimal.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) || x < 0 || x > 1000000000m)
            { bad++; continue; }
            if (t.Month == 2 && t.Day == 29) continue;   // the typical year has no 29 February: the 28th is used for it
            int k = Chiave(t.Month, t.Day, t.Hour);
            if (v[k] is not null)
                return (null, "Il file del modello ripete la stessa ora (" + t.ToString("dd.MM", CultureInfo.InvariantCulture) + " alle " + t.Hour.ToString(CultureInfo.InvariantCulture)
                    + "): un anno tipo ha ogni ora una volta sola.", valid, bad);
            v[k] = x; valid++;
        }
        if (valid < Regole.OreAnnoTipo)
            return (null, "Il file del modello ha solo " + valid.ToString(CultureInfo.InvariantCulture) + " ore valide: ne servono " + Regole.OreAnnoTipo.ToString(CultureInfo.InvariantCulture)
                + " (un anno intero, un'ora per riga)" + (bad > 0 ? "; " + bad.ToString(CultureInfo.InvariantCulture) + (bad == 1 ? " riga non è leggibile" : " righe non sono leggibili") : "") + ".", valid, bad);
        return (new ModelloOrario(v.Select(x => x!.Value).ToArray(), legale), null, valid, bad);
    }

    /// <summary>The 8760 values in the order of <see cref="Chiave(int,int,int)"/> (for tests and reports).</summary>
    public IReadOnlyList<decimal> Valori => values;
}
