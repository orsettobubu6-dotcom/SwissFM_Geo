using System.Text.Json;
using SwissFm.Analisi;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.32 · The analysis library (docs/designs/analisi-telemetria.md, sections 4 and 5): pure rules, tried with fixed instants only
/// (never the clock), plus the two structure checks that keep the library free of packages, other projects, SQLite, network and clock.
/// </summary>
static class V0432Checks1
{
    private static DateTime At(int h,int m,int s=0)=>new(2026,11,20,h,m,s,DateTimeKind.Utc);
    private static (DateTime Utc,long Milli) P(int h,int m,long v=800000,int s=0)=>(At(h,m,s),v);
    private static readonly DateTime Noon=At(12,0);
    private static readonly DateTime Late=At(13,0);

    /// <summary>10:00, 10:05 … 11:55 (24 readings of 800 ppm) with some of them replaced or removed.</summary>
    private static List<(DateTime Utc,long Milli)> Serie(IEnumerable<(int H,int M,long V)>? change=null,params (int H,int M)[] remove)
    {
        var map=new SortedDictionary<DateTime,long>();
        for(int i=0;i<24;i++)map[At(10,0).AddMinutes(5*i)]=800000;
        foreach(var c in change??Array.Empty<(int,int,long)>())map[At(c.H,c.M)]=c.V;
        foreach(var r in remove)map.Remove(At(r.H,r.M));
        return map.Select(kv=>(kv.Key,kv.Value)).ToList();
    }
    private static List<(DateTime Utc,long Milli)> Serie(params (int H,int M,long V)[] change)=>Serie(change,Array.Empty<(int,int)>());

    private static RisultatoCopertura Cov(IReadOnlyList<(DateTime Utc,long Milli)> l,DateTime da,DateTime a,DateTime now,int t=300,DateTime? svc=null,DateTime? first=null,LettureEscluse? ex=null)
        =>Copertura.Calcola(l,ex??default,da,a,now,t,svc,first);
    private static RisultatoSuperamenti Sup(IReadOnlyList<(DateTime Utc,long Milli)> l,Confronto c=Confronto.Sopra,long limit=1000000,int minMinutes=0,DateTime? da=null,DateTime? a=null)
        =>Superamenti.Calcola(l,default,c,limit,minMinutes,da??At(10,0),a??Noon,Late);

    /// <summary>A series with T = 10 s (a reading covers 20 s) over [10:00:00, 10:16:40): one reading at the start, then regular readings from «gap» seconds on.</summary>
    private static List<(DateTime Utc,long Milli)> Compact(int gap,int lastAt)
    {
        var l=new List<(DateTime,long)>{(At(10,0),800000)};
        for(int s=gap;s<=lastAt;s+=20)l.Add((At(10,0).AddSeconds(s),800000));
        return l;
    }
    private static string Js(object o)=>JsonSerializer.Serialize(o);

    public static void Run(Action<string,Action> check,string root)
    {
        // ---------------- coverage ----------------
        check("CONTRACT v0.4.32 copertura: a complete series is 100.0 % «buona», no hole, method and version in the result",()=>
        {
            var r=Cov(Serie(),At(10,0),Noon,Late);
            Must(r.Calcolabile&&r.CoperturaPct==100.0m&&r.Classe==ClasseCopertura.Buona&&r.NumeroBuchi==0&&r.DurataTotaleBuchiSecondi==0,Js(r));
            Must(r.Metodo=="copertura v1"&&r.Base.Metodo=="copertura v1"&&r.LettureValide==24&&r.Base.LettureValide==24,Js(r));
            Must(r.PeriodoUtileDaUtc==At(10,0)&&r.PeriodoUtileAUtc==Noon&&r.PeriodoUtileSecondi==7200&&r.TempoCopertoSecondi==7200&&r.Base.CoperturaPct==100.0m,Js(r));
            Must(Regole.CoperturaMinimaPct==50&&Regole.FattoreTolleranza==2,"declared constants");
        });
        check("CONTRACT v0.4.32 copertura: no reading at all is «non calcolabile» with a sentence, never a zero",()=>
        {
            var r=Cov(new List<(DateTime,long)>(),At(10,0),Noon,Late);
            Must(!r.Calcolabile&&r.CoperturaPct is null&&r.Classe is null&&r.Base.CoperturaPct is null&&!string.IsNullOrWhiteSpace(r.Motivo),Js(r));
            Must(r.NumeroBuchi==0&&r.BuchiPiuLunghi.Count==0&&!r.Muto,"nothing invented: "+Js(r));
        });
        check("CONTRACT v0.4.32 copertura: one exact hole (T=300, readings at 10:00 and 11:00: the hole goes from 10:10:00 to 11:00:00, 3000 s)",()=>
        {
            var r=Cov(new List<(DateTime,long)>{P(10,0),P(11,0)},At(10,0),At(11,10),Late);
            Must(r.Calcolabile&&r.NumeroBuchi==1&&r.BuchiPiuLunghi.Count==1,Js(r));
            var h=r.BuchiPiuLunghi[0];
            Must(h.InizioUtc==At(10,10)&&h.FineUtc==At(11,0)&&h.DurataSecondi==3000,Js(h));
            Must(r.DurataTotaleBuchiSecondi==3000&&r.TempoCopertoSecondi==1200&&r.PeriodoUtileSecondi==4200&&r.CoperturaPct==28.5m&&r.Classe==ClasseCopertura.Insufficiente,Js(r));
        });
        check("CONTRACT v0.4.32 copertura: the reading before the period covers its start; without it the start is a hole",()=>
        {
            var with=Cov(new List<(DateTime,long)>{P(9,55),P(10,3)},At(10,0),At(10,13),Late);
            Must(with.CoperturaPct==100.0m&&with.NumeroBuchi==0&&with.LettureValide==1,"prior reading covers: "+Js(with));
            var without=Cov(new List<(DateTime,long)>{P(10,3)},At(10,0),At(10,13),Late,first:At(9,55));
            Must(without.NumeroBuchi==1&&without.BuchiPiuLunghi[0].InizioUtc==At(10,0)&&without.BuchiPiuLunghi[0].FineUtc==At(10,3)&&without.BuchiPiuLunghi[0].DurataSecondi==180&&without.CoperturaPct==76.9m,Js(without));
        });
        check("CONTRACT v0.4.32 copertura: «in servizio dal» and the first reading ever shorten the useful period (the later of the three wins)",()=>
        {
            var l=Serie(Array.Empty<(int,int,long)>(),(10,0),(10,5),(10,10),(10,15),(10,20),(10,25));   // first reading in the list: 10:30
            var a=Cov(l,At(8,0),Noon,Late,svc:At(10,0),first:At(9,0));
            Must(a.PeriodoUtileDaUtc==At(10,0)&&a.NumeroBuchi==1&&a.BuchiPiuLunghi[0].InizioUtc==At(10,0)&&a.BuchiPiuLunghi[0].FineUtc==At(10,30),"in service since 10:00, first reading 09:00: "+Js(a));
            var b=Cov(l,At(8,0),Noon,Late,svc:At(10,0),first:At(10,30));
            Must(b.PeriodoUtileDaUtc==At(10,30)&&b.NumeroBuchi==0&&b.CoperturaPct==100.0m,"first reading ever 10:30 is the later: "+Js(b));
            var c=Cov(l,At(8,0),Noon,Late);
            Must(c.PeriodoUtileDaUtc==At(10,30),"first valid reading is used when nothing else is known: "+Js(c));
            var p=Copertura.PeriodoUtile(At(8,0),Noon,Late,At(11,0),At(9,0));
            Must(p is{DaUtc:var pd}&&pd==At(11,0),"PeriodoUtile is public and agrees");
        });
        check("CONTRACT v0.4.32 copertura: a period in the future is cut at now; one that has not begun is «non calcolabile»",()=>
        {
            var r=Cov(Serie(),At(10,0),At(18,0),Noon);
            Must(r.Calcolabile&&r.PeriodoUtileAUtc==Noon&&r.PeriodoUtileSecondi==7200&&r.CoperturaPct==100.0m&&r.Base.AUtc==Noon,Js(r));
            var f=Cov(Serie(),At(13,0),At(18,0),Noon);
            Must(!f.Calcolabile&&f.CoperturaPct is null&&!string.IsNullOrWhiteSpace(f.Motivo),Js(f));
        });
        check("CONTRACT v0.4.32 copertura: a mute sensor and since when (last valid reading + 2·T); the limit instant is still covered",()=>
        {
            var l=Serie(Array.Empty<(int,int,long)>(),Enumerable.Range(0,0).Select(_=>(0,0)).ToArray());
            var up=l.Where(x=>x.Utc<=At(11,0)).ToList();
            var edge=Copertura.Calcola(up,default,At(10,0),At(11,10),At(11,10),300);
            Must(!edge.Muto&&edge.MutoDaUtc is null&&edge.UltimaValidaUtc==At(11,0),"exactly 2·T after the last reading: "+Js(edge));
            var over=Copertura.Calcola(up,default,At(10,0),At(11,10,1),At(11,10,1),300);
            Must(over.Muto&&over.MutoDaUtc==At(11,10)&&over.UltimaValidaUtc==At(11,0),"one second later: "+Js(over));
            var now=Cov(up,At(10,0),Noon,Noon);
            Must(now.Muto&&now.MutoDaUtc==At(11,10)&&now.NumeroBuchi==1&&now.BuchiPiuLunghi[0].InizioUtc==At(11,10)&&now.BuchiPiuLunghi[0].FineUtc==Noon,"hole until now: "+Js(now));
            var known=Copertura.Calcola(new List<(DateTime,long)>(),default,At(10,0),At(11,0),Noon,300,null,At(9,0),At(9,30));
            Must(known.Muto&&known.MutoDaUtc==At(9,40),"the latest valid reading may be given apart: "+Js(known));
        });
        check("CONTRACT v0.4.32 copertura: exactly 2·T between two readings is NOT a hole, 2·T + 1 s is",()=>
        {
            var exact=Cov(new List<(DateTime,long)>{P(10,0),P(10,10)},At(10,0),At(10,20),Late);
            Must(exact.NumeroBuchi==0&&exact.CoperturaPct==100.0m,Js(exact));
            var over=Cov(new List<(DateTime,long)>{P(10,0),P(10,10,800000,1)},At(10,0),At(10,20,1),Late);
            Must(over.NumeroBuchi==1&&over.BuchiPiuLunghi[0].InizioUtc==At(10,10)&&over.BuchiPiuLunghi[0].FineUtc==At(10,10,1)&&over.BuchiPiuLunghi[0].DurataSecondi==1,Js(over));
        });
        check("CONTRACT v0.4.32 copertura: the three classes at their edges (95.0 and 50.0), the percentage is truncated never rounded up",()=>
        {
            var from=At(10,0);var to=from.AddSeconds(1000);
            var c950=Cov(Compact(70,990),from,to,Late,10);
            Must(c950.CoperturaPct==95.0m&&c950.Classe==ClasseCopertura.Buona&&c950.DurataTotaleBuchiSecondi==50,"95.0: "+Js(c950));
            var c949=Cov(Compact(71,991),from,to,Late,10);
            Must(c949.CoperturaPct==94.9m&&c949.Classe==ClasseCopertura.ConBuchi&&c949.DurataTotaleBuchiSecondi==51,"94.9: "+Js(c949));
            var c500=Cov(Compact(520,980),from,to,Late,10);
            Must(c500.CoperturaPct==50.0m&&c500.Classe==ClasseCopertura.ConBuchi,"50.0: "+Js(c500));
            var c499=Cov(Compact(521,981),from,to,Late,10);
            Must(c499.CoperturaPct==49.9m&&c499.Classe==ClasseCopertura.Insufficiente,"49.9: "+Js(c499));
            Must(Regole.NomeClasse(ClasseCopertura.Buona)=="BUONA"&&Regole.NomeClasse(ClasseCopertura.ConBuchi)=="CON_BUCHI"&&Regole.NomeClasse(ClasseCopertura.Insufficiente)=="INSUFFICIENTE","stable names");
        });
        check("CONTRACT v0.4.32 copertura: more than 20 holes → 20 returned (the longest, longest first), the number and total are those of all",()=>
        {
            var l=new List<(DateTime,long)>{(At(10,0),0)};
            var t=At(10,0);
            for(int k=0;k<25;k++){t=t.AddSeconds(20+100+k);l.Add((t,0));}   // hole k lasts 100+k seconds (T=10: a reading covers 20 s)
            var r=Cov(l,At(10,0),t.AddSeconds(20),Late,10);
            Must(r.NumeroBuchi==25&&r.BuchiPiuLunghi.Count==20&&r.DurataTotaleBuchiSecondi==2800,Js(r));
            Must(r.BuchiPiuLunghi[0].DurataSecondi==124&&r.BuchiPiuLunghi[19].DurataSecondi==105,"the longest first: "+string.Join(",",r.BuchiPiuLunghi.Select(h=>h.DurataSecondi)));
            Must(r.BuchiPiuLunghi.Zip(r.BuchiPiuLunghi.Skip(1),(x,y)=>x.DurataSecondi>=y.DurataSecondi).All(x=>x),"descending order");
        });
        check("CONTRACT v0.4.32 copertura: excluded readings are counted and their share is given; they do not enter the coverage",()=>
        {
            var r=Cov(Serie(),At(10,0),Noon,Late,ex:new LettureEscluse(3,1));
            Must(r.Escluse.DaVerificare==3&&r.Escluse.Rifiutate==1&&r.Escluse.Totale==4&&r.QuotaEscluse==14.3m&&r.LettureValide==24&&r.CoperturaPct==100.0m,Js(r));
            var none=Cov(Serie(),At(10,0),Noon,Late);
            Must(none.QuotaEscluse==0m,"no excluded readings: share 0.0, "+Js(none));
        });
        check("CONTRACT v0.4.32 copertura: same input, same result; the readings handed in are never modified",()=>
        {
            var l=new List<(DateTime Utc,long Milli)>{P(10,0),P(11,0),P(10,30)};   // not in time order on purpose: the library sorts a copy
            var before=l.ToList();
            var a=Cov(l,At(10,0),At(11,30),Late);var b=Cov(l,At(10,0),At(11,30),Late);
            Must(Js(a)==Js(b),"determinism");
            Must(l.SequenceEqual(before),"input untouched (also when it was out of order)");
            Must(Js(Cov(l.OrderBy(x=>x.Utc).ToList(),At(10,0),At(11,30),Late))==Js(a),"the order of the input does not change the result");
            Throws<ArgumentOutOfRangeException>(()=>Cov(l,At(10,0),At(11,0),Late,5));
        });

        // ---------------- episodes over a threshold ----------------
        check("CONTRACT v0.4.32 superamenti: equal to the threshold is not over; a good coverage with no episode is 0 episodes and 0 s (a certain result)",()=>
        {
            var r=Sup(Serie((10,30,1000000)));
            Must(r.Calcolabile&&!r.Parziale&&r.Episodi.Count==0&&r.TotaleEpisodi==0&&r.TempoOltreSogliaSecondi==0&&r.EpisodiBrevi==0,Js(r));
            Must(r.Metodo=="superamenti v1"&&r.Base.Metodo=="superamenti v1",Js(r));
        });
        check("CONTRACT v0.4.32 superamenti: an episode closed by a reading under the threshold ends at that reading; extreme and number of readings",()=>
        {
            var r=Sup(Serie((10,30,1100000),(10,35,1200000)));
            Must(r.Episodi.Count==1&&r.TotaleEpisodi==1&&r.TempoOltreSogliaSecondi==600,Js(r));
            var e=r.Episodi[0];
            Must(e.InizioUtc==At(10,30)&&e.FineUtc==At(10,40)&&e.DurataSecondi==600&&e.EstremoMilli==1200000&&e.Letture==2&&!e.ChiusoDaBuco&&!e.InCorso,Js(e));
        });
        check("CONTRACT v0.4.32 superamenti: an episode followed by a hole ends at the last reading over + T, marked «chiuso da un buco»",()=>
        {
            var r=Sup(Serie(new[]{(10,30,1100000L),(10,35,1200000L)}.Select(x=>(x.Item1,x.Item2,x.Item3)),(10,40),(10,45),(10,50),(10,55)));
            Must(r.Calcolabile&&r.Episodi.Count==1,Js(r));
            var e=r.Episodi[0];
            Must(e.InizioUtc==At(10,30)&&e.FineUtc==At(10,40)&&e.DurataSecondi==600&&e.ChiusoDaBuco&&!e.InCorso,Js(e));
            // the same at the end of the period: nothing after the last reading over for more than 2·T
            var tail=Sup(Serie(new[]{(11,10,1100000L)}.Select(x=>(x.Item1,x.Item2,x.Item3)),(11,15),(11,20),(11,25),(11,30),(11,35),(11,40),(11,45),(11,50),(11,55)));
            var t=tail.Episodi.Single();
            Must(t.InizioUtc==At(11,10)&&t.FineUtc==At(11,15)&&t.ChiusoDaBuco&&!t.InCorso,"hole up to the end of the period: "+Js(tail));
        });
        check("CONTRACT v0.4.32 superamenti: an episode still over at the end of the useful period is «in corso» and ends at the end",()=>
        {
            var r=Sup(Serie((11,50,1100000),(11,55,1300000)));
            var e=r.Episodi.Single();
            Must(e.InizioUtc==At(11,50)&&e.FineUtc==Noon&&e.DurataSecondi==600&&e.InCorso&&!e.ChiusoDaBuco&&e.EstremoMilli==1300000&&e.Letture==2,Js(e));
            // the period ends before now: the useful period ends at the end of the period asked for
            var cut=Superamenti.Calcola(Serie((11,50,1100000),(11,55,1300000)),default,Confronto.Sopra,1000000,0,At(10,0),At(11,52),Late);
            var c=cut.Episodi.Single();
            Must(c.FineUtc==At(11,52)&&c.InCorso&&c.Letture==1&&c.DurataSecondi==120,"cut on the period: "+Js(cut));
        });
        check("CONTRACT v0.4.32 superamenti: an episode that began before the period is cut on the period (start = start of the period)",()=>
        {
            var l=new List<(DateTime Utc,long Milli)>{P(9,55,1100000)};
            l.AddRange(Serie((10,0,1100000),(10,5,1200000)));
            var r=Sup(l);
            var e=r.Episodi.Single();
            Must(e.InizioUtc==At(10,0)&&e.FineUtc==At(10,10)&&e.DurataSecondi==600&&e.Letture==2&&e.EstremoMilli==1200000,"only readings of the period count: "+Js(e));
            var gone=new List<(DateTime Utc,long Milli)>{P(9,30,1100000)};
            gone.AddRange(Serie());
            Must(Sup(gone).Episodi.Count==0,"an old episode closed by a hole before the period is not in it");
        });
        check("CONTRACT v0.4.32 superamenti: the minimum duration (shorter episodes are only counted, 10 min exactly counts)",()=>
        {
            var five=Sup(Serie((10,30,1100000)),minMinutes:10);
            Must(five.Episodi.Count==0&&five.EpisodiBrevi==1&&five.TotaleEpisodi==0&&five.TempoOltreSogliaSecondi==0,Js(five));
            var ten=Sup(Serie((10,30,1100000),(10,35,1100000)),minMinutes:10);
            Must(ten.Episodi.Count==1&&ten.EpisodiBrevi==0&&ten.TempoOltreSogliaSecondi==600,Js(ten));
            var eleven=Sup(Serie((10,30,1100000),(10,35,1100000)),minMinutes:11);
            Must(eleven.Episodi.Count==0&&eleven.EpisodiBrevi==1,Js(eleven));
            Throws<ArgumentOutOfRangeException>(()=>Sup(Serie(),minMinutes:1441));
        });
        check("CONTRACT v0.4.32 superamenti: «sotto» with the lowest value as extreme; equal is not under",()=>
        {
            var r=Sup(Serie((10,30,700000),(10,35,600000)),Confronto.Sotto,800000);
            var e=r.Episodi.Single();
            Must(e.EstremoMilli==600000&&e.InizioUtc==At(10,30)&&e.FineUtc==At(10,40)&&e.Letture==2,Js(r));
        });
        check("CONTRACT v0.4.32 superamenti: two distinct episodes, in time order; the total is the sum of the durations",()=>
        {
            var r=Sup(Serie((10,30,1100000),(10,35,1100000),(11,0,1500000),(11,5,1400000),(11,10,1300000)));
            Must(r.Episodi.Count==2&&r.TotaleEpisodi==2,Js(r));
            Must(r.Episodi[0].InizioUtc==At(10,30)&&r.Episodi[0].DurataSecondi==600&&r.Episodi[1].InizioUtc==At(11,0)&&r.Episodi[1].FineUtc==At(11,15)&&r.Episodi[1].DurataSecondi==900&&r.Episodi[1].EstremoMilli==1500000,Js(r));
            Must(r.TempoOltreSogliaSecondi==r.Episodi.Sum(e=>e.DurataSecondi)&&r.TempoOltreSogliaSecondi==1500,"total = sum: "+Js(r));
        });
        check("CONTRACT v0.4.32 superamenti: coverage under 50 % → totals null (not zero) and the episodes found are «parziali»; exactly 50.0 % is computable",()=>
        {
            var l=new List<(DateTime Utc,long Milli)>{P(10,0,1100000),P(10,5,1100000)};
            var r=Sup(l);
            Must(!r.Calcolabile&&r.Parziale&&r.TotaleEpisodi is null&&r.TempoOltreSogliaSecondi is null&&r.Episodi.Count==1&&!string.IsNullOrWhiteSpace(r.Motivo),Js(r));
            Must(r.Episodi[0].FineUtc==At(10,10)&&r.Episodi[0].ChiusoDaBuco&&r.Base.CoperturaPct==12.5m&&r.Copertura.CoperturaPct==12.5m,Js(r));
            var none=Sup(new List<(DateTime,long)>());
            Must(!none.Calcolabile&&none.TotaleEpisodi is null&&none.TempoOltreSogliaSecondi is null&&none.Episodi.Count==0,Js(none));
            var from=At(10,0);var to=from.AddSeconds(1000);
            var half=Superamenti.Calcola(Compact(520,980),default,Confronto.Sopra,1000000,0,from,to,Late,10);
            Must(half.Calcolabile&&half.TotaleEpisodi==0&&half.TempoOltreSogliaSecondi==0,"50.0 %: "+Js(half));
            var under=Superamenti.Calcola(Compact(521,981),default,Confronto.Sopra,1000000,0,from,to,Late,10);
            Must(!under.Calcolabile&&under.TotaleEpisodi is null&&under.TempoOltreSogliaSecondi is null,"49.9 %: "+Js(under));
        });
        check("CONTRACT v0.4.32 superamenti: the basis (period, valid readings, coverage, method) is in the result; the input is not modified; same input, same result",()=>
        {
            var l=Serie((10,30,1100000),(10,35,1200000));
            var before=l.ToList();
            var a=Sup(l);var b=Sup(l);
            Must(a.Base.DaUtc==At(10,0)&&a.Base.AUtc==Noon&&a.Base.LettureValide==24&&a.Base.CoperturaPct==100.0m&&a.Base.Metodo=="superamenti v1",Js(a.Base));
            Must(Js(a)==Js(b)&&l.SequenceEqual(before),"deterministic and the input untouched");
        });

        // ---------------- structure of the library ----------------
        check("CONTRACT v0.4.32 structure: SwissFm.Analisi has no PackageReference and no ProjectReference",()=>
        {
            string csproj=File.ReadAllText(Path.Combine(root,"src","SwissFm.Analisi","SwissFm.Analisi.csproj"));
            Must(!csproj.Contains("PackageReference",StringComparison.Ordinal),"SwissFm.Analisi must not reference a package");
            Must(!csproj.Contains("ProjectReference",StringComparison.Ordinal),"SwissFm.Analisi must not reference another project");
        });
        check("CONTRACT v0.4.32 structure: no file of SwissFm.Analisi uses SQLite, the network or the clock",()=>
        {
            var files=Directory.GetFiles(Path.Combine(root,"src","SwissFm.Analisi"),"*.cs",SearchOption.AllDirectories)
                .Where(f=>!f.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar)&&!f.Contains(Path.DirectorySeparatorChar+"bin"+Path.DirectorySeparatorChar)).ToList();
            Must(files.Count>=3,"the library's files were not found");
            foreach(string f in files)
            {
                string text=File.ReadAllText(f);
                foreach(string banned in new[]{"Microsoft.Data.Sqlite","System.Net","DateTime.UtcNow","DateTime.Now"})
                    Must(!text.Contains(banned,StringComparison.Ordinal),Path.GetFileName(f)+" uses "+banned);
            }
        });
    }
}
