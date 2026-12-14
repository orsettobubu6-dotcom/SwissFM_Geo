using System.Globalization;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;
using static V0430Checks1;

/// <summary>
/// v0.4.31 · The sensor collector as a second source: one reading already read (value and instant known) goes through the same rules
/// as an MQTT message, and the state of the page says what is connected. The HTTP side is in tools/test_collector_pull_v0431.py.
/// </summary>
static class V0431Checks1
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";
    private static DateTime Now(){var n=DateTime.UtcNow;return new DateTime(n.Ticks-n.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);}
    private static List<string> Evidence(Scene s,long point)
    {
        using var c=s.W.Db.Read();
        return SqliteStore.Rows(c,null,"SELECT evidence_ref FROM fm_telemetry_samples_v031 WHERE point_id=@p0 ORDER BY observed_at_utc",point).Select(r=>(string)r["evidence_ref"]!).ToList();
    }
    private static JsonElement Conn(LiveTelemetryStatus st,bool admin=false)=>Tree(st.Snapshot(admin));
    private static string St(JsonElement e)=>e.GetProperty("state").GetString()!;
    private static string Sent(JsonElement e)=>e.GetProperty("sentence").GetString()!;

    public static void Run(Action<string,Action> check,string root)
    {
        check("CONTRACT v0.4.31 collector: IngestReading writes the same row as Ingest for the same message (value, instant, quality, proof)",()=>
        {
            var t0=Now().AddHours(-3);
            using var a=new Scene(root);long pa=a.Point("CO2-1");a.Bind(pa,"e/s/co2","co2",1);
            using var b=new Scene(root);long pb=b.Point("CO2-1");b.Bind(pb,"e/s/co2","co2",1);
            var now=Now();
            var ra=a.Live.Ingest("e/s/co2",B("{\"co2\":812.5,\"ts\":\""+t0.ToString(Iso,Inv)+"\"}"),now);
            var rb=b.Live.IngestReading("e/s/co2","co2",812.5m,t0,now);
            Must(ra==rb&&rb is{Matched:1,Stored:1},"same result: "+ra+" / "+rb);
            Must(a.Samples(pa).SequenceEqual(b.Samples(pb))&&Evidence(a,pa).SequenceEqual(Evidence(b,pb)),"same row: "+string.Join(" ",b.Samples(pb))+" "+string.Join("|",Evidence(b,pb)));
            Must(Evidence(b,pb)[0].StartsWith("Lettura automatica, collegamento n. "),"the proof of an automatic reading");
            Must(b.Samples(pb)[0]==(t0.ToString(Iso,Inv),812500,"VALID"),"value and instant as given");
            // a value with 3 decimals and a Kind that is not Utc
            b.Live.IngestReading("e/s/co2","co2",700.125m,DateTime.SpecifyKind(t0.AddMinutes(10),DateTimeKind.Unspecified),now);
            Must(b.Samples(pb)[1]==(t0.AddMinutes(10).ToString(Iso,Inv),700125,"VALID"),"unspecified kind is UTC");
        });

        check("CONTRACT v0.4.34 collector: ORA_INCERTA resta SUSPECT con il suo motivo; una qualità più grave non viene abbassata",()=>
        {
            using var s=new Scene(root);long co2=s.Point("CO2-1");s.Bind(co2,"e/s/co2","",1);
            var now=Now();var t=now.AddMinutes(-30);
            Must(s.Live.IngestReading("e/s/co2","",680m,t,now,true) is{Stored:1},"uncertain arrival stored");
            Must(s.Live.IngestReading("e/s/co2","",690m,t.AddMinutes(1),now) is{Stored:1},"ordinary reading stored");
            Must(s.Live.IngestReading("e/s/co2","",-1m,t.AddMinutes(2),now,true) is{Stored:1},"rejected reading stored");
            var rows=s.Samples(co2);
            Must(rows.Select(x=>x.Quality).SequenceEqual(new[]{"SUSPECT","VALID","REJECTED"}),"qualities: "+string.Join(" ",rows));
            var evidence=Evidence(s,co2);
            Must(evidence[0].EndsWith("; ORA_INCERTA")&&!evidence[1].Contains("ORA_INCERTA")&&evidence[2].EndsWith("; ORA_INCERTA"),"reason retained without changing the default proof: "+string.Join(" | ",evidence));
        });

        check("CONTRACT v0.4.31 collector: the value name tells the channels apart; a name nobody uses writes nothing",()=>
        {
            using var s=new Scene(root);long co2=s.Point("CO2-1"),temp=s.Point("T-1","C"),plain=s.Point("CO2-2");
            s.Bind(co2,"gw/sala","co2",1);s.Bind(temp,"gw/sala","t",1);s.Bind(plain,"gw/sala","",1);
            var t=Now().AddMinutes(-30);
            var r=s.Live.IngestReading("gw/sala","co2",800m,t,Now());Must(r is{Matched:1,Stored:1},"only the channel with that name: "+r);
            r=s.Live.IngestReading("gw/sala","t",22.5m,t,Now());Must(r is{Matched:1,Stored:1},"the other name: "+r);
            r=s.Live.IngestReading("gw/sala","",411m,t,Now());Must(r is{Matched:1,Stored:1},"the empty name is its own channel: "+r);
            r=s.Live.IngestReading("gw/sala","altro",1m,t,Now());Must(r is{Matched:0,Stored:0},"a name nobody uses: "+r);
            r=s.Live.IngestReading("altro/topic","co2",1m,t,Now());Must(r is{Matched:0,Stored:0},"a topic nobody uses: "+r);
            Must(s.Samples(co2).Single().Milli==800000&&s.Samples(temp).Single().Milli==22500&&s.Samples(plain).Single().Milli==411000,"each in its own channel");
        });

        check("CONTRACT v0.4.31 collector: repeat, too close, building out of the portfolio, too old (arrival instant), state channel, inactive channel",()=>
        {
            using var s=new Scene(root);var w=s.W;w.Db.Transaction((c,tx)=>{SqliteStore.EnsureLiveConflictSchema(c,tx);return true;});long co2=s.Point("CO2-1");s.Bind(co2,"e/s/co2","",60);
            var t0=Now().AddHours(-2);var now=Now();
            Must(s.Live.IngestReading("e/s/co2","",640m,t0,now) is{Stored:1},"first");
            Must(s.Live.IngestReading("e/s/co2","",640m,t0,now) is{Stored:0,Duplicate:1},"the same instant again: not a second reading");
            Must(s.Live.IngestReading("e/s/co2","",641m,t0,now) is{Stored:0,Duplicate:1,ConflictingDuplicate:1},"different value at same time reported without overwrite");
            Must(s.Samples(co2).Single().Milli==640000,"conflicting duplicate leaves original unchanged");
            Must(s.Live.IngestReading("e/s/co2","",641m,t0,now) is{Duplicate:1,ConflictingDuplicate:1},"conflict replay detected");
            Must(w.Count("SELECT COUNT(*) FROM fm_live_conflicts_dev WHERE candidate_milli=641000 AND source_kind='COLLECTOR'")==1,"conflict stored once across replay");
            w.Db.EnsureOperationalIndexes();
            Must(w.Count("SELECT COUNT(*) FROM fm_live_conflicts_dev")==1,"additive migration preserves quarantine");
            var page=Tree(s.Live.Building(w.Analyst,w.Pid,w.B1));
            Must(page.GetProperty("bindings")[0].GetProperty("conflict_count").GetInt64()==1,"scoped persistent count");
            Must(LiveTelemetryService.IstanteArchivioAmmesso(now.AddDays(-7),now),"exact lower archive boundary");
            Must(!LiveTelemetryService.IstanteArchivioAmmesso(now.AddDays(-7).AddSeconds(-1),now),"older archive time rejected, not relocated");
            Must(LiveTelemetryService.IstanteArchivioAmmesso(now.AddMinutes(10),now),"exact upper archive boundary");
            Must(!LiveTelemetryService.IstanteArchivioAmmesso(now.AddMinutes(10).AddSeconds(1),now),"future archive time rejected, not relocated");
            Must(s.Live.IngestReading("e/s/co2","",700m,t0.AddSeconds(20),now) is{Stored:0,TooClose:1},"20 s later with a minimum of 60");
            Must(s.Live.IngestReading("e/s/co2","",700m,t0.AddSeconds(60),now) is{Stored:1},"exactly the minimum");
            // older than a week: placed at the instant of arrival, like a message with such a clock
            var arrival=now.AddMinutes(-5);
            Must(s.Live.IngestReading("e/s/co2","",900m,arrival.AddDays(-8),arrival) is{Stored:1},"too old: stored at arrival");
            Must(s.Samples(co2).Last()==(arrival.ToString(Iso,Inv),900000,"VALID"),"the instant is the arrival: "+string.Join(" ",s.Samples(co2)));
            // a clock more than ten minutes ahead: also the instant of arrival
            Must(s.Live.IngestReading("e/s/co2","",950m,now.AddHours(1),now) is{Stored:1}&&s.Samples(co2).Last().At==now.ToString(Iso,Inv),"future: arrival");
            // the state channel takes only 0 and 1
            long door=s.Point("D-1","bool","STATE");s.Bind(door,"e/s/door","",1);
            Must(s.Live.IngestReading("e/s/door","",1m,t0,now) is{Stored:1},"state 1");
            Must(s.Live.IngestReading("e/s/door","",2m,t0.AddMinutes(5),now) is{Stored:0,Unreadable:1},"state 2 is not a reading");
            Must(s.Live.IngestReading("e/s/door","",0.5m,t0.AddMinutes(6),now) is{Stored:0,Unreadable:1},"state 0.5 is not a reading");
            // a value too large for the database is counted, not thrown
            Must(s.Live.IngestReading("e/s/co2","",79228162514264337593543950335m,t0.AddMinutes(30),now) is{Stored:0,Unreadable:1},"too large");
            // building taken out of the portfolio
            w.Sql("UPDATE portfolio_buildings SET valid_to=date('now','-1 day') WHERE portfolio_id=@p0 AND building_id=@p1",w.Pid,w.B1);
            Must(s.Live.IngestReading("e/s/co2","",1000m,t0.AddMinutes(40),now) is{Stored:0,OutOfScope:1},"building no longer in the portfolio");
        });

        check("CONTRACT v0.4.31 collector: an inactive channel receives nothing; a meter that goes down is to verify, a late higher index too",()=>
        {
            using var s=new Scene(root);long kwh=s.Point("E-1","kWh","CUMULATIVE","METER");s.Bind(kwh,"e/s/kwh","",1);
            var now=Now();
            s.Live.IngestReading("e/s/kwh","",1000m,now.AddHours(-3),now);s.Live.IngestReading("e/s/kwh","",1010m,now.AddHours(-2),now);
            s.Live.IngestReading("e/s/kwh","",900m,now.AddHours(-1),now);   // lower than the one before
            s.Live.IngestReading("e/s/kwh","",1500m,now.AddMinutes(-150),now);   // higher than the one that follows (arrived late)
            s.Live.IngestReading("e/s/kwh","",1020m,now.AddMinutes(-30),now);
            s.Live.IngestReading("e/s/kwh","",-5m,now.AddMinutes(-5),now);
            var q=s.Samples(kwh).Select(x=>x.Milli/1000+":"+x.Quality).ToList();
            Must(string.Join(",",q)=="1000:VALID,1500:SUSPECT,1010:VALID,900:SUSPECT,1020:VALID,-5:REJECTED","out of order: "+string.Join(",",q));
            s.W.Sql("UPDATE fm_telemetry_points_v031 SET state='RETIRED' WHERE id=@p0",kwh);
            Must(s.Live.IngestReading("e/s/kwh","",1030m,now.AddMinutes(-20),now) is{Stored:0,OutOfScope:1},"an inactive channel receives nothing");
        });

        check("CONTRACT v0.4.31 collector: the four combinations of MQTT and collector give the state and the sentence",()=>
        {
            // neither: off, as before
            var st=new LiveTelemetryStatus();var j=Conn(st);
            Must(St(j)=="OFF"&&St(j.GetProperty("collector"))=="OFF"&&Sent(j).Contains("spento"),"neither: "+j);
            // collector only
            st=new LiveTelemetryStatus();st.CollectorConfigured("http://127.0.0.1:18766");j=Conn(st);
            Must(St(j)=="WAITING"&&Sent(j)=="Il raccoglitore dei sensori non risponde: il programma riprova da solo. Le letture restano conservate nel raccoglitore."&&St(j.GetProperty("collector"))=="WAITING"&&j.GetProperty("collector").GetProperty("last_pull_utc").ValueKind==JsonValueKind.Null,"collector only, not reached: "+j);
            var at=DateTime.UtcNow;st.CollectorReachable(at);j=Conn(st);
            Must(St(j)=="CONNECTED"&&Sent(j)=="Collegato al raccoglitore dei sensori: le letture arrivano da sole."&&St(j.GetProperty("collector"))=="CONNECTED"&&j.GetProperty("collector").GetProperty("last_pull_utc").GetString()==at.ToString(Iso,Inv),"collector only, reached: "+j);
            st.CollectorUnreachable("Connection refused",DateTime.UtcNow);j=Conn(st);
            Must(St(j)=="WAITING"&&Sent(j).Contains("non risponde"),"collector only, lost again: "+j);
            // MQTT only: exactly as in v0.4.30
            st=new LiveTelemetryStatus();st.Configure("localhost:1883");st.Connected(DateTime.UtcNow);j=Conn(st);
            Must(St(j)=="CONNECTED"&&Sent(j)=="Collegato al punto di raccolta dei sensori: le letture arrivano da sole."&&St(j.GetProperty("collector"))=="OFF","MQTT only: "+j);
            // both: the MQTT state counts; a collector that does not answer adds a short second sentence
            st=new LiveTelemetryStatus();st.Configure("localhost:1883");st.CollectorConfigured("http://x:1");st.Connected(DateTime.UtcNow);
            string plain=Sent(Conn(st));   // collector configured, not reached yet
            Must(St(Conn(st))=="CONNECTED"&&plain.StartsWith("Collegato al punto di raccolta dei sensori: le letture arrivano da sole.")&&plain.EndsWith("Anche il raccoglitore dei sensori non risponde: il programma riprova da solo.")&&plain.Length>"Collegato al punto di raccolta dei sensori: le letture arrivano da sole.".Length,"both, collector down: "+plain);
            st.CollectorReachable(DateTime.UtcNow);j=Conn(st);
            Must(St(j)=="CONNECTED"&&Sent(j)=="Collegato al punto di raccolta dei sensori: le letture arrivano da sole.","both, collector up: "+j);
            st.Disconnected("x",DateTime.UtcNow);j=Conn(st);
            Must(St(j)=="WAITING"&&Sent(j).StartsWith("Il punto di raccolta dei sensori non risponde")&&!Sent(j).Contains("Anche il raccoglitore")&&St(j.GetProperty("collector"))=="CONNECTED","both, MQTT lost, collector up: "+j);
            // a row that is not a reading is counted as unreadable
            st.CollectorSkipped(3);Must(Conn(st).GetProperty("counters").GetProperty("unreadable").GetInt64()==3,"skipped rows counted");
        });

        check("CONTRACT v0.4.31 collector: the address and the error of the collector are shown only to the administrator, never to a manager",()=>
        {
            using var s=new Scene(root);var w=s.W;
            s.Status.CollectorConfigured("http://192.168.77.5:8770");s.Status.CollectorUnreachable("Connection refused",DateTime.UtcNow);
            var page=Tree(s.Live.Building(w.Manager,w.Pid,w.B1));var cm=page.GetProperty("connection").GetProperty("collector");
            Must(cm.GetProperty("address").GetString()==""&&cm.GetProperty("last_error").GetString()==""&&St(cm)=="WAITING","a manager: "+cm);
            Must(!page.GetRawText().Contains("192.168.77.5")&&!page.GetRawText().Contains("Connection refused"),"nowhere in the page of a manager");
            var admin=Conn(s.Status,true).GetProperty("collector");
            Must(admin.GetProperty("address").GetString()=="http://192.168.77.5:8770"&&admin.GetProperty("last_error").GetString()=="Connection refused","the administrator sees both: "+admin);
        });
    }
}
