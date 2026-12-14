using System.Text.Json;
using SwissFm.Application;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.19 · "Da approvare" read page after page from the last line seen (`after` = the `next` of the previous page):
/// every line once, none skipped when lines already seen are approved meanwhile, keys that were not made by the server refused.
/// </summary>
static class V0419Checks6
{
    public static void Run(Action<string,Action> check,string root)
    {
        static JsonElement Page(OperationsService ops,Actor a,long pid,string kind,string? after,int size=20,int page=1)=>Tree(ops.Approvals(a,pid,kind,page,size,after));
        static List<long> Ids(JsonElement p)=>p.GetProperty("items").EnumerateArray().Select(i=>i.GetProperty("id").GetInt64()).ToList();
        static string? Next(JsonElement p)=>p.GetProperty("next").ValueKind==JsonValueKind.String?p.GetProperty("next").GetString():null;

        check("V0419-6 APPROVALS after the last line seen: 57 invoices and 57 budgets in pages of 20 give every line once, in the order of Oggi",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);
            // several invoices share a date: the id breaks the tie, as in the ORDER BY
            for(int i=1;i<=57;i++)w.Invoice(i%2==0?w.B1:w.B2,"PUL",$"2026-0{1+i%5}-{10+i%7:00}",1000+i,status:"PENDING");
            for(int i=1;i<=57;i++)w.Sql("INSERT INTO fm_budget_lines_v030(portfolio_id,building_id,fiscal_year,cost_type,service_code,amount_rappen,status,evidence_ref,created_by,created_at) VALUES(@p0,@p1,2026,'OPEX',NULL,@p2,'DRAFT','prova',@p3,'2026-01-01T00:00:00Z')",
                w.Pid,i%2==0?w.B1:(object)DBNull.Value,i*100,w.Admin.Id);
            foreach(var kind in new[]{"invoices","budgets"})
            {
                var byOffset=Ids(Page(ops,w.Manager,w.Pid,kind,null,100));Must(byOffset.Count==57,kind+": 57 lines in one page of 100");
                var seen=new List<long>();var befores=new List<long>();string? after=null;int pages=0;
                while(true)
                {
                    var p=Page(ops,w.Manager,w.Pid,kind,after);pages++;
                    Must(p.GetProperty("total").GetInt64()==57,kind+": total stays 57");befores.Add(p.GetProperty("before").GetInt64());
                    seen.AddRange(Ids(p));after=Next(p);
                    Must(p.GetProperty("has_more").GetBoolean()==(after is not null),kind+": has_more and next agree");
                    if(after is null)break;Must(pages<10,kind+": the walk ends");
                }
                Must(pages==3&&seen.Count==57&&seen.Distinct().Count()==57,kind+": 3 pages, 57 lines, none twice. Got "+pages+" pages, "+seen.Count+" lines");
                Must(seen.SequenceEqual(byOffset),kind+": the same order as the list read in one go");
                Must(string.Join(",",befores)=="0,20,40",kind+": the lines ahead of each page are counted (righe 1, 21, 41). Got "+string.Join(",",befores));
                // the first page by number and the first page by key are the same page, with the same key to go on
                var first=Page(ops,w.Manager,w.Pid,kind,null);Must(Next(first)==Next(Page(ops,w.Manager,w.Pid,kind,null,20,1)),kind+": page 1 gives the key of page 2");
            }
        });

        check("V0419-6 APPROVALS: lines approved by someone else between two pages are not followed by skipped lines",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);
            for(int i=1;i<=57;i++)w.Invoice(w.B1,"PUL",$"2026-03-{1+i%20:00}",500+i,status:"PENDING");
            var all=Ids(Page(ops,w.Manager,w.Pid,"invoices",null,100));
            var gone=new HashSet<long>();var seen=new List<long>();string? after=null;int pages=0;
            while(true)
            {
                var p=Page(ops,w.Manager,w.Pid,"invoices",after);pages++;var ids=Ids(p);seen.AddRange(ids);after=Next(p);
                if(after is null||pages>10)break;
                // another user verifies five lines of the page just read, and one line not yet seen
                foreach(long id in ids.Take(5))gone.Add(id);
                long ahead=all.First(x=>!seen.Contains(x)&&!gone.Contains(x));gone.Add(ahead);
                foreach(long id in gone)w.Sql("UPDATE fm_documents SET verification_status='VERIFIED' WHERE id=@p0",id);
                var next=Page(ops,w.Manager,w.Pid,"invoices",after);
                Must(next.GetProperty("before").GetInt64()==seen.Count(x=>!gone.Contains(x)),"the lines ahead of the next page are the ones seen and still waiting");
            }
            var missing=all.Where(x=>!seen.Contains(x)&&!gone.Contains(x)).ToList();
            Must(missing.Count==0,"no line skipped; missing: "+string.Join(",",missing));
            Must(seen.Distinct().Count()==seen.Count,"no line twice");
            // the same walk by page number skips exactly the lines that moved up (the defect of v0.4.18), proving the case is real
            using var w2=new World(root);var ops2=new OperationsService(w2.Db);
            for(int i=1;i<=57;i++)w2.Invoice(w2.B1,"PUL",$"2026-03-{1+i%20:00}",500+i,status:"PENDING");
            var p1=Ids(Page(ops2,w2.Manager,w2.Pid,"invoices",null));var expected=Ids(Page(ops2,w2.Manager,w2.Pid,"invoices",null,20,2));
            foreach(long id in p1.Take(5))w2.Sql("UPDATE fm_documents SET verification_status='VERIFIED' WHERE id=@p0",id);
            var byNumber=Ids(Page(ops2,w2.Manager,w2.Pid,"invoices",null,20,2));
            Must(expected.Take(5).All(x=>!byNumber.Contains(x)),"by page number five lines are skipped (the old way, kept for compatibility)");
            var afterFirst=Ids(Page(ops2,w2.Manager,w2.Pid,"invoices",OperationsService.ApprovalKey("invoices",
                Tree(ops2.Approvals(w2.Manager,w2.Pid,"invoices",1,100)).GetProperty("items").EnumerateArray().First(i=>i.GetProperty("id").GetInt64()==p1[^1]).GetProperty("document_date").GetString()!,p1[^1])));
            Must(afterFirst.Take(20).SequenceEqual(expected),"by key, page 2 starts with the line after the last one seen");
        });

        check("V0419-6 APPROVALS: page keys not made by the server, made for another list, or given with a page number are refused in words",()=>
        {
            using var w=new World(root);var ops=new OperationsService(w.Db);
            for(int i=1;i<=25;i++)w.Invoice(w.B1,"PUL","2026-02-02",700+i,status:"PENDING");
            var key=Next(Page(ops,w.Manager,w.Pid,"invoices",null))!;Must(key.Length>0,"a key to go on");
            foreach(var bad in new[]{"abc","a,b","%%%",new string('A',121),"",OperationsService.ApprovalKey("budgets","",5),OperationsService.ApprovalKey("invoices","31.12.2026",5),
                OperationsService.ApprovalKey("invoices","2026-02-02",-1),OperationsService.ApprovalKey("invoices","2026-02-02;drop",5),key+"x"})
            {
                var e=Throws<ArgumentException>(()=>ops.Approvals(w.Manager,w.Pid,"invoices",1,20,bad));
                Must(e.Message.StartsWith("Punto da cui continuare l'elenco non valido",StringComparison.Ordinal),"bad key "+bad+": "+e.Message);
            }
            Throws<ArgumentException>(()=>ops.Approvals(w.Manager,w.Pid,"invoices",2,20,key));
            Throws<UnauthorizedAccessException>(()=>ops.Approvals(w.Outsider,w.Pid,"invoices",1,20,key));
            // a key whose line has been approved meanwhile still works: it is a place in the order, not a line that must exist
            w.Sql("UPDATE fm_documents SET verification_status='VERIFIED'");
            var p=Page(ops,w.Manager,w.Pid,"invoices",key);Must(p.GetProperty("total").GetInt64()==0&&Ids(p).Count==0&&Next(p) is null,"nothing left, no error");
        });
    }
}
