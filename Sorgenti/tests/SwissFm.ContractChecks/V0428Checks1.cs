using System.Net;
using System.Text;
using SwissFm.Application;
using SwissFm.Geo;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.28 · server hardening: the federal client translates its failures (503/502/429), users can be switched off and a portfolio taken away
/// from the command line, the last active administrator stays, and failed logins, blocks and refusals leave one throttled row without a password.
/// </summary>
static class V0428Checks1
{
    private sealed class Net:HttpMessageHandler
    {
        public Func<CancellationToken,Task<HttpResponseMessage>> Answer=_=>throw new InvalidOperationException("no answer");
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)=>Answer(cancellationToken);
    }
    private static HttpResponseMessage Json(string body)=>new(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")};
    private static RegistryException Registry(FederalReaClient client,long egid)
    {
        try{client.FindAsync(egid).GetAwaiter().GetResult();}
        catch(RegistryException ex){Must(ex.Message.Length>20,"a sentence is expected");return ex;}
        catch(Exception other){throw new Exception("Expected RegistryException, got "+other.GetType().Name+": "+other.Message);}
        throw new Exception("Expected RegistryException, nothing was thrown");
    }
    private static FederalReaClient Client(Net net)=>new(new HttpClient(net),"ufficio@example.ch");

    public static void Run(Action<string,Action> check,string root)
    {
        check("v0.4.28 FederalReaClient: no answer in 8 s = 503, unreachable = 503, broken JSON = 502, wrong shape = 502, 600 KB = 502, HTTP 500 = 502",()=>
        {
            var net=new Net();var client=Client(net);
            net.Answer=async ct=>{await Task.Delay(Timeout.Infinite,ct);return Json("{}");};
            var slow=Registry(client,1);Must(slow.Status==503&&slow.Message.Contains("8 secondi"),"timeout: "+slow.Status+" "+slow.Message);
            net.Answer=_=>throw new HttpRequestException("down");
            Must(Registry(client,2).Status==503,"unreachable is 503");
            net.Answer=_=>Task.FromResult(Json("{"));
            Must(Registry(client,3).Status==502,"broken JSON is 502, not a 400 of the user");
            net.Answer=_=>Task.FromResult(Json("{\"x\":1}"));
            Must(Registry(client,4).Status==502,"wrong shape is 502");
            net.Answer=_=>Task.FromResult(Json("{\"results\":[\""+new string('a',600_000)+"\"]}"));
            Must(Registry(client,5).Status==502,"too large is 502");
            net.Answer=_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            Must(Registry(client,6).Status==502,"HTTP error is 502");
        });
        check("v0.4.28 FederalReaClient: the 16th lookup in a minute is 429 (RegistryException), the contact sentence names SWISSFM_CONTACT, a caller's cancel stays a cancel",()=>
        {
            var net=new Net{Answer=_=>Task.FromResult(Json("{\"results\":[]}"))};var client=Client(net);
            for(int i=1;i<=15;i++)client.FindAsync(1000+i).GetAwaiter().GetResult();
            var limit=Registry(client,2000);Must(limit.Status==429,"local limit is 429: "+limit.Status);
            var noContact=Throws<InvalidOperationException>(()=>new FederalReaClient(new HttpClient(net),"").FindAsync(5).GetAwaiter().GetResult());
            Must(noContact.Message.Contains("SWISSFM_CONTACT"),"sentence: "+noContact.Message);
            using var gone=new CancellationTokenSource();gone.Cancel();
            net.Answer=async ct=>{await Task.Delay(Timeout.Infinite,ct);return Json("{}");};
            Throws<OperationCanceledException>(()=>Client(net).FindAsync(7,gone.Token).GetAwaiter().GetResult());
        });
        check("v0.4.28 users: disable ends the sessions and the login at once, enable brings it back; the last active ADMIN cannot be disabled",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var auth=new AuthService(w.Db);
            var session=auth.Login("anna","Secure!ManagerPassword2026")??throw new Exception("login before");
            Must(auth.FromCookie(session.Token) is not null,"session valid before");
            var off=auth.SetUserDisabled(w.Manager.Id,true,"cli=t@m; cmd=--disable-user anna");
            Must(off.Changed&&off.Username=="anna","disabled");
            Must(auth.FromCookie(session.Token) is null,"the session is gone at once");
            Must(auth.Login("anna","Secure!ManagerPassword2026") is null,"no login while disabled");
            Must(!auth.SetUserDisabled(w.Manager.Id,true).Changed,"disabling twice is a no-change");
            Must(w.Count("SELECT count(*) FROM fm_net_sessions WHERE user_id=@p0",w.Manager.Id)==0,"no session rows left");
            Must(auth.SetUserDisabled(w.Manager.Id,false).Changed,"enabled");
            Must(auth.Login("anna","Secure!ManagerPassword2026") is not null,"login again after enable");
            var last=Throws<InvalidOperationException>(()=>auth.SetUserDisabled(w.Admin.Id,true));
            Must(last.Message.Contains("ultimo amministratore"),"sentence: "+last.Message);
            long second=auth.CreateUser("ada","Secure!SecondAdminPassword2026","ADMIN",null,Array.Empty<long>(),true);
            Must(auth.SetUserDisabled(w.Admin.Id,true).Changed,"a second ADMIN makes the first removable");
            Throws<InvalidOperationException>(()=>auth.SetUserDisabled(second,true));
            Throws<KeyNotFoundException>(()=>auth.SetUserDisabled(9999,true));
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_USER_DISABLE' AND outcome LIKE '%cmd=--disable-user anna%'")==1,"the disable event carries who ran it");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_USER_ENABLE'")==1,"enable event");
        });
        check("v0.4.28 users: revoke-portfolio is the mirror of grant (a user sees nothing of it afterwards); an unknown portfolio or a repeat changes nothing",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var auth=new AuthService(w.Db);
            var r=auth.RevokePortfolio(w.Manager.Id,w.Pid,"cli=t@m; cmd=--revoke-portfolio anna 1");
            Must(r.Removed&&r.Total==0&&r.Role=="MANAGER","removed: "+r);
            using(var c=w.Db.Read())Must(!AuthService.CanPortfolio(c,null,w.Manager,w.Pid),"no access after the revoke");
            Must(!auth.RevokePortfolio(w.Manager.Id,w.Pid).Removed,"a repeat changes nothing");
            Must(!auth.RevokePortfolio(w.Manager.Id,9999).Removed,"unknown portfolio changes nothing");
            Throws<ArgumentException>(()=>auth.RevokePortfolio(w.Manager.Id,0));
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_PORTFOLIO_REVOKE' AND outcome LIKE 'OK;cli=t@m%'")==1,"one revoke event with the operator");
            auth.GrantPortfolios("anna",new[]{w.Pid},false);
            Must(auth.RevokePortfolio(w.Manager.Id,w.Pid).Total==0,"grant then revoke");
        });
        check("v0.4.28 command line: the Windows user and the machine are written to the event of each command that changes users",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var auth=new AuthService(w.Db);
            string via=AuthService.CliVia("--add-user mara MANAGER 1");
            Must(via.Contains(Environment.UserName)&&via.Contains(Environment.MachineName)&&via.Contains("--add-user mara"),"via: "+via);
            long id=auth.CreateUser("mara","Secure!MaraPassword2026","MANAGER",null,new[]{w.Pid},false,via);
            auth.GrantPortfolios("mara",new[]{w.Other},false,via);
            auth.ResetExisting(id,"Secure!MaraNewPassword2026",via);
            auth.SetDisplayNameCli("mara","Mara Rossi",via);
            foreach(string ev in new[]{"NET_USER_CREATE","NET_PORTFOLIO_GRANT","NET_RESET_PASSWORD","NET_DISPLAY_NAME"})
                Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event=@p0 AND outcome LIKE '%cli=%@%cmd=%'",ev)>=1,ev+" lacks the operator");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE outcome LIKE '%Secure!%'")==0,"no password in the log");
        });
        check("v0.4.28 security log: failed login, block and refusal are written once a minute per user/route, with the reason and no password",()=>
        {
            using var w=new DiagnosticsChecks.World(root);var auth=new AuthService(w.Db);
            for(int i=0;i<5;i++)auth.RecordLoginFailure("anna");
            auth.RecordLoginFailure("nessuno");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_LOGIN_FAIL' AND outcome='user=anna; reason=BAD_PASSWORD' AND actor_user_id=@p0",w.Manager.Id)==1,"one row for anna, reason and actor");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_LOGIN_FAIL' AND outcome='user=nessuno; reason=UNKNOWN_USER' AND actor_user_id IS NULL")==1,"unknown user, no actor");
            auth.RecordLoginBlocked("anna","BLOCKED");auth.RecordLoginBlocked("anna","BLOCKED");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_LOGIN_BLOCK' AND outcome='user=anna; reason=BLOCKED'")==1,"one block row");
            auth.SetUserDisabled(w.Analyst.Id,true);auth.RecordLoginFailure("lea");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE outcome='user=lea; reason=USER_DISABLED'")==1,"disabled reason");
            auth.RecordLoginFailure("X; DROP");   // not a valid name: nothing is written
            for(int i=0;i<5;i++)auth.RecordDenied(w.Analyst,"POST","/api/fm/orders","FORBIDDEN");
            auth.RecordDenied(w.Analyst,"POST","/api/fm/budgets","FORBIDDEN");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE event='NET_DENIED' AND actor_user_id=@p0",w.Analyst.Id)==2,"one row per route");
            Must(w.Count("SELECT count(*) FROM fm_security_events WHERE outcome LIKE '%DROP%'")==0,"invalid names are not logged");
            for(int i=0;i<300;i++)auth.RecordLoginFailure("u"+i.ToString("000"));
            Must(w.Count("SELECT count(*) FROM fm_security_events")<=140,"the global cap keeps the table small: "+w.Count("SELECT count(*) FROM fm_security_events"));
        });
    }
}
