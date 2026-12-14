namespace SwissFm.Collector;

/// <summary>
/// v0.4.43.1 (design 26.1, phase C) · Small helpers on <see cref="TimeProvider"/>: the whole Collector reads the clock ONLY through a TimeProvider that the program (the composition root) hands down;
/// production gives <see cref="TimeProvider.System"/>, the contract checks give a fixed or advancing one in the same process. There is deliberately NO switch that changes the clock of a running program
/// (no environment variable, no option): see design 26.1 for why.
/// </summary>
public static class TempoEstensioni
{
    /// <summary>The instant, UTC, as a DateTime of kind Utc.</summary>
    public static DateTime Utc(this TimeProvider time)=>time.GetUtcNow().UtcDateTime;
    /// <summary>The instant cut to the second (the resolution of a report snapshot).</summary>
    public static DateTime UtcAlSecondo(this TimeProvider time)
    {
        var n=time.Utc();
        return new DateTime(n.Ticks-n.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
    }
}

/// <summary>
/// v0.4.43.1 (design 26.1) · A FIXED clock for whole-program tests of the report command. It exists only behind the explicit command-line flag «--prova-orologio &lt;aaaa-mm-ggThh:mm:ssZ&gt;», which is
/// accepted ONLY together with «--rapporto» (never by the program that serves the page and collects the readings), only for an instant that is not in the future, prints a warning on the screen and is
/// written in every file of the report (the identity line and «istantanea.json»: «orologio_di_prova»). There is no environment variable that can switch it on.
/// </summary>
public sealed class OrologioDiProva(DateTime instant):TimeProvider
{
    public override DateTimeOffset GetUtcNow()=>new(DateTime.SpecifyKind(instant,DateTimeKind.Utc));
}
