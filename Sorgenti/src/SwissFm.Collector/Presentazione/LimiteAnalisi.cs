namespace SwissFm.Collector.Presentazione;

/// <summary>
/// v0.4.34 (design 15.3; minacce M3, aspnet 1) · A limit on the heavy analyses: ONE runs at a time, at most <see cref="MaxInAttesa"/> others wait, the next ones are refused
/// at once (the route answers 503 with a sentence and «Retry-After»). A request that is abandoned while it waits leaves the queue. Declared limits, shown in the documentation.
/// </summary>
public sealed class LimiteAnalisi
{
    public const int InEsecuzione=1;
    public const int MaxInAttesa=8;
    /// <summary>Seconds written in «Retry-After» when a request is refused.</summary>
    public const int SecondiRiprova=5;
    private readonly SemaphoreSlim sem=new(InEsecuzione,InEsecuzione);
    private int waiting;
    public int InAttesa=>Volatile.Read(ref waiting);

    /// <summary>True: the analysis may run now (and <see cref="Esci"/> must be called when it ends). False: too many are waiting. Throws OperationCanceledException if the request is abandoned while waiting.</summary>
    public async Task<bool> Entra(CancellationToken ct)
    {
        if(sem.Wait(0))return true;
        if(Interlocked.Increment(ref waiting)>MaxInAttesa){Interlocked.Decrement(ref waiting);return false;}
        try{await sem.WaitAsync(ct);return true;}
        finally{Interlocked.Decrement(ref waiting);}
    }
    public void Esci()=>sem.Release();
}
