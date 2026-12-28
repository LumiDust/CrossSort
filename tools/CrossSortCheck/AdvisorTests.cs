using System.Net;
using System.Text;
using System.Text.Json;
using CrossSort;
using Stack=CrossSort.Stack;

internal static class AdvisorTests
{
    internal static void Run(Action<bool,string> test)
    {
        const string first="3000001234567",second="3000009876543";
        string[] roster=[first,second];
        static ItemFacts Metadata(uint id)=>id==71?
            new(id,"绿染剂",1,999,false,55,0,0,false,1,false,0,0,13,LiveGroup:7):
            new(id,"某种魔晶石",1,999,false,58,0,0,false,1,false,0,0,315,LiveGroup:20);
        var o=SortingPresets.Automatic();
        o.Normalize();
        o.Rules[101]=new(99,Quality.HqFirst,true,true,4);
        var inventory=new List<Store>{
            new("bag","背包",[new Stack(71,false,20,999,7),null,null,null,null,null],DateTime.Now),
            new(first,"甲仓",[new Stack(72,false,2,999,20),null,null,null],DateTime.Now),
            new(second,"乙仓",[null,null,null,null],DateTime.Now),
            new("bird","陆行鸟鞍囊",[null,null,null,null],DateTime.Now)};
        AdviceContext Analyze(string text,Options? options=null,ShelfProposal? draft=null)=>
            new(options??o,inventory,draft??new(),text,roster);
        static Plan Plan(List<Store> input,Options rules)=>Planner.Build(input,rules,id=>Metadata(id).Name,Metadata);
        var original=JsonSerializer.Serialize(o);
        var named=Analyze("新建「幻化收藏」染料、绝武和魂武放到鸟包；雇员2收纳HQ名称包含药水");
        named.Local();
        test(named.Choices.Count==2 && named.Choices[0].Rule is {Name:"幻化收藏",Dyes:true,Ultimate:true} mixed &&
            mixed.Subs.Contains(361) && named.Choices[1].Rule is {Grade:1,Contains:"药水"} &&
            named.Choices[1].Target==second,"advisor named multi-source group, destination first and HQ filters");
        var c=Analyze("把染料和绝武放到鸟包；魔晶石 → 乙仓；名称包含请柬放到雇员1");
        c.Local();
        test(c.Choices.Count==3 && c.Choices[0].Rule is {Dyes:true,Ultimate:true} && c.Choices[0].Target=="bird" &&
             c.Choices[1].Target==second && c.Choices[2].Rule is {Contains:"请柬",All:true},
            "advisor local clauses produce an editable group, route and keyword rule");
        c.Choices[2].Selected=false;
        var preview=c.Calculate(Plan,Metadata);
        test(preview.Report.Forecast && preview.Report.Source.Result["bird"].Any(x=>x?.Id==71) &&
            preview.Report.Source.Result[second].Any(x=>x?.Id==72) && original==JsonSerializer.Serialize(o),
            "advisor reclassifies stock for a real forecast without mutating saved settings");
        var copy=SortingPresets.Copy(o);
        c.Choices[2].Selected=true;
        test(!c.Apply(copy,preview) && copy.CustomGroups().Count()==0,"advisor cannot save a preview for an earlier selection");
        c.Choices[2].Selected=false;
        test(c.Apply(copy,preview) && copy.CustomGroups().Count()==1 && copy.Rules[101].Pin==4 &&
             copy.PrimaryOf(copy.Classify(Metadata(71),false))=="bird" && !copy.Recommended(c.Choices[1].Group),
             "advisor selective apply saves only chosen changes and preserves bag pins");
        var changed=SortingPresets.Copy(o);changed.AssignDepot(20,first);
        test(!c.Apply(changed,preview) && changed.PrimaryOf(20)==first,"advisor stale preview cannot overwrite a later edit");
        var nested=Analyze("魔晶石放到雇员2",changed);nested.Local();
        test(nested.Choices.Count==0 && nested.Skipped.Count==1,"advisor inherited manual group is protected");
        var manual=SortingPresets.Copy(o);
        var earlier=Analyze("");var later=Analyze("");
        const string routes="""{"suggestions":[{"group":20,"target":"R1"},{"group":15,"target":"bird"}]}""";
        earlier.Parse(routes);later.Parse(routes);
        earlier.Choices[0].Move(second);earlier.Choices[1].Selected=false;
        later.KeepEdits(earlier);
        var edited=later.Calculate(Plan,Metadata);
        test(edited.Rules.PrimaryOf(20)==second && edited.Rules.ManualRoute(20) &&
            edited.Rules.PrimaryOf(15)=="auto","advisor reanalysis keeps manual corrections and declined rows");
        var failed=later.Calculate((s,r)=>new(s.ToDictionary(store=>store.Key,store=>store.Slots),["预览未应用，空间不足"]),Metadata);
        test(!later.Apply(manual,failed) && manual.PrimaryOf(20)=="auto","advisor cannot apply an invalid capacity plan");
        manual.SetDestinations(20,[first,second]);
        manual.RemoveFromStore(15,second);
        manual.AssignItem(72,15);
        var pending=new ShelfProposal();pending.Place(12,first);
        var locked=Analyze("",manual,pending);
        test(locked.Parse("""{"suggestions":[{"group":20,"target":"bird"},{"group":15,"target":"R2"},{"group":12,"target":"bird"},{"group":7,"target":"bag"}]}""") &&
            locked.Choices.Count==0 && locked.Skipped.Count==4,
            "advisor preserves overflow, exclusions, pending picks and no implicit bag targets");
        test(locked.Parse("""{"suggestions":[{"target":"bird","name":"稀有染剂","sources":["成品染剂"],"quality":"HQ","without":"白"},{"group":21,"target":"R1"}]}""") &&
            locked.Choices.Count==2 && locked.Choices[0].Rule is {Grade:1,Without:"白"},"advisor accepts only typed changes");
        var trial=locked.Calculate(Plan,Metadata);
        test(trial.Rules.Recommended(21) && trial.Rules.PrimaryOf(12)==first && trial.Rules.ItemGroups[72]==15 &&
            trial.Rules.Destinations(20).SequenceEqual(roster) && trial.Rules.Avoids(15,second),
            "advisor retains manual draft while marking automatic routes separately");
        var generated=copy.Classify(Metadata(71),false);
        copy.AssignDepot(7,second);
        test(generated>=1000 && copy.Classify(Metadata(71),false)!=generated,
            "advisor rules yield to manual preset changes even for new items");
        copy.SetPrimary(7,"auto");copy.PreferItem(71,first);
        test(copy.Classify(Metadata(71),false)!=generated,"advisor rules yield to per-item destinations");
        var custom=SortingPresets.Copy(o);
        int id=custom.AddClass(new(){Preset=false,Dyes=true,Name="已有染剂组"},first);
        var overlap=Analyze("把染料与魂武放到鸟包",custom);overlap.Local();
        test(overlap.Choices.Count==1 && overlap.Calculate(Plan,Metadata).Rules.Classify(Metadata(71),false)==id,
            "advisor groups keep existing custom matches first");
        test(overlap.Choices[0].Protected==1 && overlap.Choices[0].Hits==0,"advisor reports manual conflict impact");
        test(overlap.Choices[0].Conflicts.Single().Key.Contains("已有染剂组"),
            "advice detail identifies the winning custom category");
        var exception=SortingPresets.Copy(o);
        exception.PreferItem(71,first);
        var conflict=Analyze("染料和绝武放到鸟包",exception);
        conflict.Local();conflict.Calculate(Plan,Metadata);conflict.Calculate(Plan,Metadata);
        test(conflict.Choices[0].Conflicts.GetValueOrDefault("单品指定仓库")==1 &&
            exception.HomeFor(71)==first,"advice detail recomputation preserves manual item override and does not double count");
        conflict.Choices[0].Selected=false;conflict.Calculate(Plan,Metadata);
        test(conflict.Choices[0].Conflicts.Count==0,"advice detail clears declined suggestions");
        custom.Classes[id].AfterPreset=true;
        var overflow=Analyze("染料和绝武放到鸟包",custom);overflow.Local();
        var kept=overflow.Calculate(Plan,Metadata).Rules;
        var dye=inventory[0].Slots[0]!;
        test(kept.Classify(Metadata(71),false)<1000 && kept.SupplementGroups(dye,Metadata(71)).Contains(id),
            "advisor respects manually configured supplements");
        var text=SortingPresets.Export(preview.Rules,roster,true);
        test(!text.Contains("Endpoint") && !text.Contains("Secret") && text.Contains("RespectManual"),
            "advisor presets retain conflict policy without API configuration");
        var bad=Analyze("");
        test(!bad.Parse("""{"suggestions":[{"target":"R1","delete":true}]}""") &&
            !bad.Parse("""{"suggestions":[{"target":"R1","target":"R2"}]}""") &&
            !bad.Parse("""{"suggestions":[null]}""") &&
            bad.Parse("""{"suggestions":[{"name":"所有物品","target":"R1"},{"group":20,"target":"made-up"}]}""") &&
            bad.Choices.Count==0,"advisor rejects unknown writes, duplicate properties, null rows, unrestricted match and invented stores");
        var masked=Analyze("染料给甲仓 魔晶石给乙仓 "+second);
        string payload=masked.Payload(inventory);
        test(!payload.Contains("甲仓") && !payload.Contains("乙仓") && !payload.Contains(second) && !payload.Contains(first) &&
            !payload.Contains("绿染剂") && payload.Contains("R1") && payload.Contains("R2"),
            "advisor only sends anonymous counts and redacted input");
        test(payload.Contains("\"code\":\"bag\",\"canTarget\":false") &&
            Analyze("魔晶石放到背包").Payload(inventory).Contains("\"code\":\"bag\",\"canTarget\":true"),
            "advisor can consider bag stock without implicitly enabling bag assignments");
        var transit=SortingPresets.Copy(o);transit.TransitOnly=true;
        test(!Analyze("魔晶石放到背包",transit).Payload(inventory).Contains("\"code\":\"bag\""),
            "advisor omits the bag in transit-only mode");
        var fallback=Analyze("魔晶石放到雇员2");
        test(fallback.Review(new("","接口超时")).Contains("本地解析") && fallback.Choices.Single().Target==second &&
            fallback.Review(new("not json","")).Contains("本地解析") && fallback.Choices.Single().Target==second &&
            Analyze("").Review(new("","接口超时")).Contains("本地草案"),"advisor can recover locally from failed or malformed responses");
        CheckHttp(test).GetAwaiter().GetResult();
    }

    private sealed class MockHttp:HttpMessageHandler
    {
        internal HttpStatusCode Code=HttpStatusCode.OK;
        internal string Body="",Address="",Header="",Session="",UserAgent="";
        internal string? Result;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            Body=request.Content==null?"":await request.Content.ReadAsStringAsync(cancel);
            Session=request.Headers.TryGetValues("x-opencode-session",out var ids)?ids.Single():"";
            UserAgent=request.Headers.UserAgent.ToString();
            Address=request.RequestUri!.AbsoluteUri;
            Header=request.Headers.Authorization?.ToString()??"";
            var json=Result??JsonSerializer.Serialize(new{choices=new[]{new{message=new{content="{\"suggestions\":[]}"}}}});
            return new(Code){Content=new StringContent(Code==HttpStatusCode.OK?json:"sensitive upstream details",Encoding.UTF8)};
        }
    }
    private static async Task CheckHttp(Action<bool,string> test)
    {
        static bool Invalid(string url)
        {
            try{AdvisorSettings.Address(url);return false;}catch(InvalidOperationException){return true;}
        }
        test(AdvisorSettings.Address("http://127.0.0.1:11434/v1/")=="http://127.0.0.1:11434/v1/chat/completions" &&
            AdvisorSettings.Address("https://example.com")=="https://example.com/v1/chat/completions" &&
            Invalid("http://public.example/v1") && Invalid("file:///x") && Invalid("https://a:test@x.com") &&
            Invalid("https://example.org?key=x"),"advisor rejects unsafe endpoints and permits loopback models");
        const string dummy="local-only-dummy-credential";
        var settings=AdvisorSettings.Create(new(),true,"https://example.org/v1","dummy-model",dummy,false);
        var loaded=JsonSerializer.Deserialize<AdvisorSettings>(JsonSerializer.Serialize(settings))!;
        bool refused=false;
        try{AdvisorSettings.Create(loaded,true,"https://another.example.org","x","",false);}
        catch(InvalidOperationException){refused=true;}
        test(loaded.ReadKey()==dummy && !JsonSerializer.Serialize(settings).Contains(dummy) && refused &&
            AdvisorSettings.Create(loaded,true,loaded.Endpoint,"x","",true).Secret=="",
            "advisor encrypted key persists for this endpoint only and can be removed");
        using var handler=new MockHttp();
        using var http=new HttpClient(handler);
        var client=new AdvisorClient(http);
        test(AdvisorProvider.All.Select(p=>p.Name).Distinct().Count()==AdvisorProvider.All.Length &&
            AdvisorProvider.All.All(p=>AdvisorProvider.Find(AdvisorSettings.Address(p.BaseUrl))==p &&
                new Uri(AdvisorProvider.ModelsAddress(p.BaseUrl)).Authority==new Uri(p.BaseUrl).Authority &&
                (new Uri(p.BaseUrl).IsLoopback || p.Models.Length>0)),"advisor provider shortcuts round-trip and retain the same host");
        test(AdvisorProvider.ModelsAddress(AdvisorProvider.Console)=="https://opencode.ai/inference/v1/models" &&
            AdvisorProvider.ModelsAddress(AdvisorProvider.Go)=="https://opencode.ai/inference/go/v1/models" &&
            AdvisorProvider.ModelsAddress("https://api.deepseek.com/v1")=="https://api.deepseek.com/v1/models" &&
            AdvisorProvider.ModelsAddress("http://localhost:1234/v1/chat/completions")=="http://localhost:1234/v1/models",
            "advisor provider-specific catalogue endpoints work for OpenCode, DeepSeek and local models");
        var go=AdvisorSettings.Create(new(),true,AdvisorProvider.Go,"glm-5.3",dummy,false);
        await client.Ask(go,null,default);
        test(handler.Address==AdvisorProvider.Go+"/chat/completions" && handler.UserAgent.StartsWith("CrossSort/") &&
            handler.Session.Length>0,"advisor identifies CrossSort on Go requests");
        handler.Result="""{"data":[{"id":"glm-5.3","type":"chat"},{"id":"hidden##bad"},{"id":"bad-free"},{"id":"not-chat","type":"decision"},{"id":"voice","type":"speech"},{"id":"movie","type":"video"},{"id":"glm-5.3"},null,{"id":23},{"id":"kimi-k3"}]}""";
        var list=await client.Models(go,default);
        test(list.Models?.SequenceEqual(["glm-5.3","kimi-k3"])==true && handler.Address==AdvisorProvider.ModelsAddress(go.Endpoint)
            && handler.Header=="Bearer "+dummy && handler.Body=="" && handler.Session=="",
            "advisor fetches a filtered model catalogue without inventory or prompts");
        var local=AdvisorSettings.Create(loaded,false,"http://localhost:11434/v1","","",true,listing:true);
        handler.Result="not json";
        list=await client.Models(local,default);
        test(list.Error!="" && list.Models==null && handler.Header=="" && !list.Error.Contains("not json"),
            "advisor local model discovery needs no model or inherited cloud credential and handles invalid data");
        handler.Result=null;
        var answer=await client.Ask(loaded,"inventory-test",default);
        test(answer.Error=="" && answer.Text=="{\"suggestions\":[]}" && handler.Body.Contains("inventory-test") &&
            !handler.Body.Contains(dummy) && handler.Header=="Bearer "+dummy && handler.Address==loaded.Endpoint,
            "advisor mock OpenAI-compatible completion and authorization header");
        handler.Code=HttpStatusCode.Unauthorized;
        var failure=await client.Ask(loaded,null,default);
        test(failure.Error.Contains("401") && !failure.Error.Contains("sensitive") && !handler.Body.Contains("inventory-test"),
            "advisor test connection has no warehouse data and sanitizes provider errors");
    }
}
