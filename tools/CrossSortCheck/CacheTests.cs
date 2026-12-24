using CrossSort;
using Stack=CrossSort.Stack;

internal static class CacheTests
{
    internal static void Run(Action<bool,string> test)
    {
        string root=Path.Combine(Path.GetTempPath(),"CrossSortCache-"+Guid.NewGuid().ToString("N"));
        try
        {
            var now=DateTime.Now.AddDays(-1);
            Stack Oil(int n,bool hq=false)=>new(201,hq,n,999,6);
            Store Ret(string key,params Stack[] content)
            {
                var a=new Stack?[175];
                content.CopyTo(a,73);return new(key,"雇员"+key,a,now);
            }
            var bag=new Store("bag","背包",[Oil(3),null,null,null,null,null],DateTime.Now);
            var a=Ret("11",Oil(100,true),Oil(2),new Stack(202,false,7,999,6,true));
            var b=Ret("12",Oil(20));
            var empty=Ret("13");
            var file=new RetainerCache(root,456);
            test(file.Load()==0 && file.Rows.Count==0,"cold empty archive");
            file.Save(a);file.Save(b);file.Save(empty);
            var login=new RetainerCache(root,456);
            test(login.Load()==0 && login.Rows.Count==3 && login.Rows["11"].Cached &&
                login.Rows["11"].Time==now && login.Rows["11"].Slots[73] is {Hq:true,Count:100} &&
                login.Rows["11"].Slots[75]?.Locked==true && login.Rows["13"].Slots.All(s=>s==null),
                "archive round trip incl timestamp, HQ, protection, empty store and display slot");
            var other=new RetainerCache(root,457);
            test(other.Load()==0 && other.Rows.Count==0,"separate characters cannot see one another's files");
            Dictionary<string,Store> live=new(){{"bag",bag}};
            var read=RetainerCache.Lookup(live,new Dictionary<string,string>(),login.Rows).ToList();
            test(read.Count==4 && new StockIndex(read,_=>true).Stock(201)==125,
                "cached material lookup before retainer roster is loaded");
            var actual=Ret("11",Oil(2,true));
            live["11"]=actual;
            var visible=RetainerCache.Lookup(live,new Dictionary<string,string>{{"11","新名字"},{"13","三"}},login.Rows).ToList();
            test(visible.Count==3 && !visible[1].Cached && visible[1].Name=="新名字" &&
                new StockIndex(visible,_=>true).Stock(201)==5,"live data supersede cached counts, renamed and removed retainers handled");
            var formula=new RecipeBatch(new Formula(1,100,3,new(){{201,2}}),10);
            var o=new Options{Rules=new(){{201,new(0,Quality.HqFirst)}}};
            var verified=new Dictionary<string,Store>();
            HashSet<string> allowed=["11","12","13","bird"];
            HashSet<string> Next()=>Restock.CheckSources(formula,o,bag,read,verified,allowed);
            test(Next().SetEquals(["11"]),"only check likely retainer, skip unknown bird and other employees when inventory appears sufficient");
            verified["11"]=actual;
            test(Next().SetEquals(["12"]),"stale retainer leads to second source, not repeated verification");
            verified["12"]=b;
            test(Next().Count==0,"second verified source covers remaining demand");
            var path=Restock.ForNotebook([bag,actual,b],o,formula,id=>id.ToString(),out var notes);
            test(path.Goal["bag"].OfType<Stack>().Sum(x=>x.Count)==20 && path.Goal["12"][73]?.Count==5 &&
                notes.Count==0 && path.Goal["11"][73]==null,"take from freshly verified quantities only");
            verified.Clear();allowed.Remove("11");
            test(Next().SetEquals(["12"]),"excluded cached HQ cannot be taken");
            verified["12"]=Ret("12");
            test(Next().SetEquals(["bird"]),"probe unknown warehouse for missing stock");
            verified["bird"]=new Store("bird","鸟包",new Stack?[70],now);
            foreach(string key in Next())verified[key]=Ret(key);
            test(Next().Count==0,"stale stock fallback terminates");
            var estimate=new Dictionary<uint,int>();
            verified.Clear();allowed=["11","13"];
            var low=new[]{actual with{Cached=true},empty with{Cached=true}};
            test(Restock.CheckSources(formula,o,bag,low,verified,allowed,estimate).SetEquals(["11"]),
                "a known shortage does not force unrelated cached retainers to open");
            verified["11"]=actual;
            test(Restock.CheckSources(formula,o,bag,low,verified,allowed,estimate).Count==0,
                "no extra tour when the available portion matches the estimate");
            verified["11"]=Ret("11");
            test(Restock.CheckSources(formula,o,bag,low,verified,allowed,estimate).SetEquals(["13"]),
                "an unexpected shortage triggers a bounded fallback to check for moved items");
            bool blocked=false;
            try { Restock.ForNotebook(read,o,formula,id=>id.ToString(),out _); }
            catch(InvalidOperationException){blocked=true;}
            test(blocked,"disk slots cannot produce a notebook transfer");
            blocked=false;
            try {TransferPlanner.Build(read,new(read.ToDictionary(s=>s.Key,s=>s.Slots),[]));}
            catch(InvalidOperationException){blocked=true;}
            test(blocked,"disk slots cannot authorize a cross-sort");
            login.Save(actual);
            test(file.Load()==0 && file.Rows["11"].Slots[73]?.Count==2 && file.Rows["11"].Slots[74]==null &&
                file.Rows["12"].Slots[73]?.Count==20,"one store updated without erasing the others");
            var dir=Path.Combine(root,"retainers","456");
            File.WriteAllText(Path.Combine(dir,"12.json"),"{");
            File.Copy(Path.Combine(dir,"11.json"),Path.Combine(dir,"20.json"));
            File.WriteAllText(Path.Combine(dir,"11.json.tmp"),"interrupted write");
            test(file.Load()==2 && file.Rows.Count==2 && file.Rows.ContainsKey("11"),
                "corrupt, mismatched and incomplete snapshots do not poison a valid archive");
            bool rejected=false;
            try{file.Save(new("14","incomplete",new Stack?[25],now));}catch(InvalidDataException){rejected=true;}
            test(rejected,"reject incomplete retainer snapshot");
            var bird=new Store("bird","陆行鸟鞍囊",new Stack?[70],now);
            bird.Slots[69]=Oil(21,true);
            file.Save(bird);
            test(login.Load()==2 && login.Rows["bird"].Slots.Length==70 &&
                 login.Rows["bird"].Slots[69] is {Hq:true,Count:21} && login.Rows["bird"].Cached &&
                 other.Load()==0 && !other.Rows.ContainsKey("bird"),"saddlebag persists across login for this character only");
            var all=RetainerCache.Lookup(live,new Dictionary<string,string>(),login.Rows).ToList();
            test(all.Count(s=>s.Key=="bird")==1 && all.Last().Key=="bird" &&
                all.Any(s=>s.Key=="13"),"no duplicate bird in fallback roster");
            var raw=login.Rows["bird"];
            var ready=raw.ForPreview(x=>x with{Limit=999,Group=9});
            test(ready is {Prepared:true,Cached:true} && ready.Slots[69] is {Limit:999,Group:9,Count:21} &&
                raw.Slots[69] is {Limit:21,Group:0} && raw.ForPreview(x=>x with{Group=2}).Slots[69]?.Group==2,
                "restore current stack limits and re-evaluate changed classifications without editing archive");
            var pack=new Store("bag","背包",new Stack?[140],now);
            var goal=new Dictionary<string,Stack?[]>{{"bag",pack.Slots.ToArray()},{"bird",new Stack?[70]}};
            goal["bag"][0]=ready.Slots[69];
            var forecast=TransferPlanner.Forecast([pack,ready],new(goal,[]));
            test(forecast.OnDemand && forecast.Count==1 && forecast.Visits.Single().Key=="bird" &&
                forecast.ExpectedOpens(true,false)==0,"plan a cached saddlebag transfer without opening any retainer");
            blocked=false;
            try{TransferPlanner.Forecast([pack,raw],new(goal,[]));}catch(InvalidOperationException){blocked=true;}
            test(blocked,"unclassified disk rows cannot create a forecast");
            blocked=false;
            try{TransferPlanner.Forecast([(pack with{Cached=true}).ForPreview(x=>x),ready],new(goal,[]));}
            catch(InvalidOperationException){blocked=true;}
            test(blocked,"forecast requires a live bag");
            var job=new TransferRun(forecast,456,1){UsingPreview=true,Executing=true,AutoRecover=false};
            var fresh=ready.Slots.ToArray();fresh[69]=fresh[69]! with{Count=8};
            test(!job.Match(pack.Slots,fresh) && job.TryRecover(1,job.VisitDrift) && job.Refreshing,
                "stale saddlebag pauses clean visit even when timeout retries are disabled");
            job.FinishReread(1000);
            blocked=false;
            try{job.RefreshScope(pack.Slots,null);}catch(InvalidOperationException){blocked=true;}
            test(blocked,"cannot use the cached saddlebag as a live visit observation");
            var actualScope=job.RefreshScope(pack.Slots,fresh);
            job.BeginReplan(1200);
            goal["bag"][0]=fresh[69];
            var resumed=job.Resume(job.Replan(actualScope,new(goal,[])));
            test(resumed.UsingPreview && resumed.Path.OnDemand && resumed.Match(pack.Slots,fresh) &&
                !resumed.Match(pack.Slots,ready.Slots) && resumed.Current.Moves.Single().Item.Count==8,
                "replan uses 8 observed HQ instead of 21 cached HQ and retains live verification");
            live["bird"]=bird with{Slots=new Stack?[70]};
            var active=RetainerCache.Lookup(live,new Dictionary<string,string>{{"11","雇员11"}},login.Rows).ToList();
            test(active.Count==3 && !active.Last().Cached && active.Last().Slots.All(x=>x==null),
                "live empty saddlebag overrides disk counts");
            file.Save(live["bird"]);login.Load();
            test(login.Rows["bird"].Slots.All(x=>x==null),"empty saddlebag clears stale items after relog");
            rejected=false;
            try{file.Save(bird with{Slots=new Stack?[35]});}catch(InvalidDataException){rejected=true;}
            test(rejected,"partial saddlebag cannot replace cache");
            file.SaveRoster(new(){{"13","三"},{"11","一"},{"12","二"}});
            test(login.Load()==2 && login.Roster.Keys.SequenceEqual(["13","11","12"]) &&
                !login.Rows.ContainsKey("12") && login.Roster.ContainsKey("12") && other.Roster.Count==0,
                "remember roster order and distinguish missing cached stores across logins");
            test(RetainerCache.Lookup(live,login.Roster,login.Rows).Select(x=>x.Key).SequenceEqual(["bag","13","11","bird"]),
                "archived roster orders preview and leaves missing employee unknown");
            var watch=new ManualWatch();
            test(!watch.Due(null,0,true) && watch.Due("11",10,false) && !watch.Observe(10,a.Slots) &&
                watch.Due("11",60,false) && watch.Observe(60,a.Slots.ToArray()) && watch.First,
                "manual open schedules two consistent reads independently of the plugin UI");
            watch.Published();
            test(!watch.First && !watch.Due("11",70,false) && watch.Due("11",70,true) &&
                !watch.Observe(70,actual.Slots),"inventory signal bypasses idle delay without saving the first change");
            var final=Ret("11",Oil(15,true),Oil(1));
            test(watch.Due("11",85,true) && !watch.Observe(85,final.Slots) &&
                watch.Due(null,95,false) && watch.Observe(95,final.Slots.ToArray()),
                "quick close confirms the last deposit after rapid transfers");
            file.Save(final);
            login.Load();
            test(login.Rows["11"].Slots[73] is {Count:15,Hq:true} && login.Rows["11"].Slots[74]?.Count==1 &&
                 login.Rows["bird"].Slots.All(x=>x==null),"manual retainer save survives login without changing saddlebag");
            test(watch.Due("12",100,false) && !watch.Observe(100,final.Slots) &&
                !watch.Observe(150,null) && !watch.Observe(200,b.Slots) && watch.Observe(250,b.Slots) &&
                watch.First,"retainer switch and pending operations discard the previous candidate");
            test(watch.Due("bird",300,false) && !watch.Observe(300,b.Slots) &&
                !watch.Observe(350,bird.Slots) && watch.Observe(400,bird.Slots),
                "manual saddlebag read rejects retainer pages");
            var depleted=bird.Slots.ToArray();
            depleted[69]=Oil(6,true);
            test(watch.Due(null,410,true) && !watch.Observe(410,depleted) &&
                watch.Due(null,460,false) && watch.Observe(460,depleted),
                "delayed nonempty inventory can settle just after closing");
            test(!watch.Observe(480,new Stack?[70]) && !watch.Observe(530,new Stack?[70]) &&
                !watch.Due(null,1100,true) && watch.Key==null,"closing unload never erases cache, late signals cannot reopen watch");
            test(watch.Due("bird",1200,false) && !watch.Observe(1200,new Stack?[70]) &&
                watch.Due(null,1250,false) && watch.Observe(1250,new Stack?[70]),
                "a genuinely empty saddlebag seen while open can be confirmed during close");
            watch.Clear();
            test(!watch.Due(null,1300,true) && watch.Due("bird",1350,false) &&
                !watch.Observe(1350,bird.Slots) && watch.Observe(1400,bird.Slots) &&
                watch.Due("bird",1750,false),"reset isolates characters and periodic checks catch unsignalled slot changes");
        }
        finally
        {
            if(Directory.Exists(root) && Path.GetDirectoryName(Path.GetFullPath(root))==Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) &&
                Path.GetFileName(root).StartsWith("CrossSortCache-"))Directory.Delete(root,true);
        }
    }
}
