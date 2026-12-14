using System.Globalization;
using System.Reflection;
using SwissFm.Analisi;
using SwissFm.Application;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.34 · The pure rules of the corrections (docs/designs/analisi-telemetria.md section 15 and the four reviews): the uncertain time of arrival (15.1), the second rejected
/// reading too close (15.2, also in SwissFM Geo), the limit of the heavy analyses (15.3), the consents to clear text (15.4), safe names and cells (minacce B2, B4, B6) and the
/// state of a stopped receiving service. Fixed instants only (never the clock). The real program is tried by tools/test_correzioni_v0434.py.
/// </summary>
static class V0434Checks1
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static DateTime U(int h, int mi, int s = 0) => new(2026, 11, 20, h, mi, s, DateTimeKind.Utc);

    private static Assembly? collector;
    private static Assembly Collector(string root)
    {
        if (collector is not null) return collector;
        foreach (string cfg in new[] { "Release", "Debug" })
        {
            string p = Path.Combine(root, "src", "SwissFm.Collector", "bin", cfg, "net10.0", "SwissFm.Raccoglitore.dll");
            if (File.Exists(p)) return collector = Assembly.LoadFrom(p);
        }
        throw new Exception("The collector is not built: build the solution first.");
    }
    private static Type T(string root, string name) => Collector(root).GetType(name) ?? throw new Exception(name + " not found");
    private static object? Call(Type t, string method, params object?[] args)
        => (t.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static) ?? throw new Exception(t.Name + "." + method + " not found")).Invoke(null, args);

    public static void Run(Action<string, Action> check, string root)
    {
        check("CONTRACT v0.4.34 Host: sulla porta 80 la porta implicita e quella esplicita sono equivalenti; sulle altre porte restano obbligatorie", () =>
        {
            var web=T(root,"SwissFm.Collector.Presentazione.Web");
            var hostType=web.GetMethod("HostAllowed",BindingFlags.NonPublic|BindingFlags.Static)!.GetParameters()[0].ParameterType;
            object H(string value)=>Activator.CreateInstance(hostType,value)!;
            bool A(string value,int port)=>(bool)Call(web,"HostAllowed",H(value),port)!;
            foreach(string h in new[]{"localhost","127.0.0.1","[::1]"})
            {
                Must(A(h,80)&&A(h+":80",80),"implicit/explicit port 80: "+h);
                Must(!A(h,8766)&&A(h+":8766",8766)&&!A(h+":80",8766),"other ports stay explicit: "+h);
            }
            Must(A("LocalHost",80)&&!A("localhost.evil",80)&&!A("evil.example:80",80),"the name whitelist is unchanged");
        });

        check("CONTRACT v0.4.34 ora incerta (15.1): senza ora del sensore, entro 30 s dal collegamento; mai con l'ora del sensore, mai prima del collegamento, mai senza collegamento", () =>
        {
            var conn = U(10, 0);
            Must(Regole.FinestraOraIncertaSecondi == 30, "the window is 30 s");
            Must(Regole.OraIncerta(conn, conn, false), "at the same instant");
            Must(Regole.OraIncerta(conn, conn.AddSeconds(30), false), "exactly 30 s: still uncertain");
            Must(!Regole.OraIncerta(conn, conn.AddSeconds(31), false), "31 s: certain");
            Must(!Regole.OraIncerta(conn, conn.AddSeconds(-1), false), "before the connection (clock skew): not uncertain");
            Must(!Regole.OraIncerta(conn, conn.AddSeconds(5), true), "with the clock of the sensor: never uncertain");
            Must(!Regole.OraIncerta(null, conn, false), "never connected: no backlog, not uncertain");
            Must(MotiviEsclusione.OraIncerta == "ORA_INCERTA", "the name of the reason");
            Must(MotiviEsclusione.Tutti.Count == 5 && !MotiviEsclusione.Tutti.Contains("ORA_INCERTA"), "the fixed list of v0.4.33 is unchanged (5 reasons); ORA_INCERTA is added only when it occurs");
        });

        check("CONTRACT v0.4.34 ora incerta: DecidiConOra rende SUSPECT / ORA_INCERTA solo per una lettura che sarebbe VALID; Decidi (5 argomenti) non cambia", () =>
        {
            var arrivo = T(root, "SwissFm.Collector.Acquisizione.Arrivo");
            var prov = T(root, "SwissFm.Collector.ArchivioDati.ProvenienzaOra");
            object P(bool sensorClock, DateTime? conn, DateTime recv) => Activator.CreateInstance(prov, sensorClock, conn, recv)!;
            (string Q, string R) D(string unit, string kind, long v, long? p, long? n, object ora) => ((string, string))Tuple2s(Call(arrivo, "DecidiConOra", unit, kind, v, p, n, ora)!);
            var conn = U(10, 0);
            Must(D("ppm", "INSTANT", 800000, null, null, P(false, conn, conn.AddSeconds(3))) == ("SUSPECT", "ORA_INCERTA"), "arrival, 3 s after the connection");
            Must(D("ppm", "INSTANT", 800000, null, null, P(false, conn, conn.AddSeconds(40))) == ("VALID", ""), "arrival, 40 s after");
            Must(D("ppm", "INSTANT", 800000, null, null, P(true, conn, conn.AddSeconds(3))) == ("VALID", ""), "clock of the sensor");
            Must(D("ppm", "INSTANT", -5000, null, null, P(false, conn, conn.AddSeconds(3))) == ("REJECTED", "VALORE_IMPOSSIBILE"), "a rejected reading keeps its own reason");
            Must(D("kWh", "CUMULATIVE", 90000, 110000, null, P(false, conn, conn.AddSeconds(3))) == ("SUSPECT", "INDICE_IN_CALO"), "a suspect reading keeps its own reason");
            var decide5 = arrivo.GetMethod("Decidi", BindingFlags.Public | BindingFlags.Static)!;
            Must(decide5.GetParameters().Length == 5, "Decidi still has 5 arguments (the contract of v0.4.33)");
            Must(((string, string))Tuple2s(decide5.Invoke(null, new object?[] { "ppm", "INSTANT", 800000L, null, null })!) == ("VALID", ""), "Decidi knows nothing of the time");
        });

        check("CONTRACT v0.4.34 ora_fonte nella biblioteca: ContaOra conta le letture con l'ora di arrivo e quelle senza origine, nel periodo e per qualità", () =>
        {
            var rows = new[]
            {
                new Lettura(U(10, 0), 1, QualitaLettura.Valida, null, OraFonte.Sensore),
                new Lettura(U(10, 5), 1, QualitaLettura.Valida, null, OraFonte.Arrivo),
                new Lettura(U(10, 10), 1, QualitaLettura.Valida, null, OraFonte.NonRegistrata),
                new Lettura(U(10, 15), 1, QualitaLettura.DaVerificare, "ORA_INCERTA", OraFonte.Arrivo),
                new Lettura(U(10, 20), 1, QualitaLettura.Valida, null, OraFonte.Arrivo),
            };
            Must(Regole_ContaOra(rows, U(10, 0), U(11, 0), null) == new ConteggioOra(3, 1), "all qualities, whole period: 3 arrival, 1 unknown");
            Must(Regole_ContaOra(rows, U(10, 0), U(11, 0), QualitaLettura.Valida) == new ConteggioOra(2, 1), "valid only: 2 arrival, 1 unknown");
            Must(Regole_ContaOra(rows, U(10, 5), U(10, 20), null) == new ConteggioOra(2, 1), "[10:05, 10:20): the end is excluded");
            Must(Regole_ContaOra(Array.Empty<Lettura>(), U(10, 0), U(11, 0), null) == new ConteggioOra(0, 0), "no readings, no counts");
        });

        check("CONTRACT v0.4.34 ora incerta nell'archivio: il confronto usa gli istanti esatti (un messaggio del primo secondo dopo il collegamento non sembra anteriore al collegamento)", () =>
        {
            var asm = Collector(root);
            var arrivo = T(root, "SwissFm.Collector.Acquisizione.Arrivo");
            var archType = T(root, "SwissFm.Collector.ArchivioDati.Archivio");
            var sensType = T(root, "SwissFm.Collector.Sensore");
            var decType = T(root, "SwissFm.Collector.ArchivioDati.DecisioneArrivo");
            var sensor = Activator.CreateInstance(sensType, "CO2-A", "CO2", "e/co2a", "v", "ppm", "INSTANT", 1, "", null, 300, null)!;
            var list = Array.CreateInstance(sensType, 1); list.SetValue(sensor, 0);
            var del = Delegate.CreateDelegate(decType, arrivo.GetMethod("DecidiConOra", BindingFlags.Public | BindingFlags.Static)!);
            string file = Path.Combine(Path.GetTempPath(), "v0434_" + Guid.NewGuid().ToString("N") + ".sqlite");
            try
            {
                using (var arch = (IDisposable)Activator.CreateInstance(archType, file, list, del)!)
                {
                    archType.GetMethod("Apri")!.Invoke(arch, null);
                    var reg = archType.GetMethod("Registra")!;
                    var conn = new DateTime(2026, 11, 20, 12, 0, 0, 400, DateTimeKind.Utc);
                    void Send(string value, DateTime at, DateTime? connected) => reg.Invoke(arch, new object?[] { "e/co2a", System.Text.Encoding.UTF8.GetBytes("{\"v\":" + value + "}"), at, false, null, connected });
                    Send("800", conn.AddMilliseconds(400), conn);      // 12:00:00.800: in the same second as the connection (12:00:00.400), 0.4 s after it
                    Send("810", conn.AddSeconds(30), conn);            // 30.0 s after: still inside the window
                    Send("820", conn.AddSeconds(31), conn);            // 31 s after: outside
                    Send("830", conn.AddSeconds(40), null);            // no connection known: not uncertain
                }
                using var c = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + file + ";Mode=ReadOnly");
                c.Open();
                using var k = c.CreateCommand(); k.CommandText = "SELECT valore_milli,qualita,motivo,ora_fonte FROM letture ORDER BY valore_milli";
                using var r = k.ExecuteReader();
                var rows = new List<string>(); while (r.Read()) rows.Add(r.GetInt64(0) + "/" + r.GetString(1) + "/" + r.GetString(2) + "/" + r.GetString(3));
                Must(string.Join(" ", rows) == "800000/SUSPECT/ORA_INCERTA/ARRIVO 810000/SUSPECT/ORA_INCERTA/ARRIVO 820000/VALID//ARRIVO 830000/VALID//ARRIVO", "rows: " + string.Join(" ", rows));
            }
            finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); foreach (string f in new[] { file, file + "-wal", file + "-shm" }) try { File.Delete(f); } catch (IOException) { } }
        });

        check("CONTRACT v0.4.34 identità dell'archivio: un GUID persistente sopravvive alla riapertura senza cambiare gli ID delle letture", () =>
        {
            var archType=T(root,"SwissFm.Collector.ArchivioDati.Archivio");
            var sensType=T(root,"SwissFm.Collector.Sensore");
            var sensors=Array.CreateInstance(sensType,0);
            string file=Path.Combine(Path.GetTempPath(),"v0434_id_"+Guid.NewGuid().ToString("N")+".sqlite");
            IDisposable? arch=null;
            try
            {
                arch=(IDisposable)Activator.CreateInstance(archType,new object?[]{file,sensors,null})!;
                archType.GetMethod("Apri")!.Invoke(arch,null);
                string first=(string)archType.GetProperty("Identificativo")!.GetValue(arch)!;
                arch.Dispose();arch=null;
                arch=(IDisposable)Activator.CreateInstance(archType,new object?[]{file,sensors,null})!;
                archType.GetMethod("Apri")!.Invoke(arch,null);
                string second=(string)archType.GetProperty("Identificativo")!.GetValue(arch)!;
                Must(Guid.TryParseExact(first,"D",out _)&&first==second,"stable identity: "+first+" / "+second);
                using var c=new Microsoft.Data.Sqlite.SqliteConnection("Data Source="+file+";Mode=ReadOnly");c.Open();
                using var k=c.CreateCommand();k.CommandText="SELECT COUNT(*) FROM letture";
                Must((long)k.ExecuteScalar()! ==0L,"no reading IDs were changed or created");
            }
            finally{arch?.Dispose();Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();foreach(string f in new[]{file,file+"-wal",file+"-shm"})try{File.Delete(f);}catch(IOException ex){Console.Error.WriteLine("cleanup: "+f+" not deleted ("+ex.Message+")");}}
        });

        check("CONTRACT v0.4.34 budget delle analisi: il contesto conta nel limite; mai budget negativo, sensore vuoto ammesso con residuo zero", () =>
        {
            var archType=T(root,"SwissFm.Collector.ArchivioDati.Archivio");
            var sensType=T(root,"SwissFm.Collector.Sensore");
            var decType=T(root,"SwissFm.Collector.ArchivioDati.DecisioneArrivo");
            var arrivo=T(root,"SwissFm.Collector.Acquisizione.Arrivo");
            var sensors=Array.CreateInstance(sensType,2);
            sensors.SetValue(Activator.CreateInstance(sensType,"LIMITE","Limite","e/limite","v","ppm","INSTANT",1,"",null,300,null),0);
            sensors.SetValue(Activator.CreateInstance(sensType,"VUOTO","Vuoto","e/vuoto","v","ppm","INSTANT",1,"",null,300,null),1);
            var del=Delegate.CreateDelegate(decType,arrivo.GetMethod("DecidiConOra",BindingFlags.Public|BindingFlags.Static)!);
            string file=Path.Combine(Path.GetTempPath(),"v0434_budget_"+Guid.NewGuid().ToString("N")+".sqlite");
            try
            {
                using var arch=(IDisposable)Activator.CreateInstance(archType,file,sensors,del)!;
                archType.GetMethod("Apri")!.Invoke(arch,null);
                var reg=archType.GetMethod("Registra")!;var start=U(10,0);
                for(int i=0;i<6;i++)reg.Invoke(arch,new object?[]{"e/limite",System.Text.Encoding.UTF8.GetBytes("{\"v\":"+(800+i)+"}"),start.AddMinutes(i),false,null,null});
                var serviceType=T(root,"SwissFm.Collector.Presentazione.ServizioAnalisi");
                var service=Activator.CreateInstance(serviceType,arch,null,null)!;
                var read=serviceType.GetMethod("LeggiTutte",BindingFlags.NonPublic|BindingFlags.Instance)!;
                object?[] Args(string code,long max)=>new object?[]{code,start.AddMinutes(1),start.AddMinutes(6),start.AddMinutes(6),false,CancellationToken.None,max};
                var exact=(System.Collections.ICollection)read.Invoke(service,Args("LIMITE",6))!;
                Must(exact.Count==6,"one context reading + five in the period fit an exact budget of six");
                Exception? error=null;try{read.Invoke(service,Args("LIMITE",5));}catch(TargetInvocationException ex){error=ex.InnerException;}
                Must(error?.GetType().Name=="TroppeLettureException"&&(long)error.GetType().GetProperty("Letture")!.GetValue(error)! == 6L&&(long)error.GetType().GetProperty("Massimo")!.GetValue(error)! == 5L,"six loaded against five are refused immediately: "+error);
                var empty=(System.Collections.ICollection)read.Invoke(service,Args("VUOTO",0))!;
                Must(empty.Count==0,"an empty following sensor is still allowed with zero budget");
            }
            finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();foreach(string f in new[]{file,file+"-wal",file+"-shm"})try{File.Delete(f);}catch(IOException ex){Console.Error.WriteLine("cleanup: "+f+" not deleted ("+ex.Message+")");}}
        });

        check("CONTRACT v0.4.34 limite delle analisi (15.3): 1 in corso, 8 in attesa, la nona attesa e' rifiutata; chi abbandona lascia la coda; chi esce libera il primo", () =>
        {
            var lim = T(root, "SwissFm.Collector.Presentazione.LimiteAnalisi");
            Must((int)lim.GetField("InEsecuzione")!.GetRawConstantValue()! == 1 && (int)lim.GetField("MaxInAttesa")!.GetRawConstantValue()! == 8 && (int)lim.GetField("SecondiRiprova")!.GetRawConstantValue()! == 5, "1 running, 8 waiting, Retry-After 5");
            var l = Activator.CreateInstance(lim)!;
            Task<bool> Enter(CancellationToken ct) => (Task<bool>)lim.GetMethod("Entra")!.Invoke(l, new object[] { ct })!;
            void Leave() => lim.GetMethod("Esci")!.Invoke(l, null);
            int Waiting() => (int)lim.GetProperty("InAttesa")!.GetValue(l)!;
            Must(Enter(CancellationToken.None).Result, "the first runs at once");
            var waiters = new List<Task<bool>>();
            var cts = new CancellationTokenSource();
            for (int i = 0; i < 8; i++) waiters.Add(Enter(i == 3 ? cts.Token : CancellationToken.None));
            Must(Waiting() == 8 && waiters.All(w => !w.IsCompleted), "8 are waiting");
            Must(!Enter(CancellationToken.None).Result, "the next one is refused at once (503)");
            Must(Waiting() == 8, "the refused one did not take a place");
            cts.Cancel();
            Must(SpinWait.SpinUntil(() => waiters[3].IsCanceled, 2000) && Waiting() == 7, "an abandoned request leaves the queue: " + Waiting());
            Must(Enter(CancellationToken.None).IsCompleted == false && Waiting() == 8, "its place can be taken by a new one");
            Leave();
            Must(SpinWait.SpinUntil(() => waiters.Count(w => w.IsCompletedSuccessfully) == 1, 2000), "leaving frees exactly one waiter");
        });

        check("CONTRACT v0.4.34 consensi in chiaro (15.4): password verso un altro computer e ascolto sulla rete, due consensi diversi, default falso, nessun segreto nella frase", () =>
        {
            var rd = T(root, "SwissFm.Collector.LettoreConfigurazione");
            string Cfg(string host, string user, string pass, bool tls, string listen, string extra) =>
                "{\"punto_di_raccolta\":{\"indirizzo\":\"" + host + "\",\"porta\":1883,\"utente\":\"" + user + "\",\"password\":\"" + pass + "\",\"tls\":" + (tls ? "true" : "false") + "},"
                + "\"ascolto\":{\"indirizzo\":\"" + listen + "\",\"porta\":8766,\"chiave\":\"chiave-di-prova-lunga-0123456789\"},"
                + "\"sensori\":[{\"codice\":\"S1\",\"nome\":\"S\",\"indirizzo\":\"a/b\",\"valore\":\"v\",\"unita\":\"ppm\",\"tipo\":\"INSTANT\"}],\"stime_occupanti\":[]" + extra + "}";
            List<string> Errors(string json)
            {
                var r = Call(rd, "Analizza", json, null, null)!;
                var cfg = r.GetType().GetField("Item1")!.GetValue(r) ?? throw new Exception("not valid: " + string.Join(" | ", (List<string>)r.GetType().GetField("Item2")!.GetValue(r)!));
                return (List<string>)Call(rd, "ControllaConsensi", cfg)!;
            }
            var passwordOnly=Call(rd,"Analizza",Cfg("localhost","","segretissima99",false,"localhost",""),null,null)!;
            var passwordErrors=(List<string>)passwordOnly.GetType().GetField("Item2")!.GetValue(passwordOnly)!;
            Must(passwordOnly.GetType().GetField("Item1")!.GetValue(passwordOnly) is null&&passwordErrors.Any(e=>e.Contains("punto_di_raccolta.utente")&&e.Contains("punto_di_raccolta.password"))&&!passwordErrors.Any(e=>e.Contains("segretissima99")),"password without user: refused, both fields named, no secret: "+string.Join(" | ",passwordErrors));
            var e1 = Errors(Cfg("192.0.2.7", "mario", "segretissima99", false, "localhost", ""));
            Must(e1.Count == 1 && e1[0].Contains("consenti_password_in_chiaro") && !e1[0].Contains("segretissima99") && !e1[0].Contains("mario"), "password to another computer without TLS: one sentence, no secret: " + string.Join("|", e1));
            Must(Errors(Cfg("192.0.2.7", "mario", "x", false, "localhost", ",\"consenti_password_in_chiaro\":true")).Count == 0, "with the consent");
            Must(Errors(Cfg("192.0.2.7", "mario", "x", true, "localhost", "")).Count == 0, "with TLS");
            Must(Errors(Cfg("localhost", "mario", "x", false, "localhost", "")).Count == 0 && Errors(Cfg("127.0.0.1", "mario", "x", false, "localhost", "")).Count == 0, "on this computer: nothing to consent");
            Must(Errors(Cfg("192.0.2.7", "", "", false, "localhost", "")).Count == 0, "no user and no password: nothing travels");
            var e2 = Errors(Cfg("localhost", "", "", false, "0.0.0.0", ""));
            Must(e2.Count == 1 && e2[0].Contains("consenti_ascolto_in_chiaro") && !e2[0].Contains("chiave-di-prova"), "listening on the network without the consent: " + string.Join("|", e2));
            Must(Errors(Cfg("localhost", "", "", false, "0.0.0.0", ",\"consenti_ascolto_in_chiaro\":true")).Count == 0, "with the consent");
            var both = Errors(Cfg("192.0.2.7", "mario", "x", false, "0.0.0.0", ""));
            Must(both.Count == 2, "the two consents are independent: " + both.Count);
            Must(Errors(Cfg("192.0.2.7", "mario", "x", false, "0.0.0.0", ",\"consenti_password_in_chiaro\":true")).Count == 1, "one consent does not give the other");
        });

        check("CONTRACT v0.4.34 nomi dei file (minacce B6) e celle (minacce B4): solo caratteri sicuri, nessun nome riservato di Windows, nessuna formula", () =>
        {
            var nf = T(root, "SwissFm.Collector.NomiFile");
            string S(string? c) => (string)Call(nf, "Sicuro", c)!;
            Must(S("CO2-SALA") == "CO2-SALA" && S("a/b") == "a_b" && S("c:d") == "c_d" && S("") == "sensore" && S(null) == "sensore", "usual codes");
            Must(S("CON") == "_CON" && S("nul") == "_nul" && S("NUL.x") == "_NUL.x" && S("COM1") == "_COM1" && S("lpt9.csv") == "_lpt9.csv" && S("COM10") == "COM10", "reserved names");
            Must(S(".hidden") == "_.hidden" && S("x...") == "x", "dots");
            Must(S(new string('a', 300)).Length == 100, "at most 100 characters");
            Must(S("è/é") == "___", "no accents, no slash");
            var used = new HashSet<string>();
            string U2(string c) => (string)Call(nf, "Univoco", c, used)!;
            Must(U2("a/b") == "a_b" && U2("a:b") == "a_b_2" && U2("a?b") == "a_b_3", "different codes with the same safe name stay different");
            var rap = T(root, "SwissFm.Collector.Presentazione.Rapporto");
            string C(string? s) => (string)Call(rap, "CellaSicura", s)!;
            Must(C("=SOMMA(1;1)") == "\"'=SOMMA(1;1)\"" && C("@x") == "'@x" && C("+cmd") == "'+cmd" && C("-cmd") == "'-cmd" && C("\tx") == "'\tx", "formulas get an apostrophe (and the quoting for «;»): " + C("=SOMMA(1;1)"));
            Must(C("-12.5") == "-12.5" && C("0.0") == "0.0" && C("42") == "42" && C("-3") == "-3", "numbers stay numbers");
            Must(C("sala") == "sala" && C("a;b") == "\"a;b\"" && C(null) == "" && C("dice \"x\"") == "\"dice \"\"x\"\"\"", "usual cells");
        });

        check("CONTRACT v0.4.34 modello rotto (minacce B2): la frase per la pagina non ha nomi di colonna, ne' di file, ne' il testo di un errore di sistema", () =>
        {
            var lm = T(root, "SwissFm.Collector.Modelli.LettoreModello");
            string Sd(string? s) => (string)Call(lm, "SenzaDettaglio", s)!;
            string full = "Nel file del modello non c'è la colonna «E_sys_kWh». Colonne trovate: DATE, SEGRETO_XYZ.";
            string s1 = Sd(full);
            Must(!s1.Contains("SEGRETO_XYZ") && !s1.Contains("E_sys_kWh") && !s1.Contains("Colonne trovate") && s1.Contains("colonna"), "no column names: " + s1);
            string s2 = Sd("Il file non si può leggere (Access to the path '/home/mario/x.csv' is denied.).");
            Must(!s2.Contains("/home/mario") && !s2.Contains("Access"), "no text of a system error: " + s2);
            Must(Sd(null) == "" && Sd("Il file è vuoto.") == "Il file è vuoto.", "a plain sentence is unchanged");
        });

        check("CONTRACT v0.4.34 servizio di ricezione fermato (aspnet 12): lo stato dice STOPPED con una frase, mai CONNECTED", () =>
        {
            var st = T(root, "SwissFm.Collector.Acquisizione.StatoCollegamento");
            var s = Activator.CreateInstance(st)!;
            string State() { var o = st.GetMethod("Istantanea")!.Invoke(s, null)!; return (string)o.GetType().GetProperty("state")!.GetValue(o)! + "|" + (string)o.GetType().GetProperty("sentence")!.GetValue(o)!; }
            st.GetMethod("Collegato")!.Invoke(s, null);
            Must(State().StartsWith("CONNECTED|"), "connected: " + State());
            st.GetMethod("Fermato")!.Invoke(s, null);
            var after = State();
            Must(after.StartsWith("STOPPED|") && after.Contains("si è fermato") && !after.Contains("Collegato al punto"), "stopped: " + after);
            st.GetMethod("Collegato")!.Invoke(s, null);
            Must(State().StartsWith("STOPPED|"), "a stopped service stays stopped: nothing arrives any more");
            var s2 = Activator.CreateInstance(st)!;
            var t = DateTime.UtcNow;
            st.GetMethod("Collegamento")!.Invoke(s2, new object[] { t });
            Must((DateTime?)st.GetProperty("CollegatoDalUtc")!.GetValue(s2) == t, "the instant of the connection is kept");
        });

        check("CONTRACT v0.4.34 SwissFM Geo (15.2): una seconda lettura RIFIUTATA troppo vicina a una RIFIUTATA non si scrive (too_close), una valida vicina a una rifiutata si scrive", () =>
        {
            using var s = new V0430Checks1.Scene(root);
            long co2 = s.Point("CO2-1"); s.Bind(co2, "e/s/co2", "", 60);
            var t0 = DateTime.UtcNow.AddHours(-2); t0 = new DateTime(t0.Ticks - t0.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
            string Iso2(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", Inv);
            LiveIngestResult In(double v, DateTime at) => s.Live.Ingest("e/s/co2", V0430Checks1.B(V0430Checks1.Msg(v, at)), DateTime.UtcNow);
            var r = In(-5, t0); Must(r is { Stored: 1 }, "first rejected (negative ppm) is written: " + r);
            r = In(-6, t0.AddSeconds(20)); Must(r is { Stored: 0, TooClose: 1 }, "second rejected 20 s later with a minimum of 60: left out: " + r);
            r = In(-7, t0.AddSeconds(-20)); Must(r is { Stored: 0, TooClose: 1 }, "second rejected 20 s earlier: left out: " + r);
            r = In(640, t0.AddSeconds(30)); Must(r is { Stored: 1 }, "a VALID reading close to a rejected one is kept (rule of v0.4.30): " + r);
            r = In(-8, t0.AddSeconds(100)); Must(r is { Stored: 1 }, "a rejected one 100 s from the first and 70 s from the valid one (both farther than 60 s) is written: " + r);
            var rows = s.Samples(co2);
            Must(rows.Count == 3 && rows[0].Quality == "REJECTED" && rows[1] == (Iso2(t0.AddSeconds(30)), 640000, "VALID") && rows[2].Quality == "REJECTED", "what is in the channel: " + string.Join(" ", rows));
            var c = DiagnosticsChecks.Tree(s.Status.Snapshot()).GetProperty("counters");
            Must(c.GetProperty("too_close").GetInt64() == 2 && c.GetProperty("stored").GetInt64() == 3, "counters: " + c);
        });
    }

    private static ConteggioOra Regole_ContaOra(Lettura[] rows, DateTime from, DateTime to, QualitaLettura? q) => (ConteggioOra)typeof(Lettura).Assembly.GetType("SwissFm.Analisi.Utilita")!.GetMethod("ContaOra", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object?[] { rows, from, to, q })!;
    private static object Tuple2s(object t) => t;
}
