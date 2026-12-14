using System.Text.Json;
using SwissFm.Application;

static class V044415Checks
{
    public static void Run(Action<string,Action> check)
    {
        bool Valid(string json,long after,long last,bool more=false,int limit=2,bool legacy=false)
        {
            using var doc=JsonDocument.Parse(json);
            return CollectorPageContract.Valid(doc.RootElement,after,last,more,limit,legacy);
        }
        void Test(string name,bool expected,string rows,long after,long last,bool more=false,int limit=2,bool legacy=false)
            =>check("V044415 PAGE "+name,()=>{if(Valid(rows,after,last,more,limit,legacy)!=expected)throw new Exception("contratto cursore");});
        Test("valid gaps",true,"[{\"id\":2},{\"id\":8}]",1,8,true);
        Test("duplicate",false,"[{\"id\":2},{\"id\":2}]",1,2);
        Test("reverse",false,"[{\"id\":8},{\"id\":2}]",1,2);
        Test("old row",false,"[{\"id\":1}]",1,1);
        Test("missing id",false,"[{}]",1,2);
        Test("phantom cursor",false,"[{\"id\":2}]",1,9);
        Test("empty jump",false,"[]",1,9);
        Test("empty continuation",false,"[]",1,1,true);
        Test("short continuation",false,"[{\"id\":2}]",1,2,true);
        Test("oversize",false,"[{\"id\":2},{\"id\":3},{\"id\":4}]",1,4);
        Test("empty stable",true,"[]",1,1);
        Test("legacy rewind",true,"[]",8,2,legacy:true);
        Test("identified rewind",false,"[]",8,2);
        Test("fractional ID",false,"[{\"id\":2.5}]",1,2);
    }
}
