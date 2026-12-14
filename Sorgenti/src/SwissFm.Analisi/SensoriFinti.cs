using System.Globalization;
using System.Text;

namespace SwissFm.Analisi;

/// <summary>v0.4.40 (design 22.3) · The four invented sensors. v0.4.41 (design 23.5): plus three sub-counters of «Energia» (the main counter).</summary>
public enum TipoFinto { Co2 = 1, Temperatura = 2, Potenza = 3, Energia = 4, EnergiaClima = 5, EnergiaLuci = 6, EnergiaPrese = 7 }

/// <summary>
/// v0.4.40 (design 22.3, rule 1) · «sensori finti v1»: the generator of the invented sensors («sensori di prova»). PURE: every value is a function of the seed, of the origin
/// and of the instant; there is no clock and no random source here, so the same seed and the same instant always give the same number.
/// The profile follows the solar hour (UTC+1 all year). Presence O[h] per hour (table below); between two hours it is a straight line between the centres of the hours.
/// CO₂ = 420 + 760·o·f + 15·n ppm · temperature = 20.5 + 2.0·o + 0.8·sin(2π·(hour − 9)/24) + 0.1·n °C · power = 3.0 + 12.0·O[h]·f + 0.2·n kW (v3; v1 and v2: 0.4 + 3.2·O[h]·f + 0.05·n) ·
/// counter = 12'000 kWh at the origin plus, for every hour, 3.0 + 12.0·O[h]·f kWh (v3; 0.4 + 3.2·O[h]·f up to v2) (the running hour in proportion to its seconds).
/// The counter transmits at the whole minutes only; the other three at every multiple of five seconds.
/// f = factor of the day (0.90 … 1.10), n = noise (−1 … 1). Deliberate oddities, each at an exact minute of every day, so that the quality views have something to show:
/// the CO₂ passes 1000 ppm in the full hours; at 03:17:00 the counter sends a value 50 kWh lower («da verificare» by the rule of arrival); at 04:42:00 the temperature
/// sends 999 °C («rifiutata»); the power is silent from 02:00:00 to 02:19:59 (a hole).
/// v0.4.41 (design 23.5) · «sensori finti v2»: a small circuit. Three sub-counters of the main counter («Energia»), one reading every five minutes:
/// sub-counter = value at the origin + share × (energy of the main counter since the origin) / 1.05 (shares 0.50 clima, 0.30 luci, 0.20 prese): the main counter is the sum
/// of the three PLUS 5 % (a deliberate rest of 0.05/1.05 = 4.76 % of the main counter). Two more deliberate oddities: (e) from 13:00 to 15:59 solar, every day, the
/// sub-counter «clima» reads 12 % less than its true consumption (the rest of the balance rises); (f) on the EVEN days of the month, from 10:00 to 10:59 solar, the power
/// reads 60 % more (× 1.6), so that day the power and the main counter disagree. The values of the four sensors of v1 are unchanged, except for (f).
/// v0.4.41 (design 23.10, point 11c) · «sensori finti v3»: the same circuit as a small office: base load 3.0 kW, 12.0 kW more at full presence: about 173 kWh a day (72.0 + 12.0 × 8.45 at f = 1)
/// instead of 36.6; the power and the model are scaled the same way. Seed, cadence, the oddities (a)–(f), the shares and the volume of readings do not change.
/// v0.4.42 (design 24.7, correction cycle 1, point 9) · «sensori finti v4»: the same sensors, the same values for the same instant (the formulas do not change), but the past generated at
/// creation is the last 21 DAYS (one reading a minute, five for the sub-counters) instead of the last 24 hours, and the origin of the counters moves back with it (the solar midnight of the
/// day 21 days before): the daily verdict of «Misure contro modello» is computable at once (at least 14 counted days), the monthly one is not (3 months are needed).
/// </summary>
public static class SensoriFinti
{
    public const string Metodo = "sensori finti v4";
    /// <summary>v0.4.42 · The method of v0.4.41 (24 hours of past): an invented archive made with it is rebuilt at start too.</summary>
    public const string MetodoV3 = "sensori finti v3";
    /// <summary>v0.4.41 (design 23.10, point 11c) · The method of the first v0.4.41 (small circuit of 0.4 + 3.2 kWh an hour): an invented archive made with it is rebuilt at start too.</summary>
    public const string MetodoV2 = "sensori finti v2";
    /// <summary>v0.4.41 (23.10) · The load of the invented small office: the base load all day and the load of a full presence, in kW (kWh an hour): 3.0 + 12.0 · O[h] · f.</summary>
    public const decimal CaricoBase = 3.0m, CaricoPresenza = 12.0m, RumorePotenza = 0.2m;
    /// <summary>v0.4.41 · The method of v0.4.40: an invented archive made with it is rebuilt at start (design 23.5).</summary>
    public const string MetodoV1 = "sensori finti v1";
    /// <summary>The reserved prefix of the codes: no real sensor and no real model may use it.</summary>
    public const string Prefisso = "PROVA-";
    public const long SemePredefinito = 4040;
    /// <summary>One live reading every this many seconds; the past is generated once, at creation, at one reading a minute for the last 21 days (v4; the last 24 hours up to v3).</summary>
    public const int PassoSecondi = 5, PassoPassatoSecondi = 60, GiorniPassato = 21, OrePassato = GiorniPassato * 24;
    public const int IntervalloAttesoSecondi = 60;
    public const long ContatoreAllOrigineMilli = 12000000;
    public const string FraseBanner = "DATI INVENTATI: sensori di prova attivi. Le loro letture sono generate dal programma, non sono misure.";
    public const string FraseRapporto = "DATI INVENTATI: sensori di prova, letture generate dal programma. Non sono misure.";

    /// <summary>Presence per solar hour, 0 … 23. Sum 8.45.</summary>
    public static readonly decimal[] Presenza =
    {
        0m, 0m, 0m, 0m, 0m, 0m, 0.05m, 0.30m, 0.70m, 0.90m, 1.00m, 0.95m, 0.50m, 0.85m, 1.00m, 0.90m, 0.70m, 0.40m, 0.15m, 0.05m, 0m, 0m, 0m, 0m
    };

    public static bool Riservato(string? codice) => (codice ?? "").StartsWith(Prefisso, StringComparison.OrdinalIgnoreCase);

    private static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);
    /// <summary>The solar time of an instant: UTC+1 all year.</summary>
    public static DateTime Solare(DateTime utc) => Utc(utc).AddHours(1);

    /// <summary>The origin of the counter for sensors created at «creatiUtc»: the solar midnight of the day <see cref="GiorniPassato"/> days before (v4; the day before up to v3), as a UTC instant.</summary>
    public static DateTime Origine(DateTime creatiUtc) => Utc(Solare(creatiUtc).Date.AddDays(-GiorniPassato).AddHours(-1));

    // SplitMix64: a fixed, published mixing function (whole numbers only: the same on every computer)
    private static ulong Mix(ulong x)
    {
        unchecked
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }
    }
    /// <summary>A number in [0, 1) with six decimals from the seed and two whole numbers.</summary>
    private static decimal Unita(long seme, long a, long b)
    {
        ulong h = unchecked(Mix(Mix(Mix((ulong)seme) ^ (ulong)a) ^ (ulong)b));
        return (decimal)(h % 1000000UL) / 1000000m;
    }

    /// <summary>The noise of one sensor at one instant (whole seconds): −1 … 1 (1 excluded).</summary>
    public static decimal Rumore(long seme, TipoFinto tipo, DateTime utc) => 2m * Unita(seme, (long)tipo, Utc(utc).Ticks / TimeSpan.TicksPerSecond) - 1m;

    /// <summary>The factor of the solar day of an instant: 0.90 … 1.10 (1.10 excluded), four decimals.</summary>
    public static decimal Fattore(long seme, DateTime utc)
        => 0.90m + Math.Round(0.20m * Unita(seme, 0, Solare(utc).Date.Ticks / TimeSpan.TicksPerDay), 4, MidpointRounding.ToZero);

    /// <summary>The presence at an instant: O[h] at the centre of the hour (hh:30), a straight line between two centres.</summary>
    public static decimal PresenzaAl(DateTime utc)
    {
        var s = Solare(utc);
        decimal x = s.Hour + (s.Minute * 60 + s.Second) / 3600m - 0.5m;   // 0 at the centre of hour 0
        if (x < 0) x += 24m;
        int h0 = (int)Math.Floor(x) % 24, h1 = (h0 + 1) % 24;
        decimal part = x - Math.Floor(x);
        return Presenza[h0] + (Presenza[h1] - Presenza[h0]) * part;
    }

    /// <summary>The energy of the whole solar hour that contains the instant: 3.0 + 12.0·O[h]·f kWh (v3; 0.4 + 3.2·O[h]·f up to v2).</summary>
    public static decimal EnergiaOra(long seme, DateTime utc) => CaricoBase + CaricoPresenza * Presenza[Solare(utc).Hour] * Fattore(seme, utc);

    /// <summary>What the invented model expects for a solar hour: 0.9 × (3.0 + 12.0·O[h]) kWh.</summary>
    public static decimal ModelloKwh(int oraSolare) => 0.9m * (CaricoBase + CaricoPresenza * Presenza[oraSolare]);

    private static long Milli(decimal v, int decimali) => (long)(Math.Round(v, decimali, MidpointRounding.AwayFromZero) * 1000m);

    /// <summary>
    /// The value of one sensor at one instant, in thousandths of its unit; null when the sensor is silent (the hole of the power). «origineUtc» is where the counter starts.
    /// </summary>
    public static long? Valore(TipoFinto tipo, long seme, DateTime origineUtc, DateTime utc)
    {
        utc = Utc(utc);
        var s = Solare(utc);
        switch (tipo)
        {
            case TipoFinto.Co2:
                return Milli(420m + 760m * PresenzaAl(utc) * Fattore(seme, utc) + 15m * Rumore(seme, tipo, utc), 0);
            case TipoFinto.Temperatura:
                if (s.Hour == 4 && s.Minute == 42 && s.Second == 0) return 999000;   // oddity (c): an impossible value, rejected at arrival
                double hour = s.Hour + (s.Minute * 60 + s.Second) / 3600.0;
                return Milli(20.5m + 2.0m * PresenzaAl(utc) + 0.8m * (decimal)Math.Round(Math.Sin(2 * Math.PI * (hour - 9) / 24), 6) + 0.1m * Rumore(seme, tipo, utc), 1);
            case TipoFinto.Potenza:
                if (s.Hour == 2 && s.Minute < 20) return null;                       // oddity (d): twenty minutes of silence
                decimal power = Math.Max(0.05m, CaricoBase + CaricoPresenza * Presenza[s.Hour] * Fattore(seme, utc) + RumorePotenza * Rumore(seme, tipo, utc));
                if (PotenzaInDisaccordo(utc)) power *= FattoreDisaccordo;                // v0.4.41 · oddity (f): one hour of disagreement with the main counter, on even days
                return Milli(power, 3);
            case TipoFinto.EnergiaClima:
            case TipoFinto.EnergiaLuci:
            case TipoFinto.EnergiaPrese:
                if (s.Second != 0 || s.Minute % (PassoSottocontatoriSecondi / 60) != 0) return null;   // v0.4.41 · the sub-counters transmit every five minutes
                return Sottocontatore(tipo, seme, origineUtc, utc);
            default:
                if (s.Second != 0) return null;   // the counter transmits once a minute (five-second differences of a thousandth of a kWh would only show the rounding)
                origineUtc = Utc(origineUtc);
                decimal kwh = ContatoreAllOrigineMilli / 1000m;
                if (utc > origineUtc)
                {
                    long hours = (utc.Ticks - origineUtc.Ticks) / TimeSpan.TicksPerHour;
                    kwh += SommaOre(seme, origineUtc, hours, false);   // v0.4.42: the whole hours since the origin (decimal addition is exact: the same sum as adding them one by one)
                    var running = origineUtc.AddHours(hours);
                    kwh += EnergiaOra(seme, running) * ((utc.Ticks - running.Ticks) / TimeSpan.TicksPerSecond) / 3600m;
                }
                long milli = Milli(kwh, 3);
                if (s.Hour == 3 && s.Minute == 17 && s.Second == 0) milli -= 50000;   // oddity (b): the index goes back once («da verificare» by the rule of arrival)
                return milli;
        }
    }

    // ---------------- v0.4.41 (design 23.5) · the small circuit: three sub-counters, the 12 % window, the hour of disagreement ----------------
    /// <summary>The sub-counters transmit once every this many seconds (their expected interval).</summary>
    public const int PassoSottocontatoriSecondi = 300;
    /// <summary>The main counter is the sum of the three sub-counters plus 5 %: sub-counters = main / 1.05.</summary>
    public const decimal DivisoreResto = 1.05m;
    /// <summary>Oddity (e): the solar hours (first included, last included) in which «clima» reads less, and the factor of its increments in those hours.</summary>
    public const int FinestraClimaDaOra = 13, FinestraClimaAOra = 15;
    public const decimal FattoreClimaInFinestra = 0.88m;
    /// <summary>Oddity (f): the solar hour of the even days of the month in which the power reads more, and by how much.</summary>
    public const int OraDisaccordo = 10;
    public const decimal FattoreDisaccordo = 1.6m;

    /// <summary>The share of the sub-counters' energy and the value at the origin (thousandths of kWh) of one sub-counter.</summary>
    public static (decimal Quota, long OrigineMilli) Sotto(TipoFinto tipo) => tipo switch
    {
        TipoFinto.EnergiaClima => (0.50m, 5000000),
        TipoFinto.EnergiaLuci => (0.30m, 3000000),
        TipoFinto.EnergiaPrese => (0.20m, 2000000),
        _ => throw new ArgumentOutOfRangeException(nameof(tipo))
    };
    /// <summary>True in the hour of disagreement of the power: solar hour 10 of an even day of the month.</summary>
    public static bool PotenzaInDisaccordo(DateTime utc) { var s = Solare(utc); return s.Hour == OraDisaccordo && s.Day % 2 == 0; }
    /// <summary>True in the window in which the sub-counter «clima» under-reads: solar hours 13, 14 and 15 of every day.</summary>
    public static bool ClimaInFinestra(DateTime utc) { int h = Solare(utc).Hour; return h >= FinestraClimaDaOra && h <= FinestraClimaAOra; }

    /// <summary>
    /// The index of a sub-counter at an instant (thousandths of kWh): origin + share × energy of the main counter since the origin / 1.05; for «clima» the energy of the
    /// hours of its window counts 0.88 times. The energy of the main counter is the one of <see cref="Valore"/> (same hours, same factor), without its oddity (b).
    /// </summary>
    public static long Sottocontatore(TipoFinto tipo, long seme, DateTime origineUtc, DateTime utc)
    {
        var (share, start) = Sotto(tipo);
        utc = Utc(utc); origineUtc = Utc(origineUtc);
        decimal kwh = 0m;
        if (utc > origineUtc)
        {
            long hours = (utc.Ticks - origineUtc.Ticks) / TimeSpan.TicksPerHour;
            bool clima = tipo == TipoFinto.EnergiaClima;
            kwh += SommaOre(seme, origineUtc, hours, clima);   // v0.4.42: the whole hours before the running one (same sum, exact decimals)
            var running = origineUtc.AddHours(hours);
            decimal e = EnergiaOra(seme, running) * ((utc.Ticks - running.Ticks) / TimeSpan.TicksPerSecond) / 3600m;   // the running hour, in proportion to its seconds
            if (clima && ClimaInFinestra(running)) e *= FattoreClimaInFinestra;
            kwh += e;
        }
        return start + Milli(share * kwh / DivisoreResto, 3);
    }

    // v0.4.42 (point 9) · Prefix sums of the energy of the whole hours since an origin, so that a reading does not loop over every hour since the origin (21 days of past at creation would be
    // quadratic). Decimal addition is exact for these numbers (at most six decimals, a few thousand kWh), so a prefix sum is EXACTLY the sum of the hours added one by one: no value changes.
    private static readonly object cacheGate = new();
    private static long cacheSeme; private static DateTime cacheOrigine; private static decimal[] cachePiena = new decimal[1], cacheClima = new decimal[1];
    /// <summary>The energy of the first «ore» whole hours since «origineUtc» (kWh): every hour 3.0 + 12.0·O[h]·f; with «clima» the hours of its window count 0.88 times.</summary>
    private static decimal SommaOre(long seme, DateTime origineUtc, long ore, bool clima)
    {
        lock (cacheGate)
        {
            if (cacheSeme != seme || cacheOrigine != origineUtc || cachePiena.Length == 0) { cacheSeme = seme; cacheOrigine = origineUtc; cachePiena = new decimal[1]; cacheClima = new decimal[1]; }
            if (cachePiena.Length <= ore)
            {
                int old = cachePiena.Length; int size = (int)Math.Max(ore + 1, old * 2L);
                Array.Resize(ref cachePiena, size); Array.Resize(ref cacheClima, size);
                for (int i = old; i < size; i++)
                {
                    var hour = origineUtc.AddHours(i - 1);   // entry i is the sum of hours 0 … i − 1
                    decimal e = EnergiaOra(seme, hour);
                    cachePiena[i] = cachePiena[i - 1] + e;
                    cacheClima[i] = cacheClima[i - 1] + (ClimaInFinestra(hour) ? e * FattoreClimaInFinestra : e);
                }
            }
            return clima ? cacheClima[ore] : cachePiena[ore];
        }
    }

    /// <summary>The instants of the past generated at creation: one a minute (whole minutes) for the 21 days before «creatiUtc» (24 hours up to v3), the oldest first; «creatiUtc» itself is not in it.</summary>
    public static IEnumerable<DateTime> IstantiPassato(DateTime creatiUtc)
    {
        creatiUtc = Utc(creatiUtc);
        long step = PassoPassatoSecondi * TimeSpan.TicksPerSecond;
        long last = (creatiUtc.Ticks - 1) / step * step;
        long first = creatiUtc.AddHours(-OrePassato).Ticks;
        first = (first + step - 1) / step * step;
        for (long t = first; t <= last; t += step) yield return new DateTime(t, DateTimeKind.Utc);
    }

    /// <summary>The live instants after «dopoUtc» up to «finoUtc» (included): the multiples of five seconds, never more than «massimo» (the newest; the older ones stay a hole).</summary>
    public static IReadOnlyList<DateTime> IstantiVivi(DateTime dopoUtc, DateTime finoUtc, int massimo)
    {
        long step = PassoSecondi * TimeSpan.TicksPerSecond;
        long first = Utc(dopoUtc).Ticks / step * step + step, last = Utc(finoUtc).Ticks / step * step;
        var list = new List<DateTime>();
        if (last < first) return list;
        if ((last - first) / step + 1 > massimo) first = last - (massimo - 1) * step;
        for (long t = first; t <= last; t += step) list.Add(new DateTime(t, DateTimeKind.Utc));
        return list;
    }

    public const string ColonnaModello = "Electricity:Facility [J](Hourly)";

    /// <summary>
    /// The invented model file, in the format of EnergyPlus: header «Date/Time,Electricity:Facility [J](Hourly)» and 8'760 rows « mm/gg  hh:00:00,joule» (the hour is the END of
    /// the interval, 01 … 24), the same day profile every day: 0.9 × (3.0 + 12.0·O[h]) kWh written in joule (v3). Lines end with LF.
    /// </summary>
    public static string FileModello()
    {
        var sb = new StringBuilder(8760 * 30);
        sb.Append(ModelloEnergyPlus.ColonnaTempo).Append(',').Append(ColonnaModello).Append('\n');
        for (var d = new DateTime(2001, 1, 1); d.Year == 2001; d = d.AddDays(1))
            for (int h = 0; h < 24; h++)
                sb.Append(' ').Append(d.ToString("MM'/'dd", CultureInfo.InvariantCulture)).Append("  ").Append((h + 1).ToString("00", CultureInfo.InvariantCulture)).Append(":00:00,")
                    .Append(((long)(ModelloKwh(h) * 3600000m)).ToString(CultureInfo.InvariantCulture)).Append('\n');
        return sb.ToString();
    }
}
