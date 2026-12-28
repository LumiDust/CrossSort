using CrossSort;
using Stack=CrossSort.Stack;

internal static class CacheTests
{
    private static void TestCabinet(string root,Action<bool,string> test)
    {
        var postBox=new CabinetReopen(1000);
        test(postBox.Check(1400,0.45f,false,1000,false)==ReopenDecision.Wait,
            "cabinet post-box action lock prevents immediate interaction at 400ms");
        test(postBox.Check(2600,0,true,2520,false)==ReopenDecision.Wait &&
             postBox.Check(2900,0,false,2520,false)==ReopenDecision.Wait &&
             postBox.Check(3520,0,false,2520,false)==ReopenDecision.Wait &&
             postBox.Check(3800,0,false,3520,false)==ReopenDecision.Wait &&
             postBox.Check(4450,0,false,3520,false)==ReopenDecision.Interact && postBox.Attempts==1,
             "cabinet post-box waits for pending operations, idle samples and last inventory update");
        test(postBox.Check(4700,0,false,3520,false)==ReopenDecision.Wait &&
             postBox.Check(8950,0,false,3520,false)==ReopenDecision.Interact &&
             postBox.Check(13500,0,false,3520,false)==ReopenDecision.Manual &&
             postBox.Check(24000,0,false,3520,false)==ReopenDecision.Manual && postBox.Attempts==2,
             "cabinet post-box silent interaction has one bounded retry and manual fallback");
        foreach(bool shown in new[]{true,false})
        {
            var late=new CabinetReopen(0);
            late.Check(400,0,false,0,false);
            var first=late.Check(1600,0,false,0,false);
            if(shown)late.ObserveResponse();
            late.Check(2200,0,false,0,!shown);
            test(first==ReopenDecision.Interact && late.Check(6100,0,false,0,false)==ReopenDecision.Manual &&
                late.Attempts==1,"cabinet post-box transient "+(shown?"window":"occupied state")+" blocks duplicate request");
        }
        var motion=new CabinetReopen(0);
        motion.Check(450,0,false,0,false);
        test(motion.Check(1700,float.NaN,false,0,false)==ReopenDecision.Wait &&
             motion.Check(2000,0,false,0,false)==ReopenDecision.Wait &&
             motion.Check(2500,0.1f,false,0,false)==ReopenDecision.Wait &&
             motion.Check(2800,0,false,0,false)==ReopenDecision.Wait &&
             motion.Check(3600,0,false,0,false)==ReopenDecision.Interact,
             "cabinet post-box unknown and renewed animation locks reset the quiet interval");
        string[] menu=["放入道具","取出道具","取消"];
        var dialog=new CabinetDialog();
        test(dialog.Select(12,menu)==-1,"cabinet manual interaction never chooses a menu entry");
        dialog.Begin(12);
        test(dialog.Select(12,["取消","放入道具","取出道具"])==1 && dialog.Select(12,menu)==-1,
            "cabinet pending auto interaction selects deposit by label once, even after menu reorder");
        dialog.Begin(12);
        test(dialog.Select(12,menu)==0,"cabinet window can reopen after a coffer with fresh authorization");
        dialog.Begin(12);
        dialog.Disarm();
        test(!dialog.Pending && dialog.Select(12,menu)==-1,"cabinet post-box manual recovery does not click a late menu");
        bool Reject(ulong target,string[] labels)
        {
            dialog.Begin(12);
            try{dialog.Select(target,labels);return false;}
            catch(InvalidOperationException){return dialog.Select(12,menu)==-1;}
        }
        test(Reject(14,menu) && Reject(0,menu) && Reject(12,["放入道具","取消"]) &&
            Reject(12,["放入道具","放入道具","取消"]) && Reject(12,["放入道具","取出道具","其他"]),
            "cabinet window mismatched object or ambiguous dialog cannot consume authorization later");
        var cache=new CabinetCache(root,456);
        cache.Load();
        uint[] known=[10,20,30];
        test(cache.ReadAt==null && cache.Contains(10)==null &&
            !cache.Observe(known,[],0,true) && !cache.Observe(known,[10],100,true) &&
            !cache.Observe(known,[10],110,true) && cache.ReadAt==null,
            "cabinet cold start, incomplete and transient empty reads stay unknown");
        test(cache.Observe(known,[10],200,true) && cache.Count==1 && cache.Contains(10)==true &&
            cache.Contains(20)==false && cache.Contains(40)==null,
            "cabinet stable capture distinguishes known, missing and new items");
        var last=cache.ReadAt;
        test(cache.Observe(known,[10],700,true) && last==cache.ReadAt,
            "cabinet unchanged while open avoids repeated saves");
        var login=new CabinetCache(root,456);
        login.Load();
        var other=new CabinetCache(root,457);
        other.Load();
        test(login.Contains(10)==true && login.Contains(20)==false && login.ReadAt==last &&
            other.Contains(10)==null && other.ReadAt==null,"cabinet per-character persistence and timestamp");
        GearUse Use(uint id)=>new(id,id.ToString(),"",new(id+100,""),[]);
        GearOrder ForIds(params uint[] ids)
        {
            var outputs=ids.Select(Use).ToArray();
            return new(new GearAdvice(100,true,false,ids.Length,"",outputs),outputs[0],null,outputs,
                null,new Cell("bag",0),new CrossSort.Stack(100,false,1,1,1),null);
        }
        test(!login.ReadThisLogin && !login.CanOpen(ForIds(20,30)) && cache.CanOpen(ForIds(20,30)),
            "cabinet disk snapshot cannot unlock early opening on next login");
        test(!login.Observe(known,[10],710,true) && !login.CanOpen(ForIds(20,30)) &&
             login.Observe(known,[10],810,true) && login.CanOpen(ForIds(20,30)) && !login.CanOpen(ForIds(20,10)) &&
             !login.CanOpen(ForIds(20,40)) && !other.CanOpen(ForIds(20,30)),
             "cabinet complete negative snapshot only, never unknown or another character");
        var piece=new GearAdvice(10,false,false,1,"",[Use(10)]);
        var box=new GearAdvice(55,true,false,2,"",[Use(10),Use(20)]);
        bool Eligible(GearAdvice a)=>CabinetCache.Eligible(a,u=>login.Contains(u.Id));
        CabinetCounts Counts(GearAdvice a)=>CabinetCounts.Read(a,u=>login.Contains(u.Id));
        test(Counts(piece).Complete && Counts(box)==new CabinetCounts(1,1,0) &&
             Counts(box with{Uses=[Use(20),Use(40)]})==new CabinetCounts(0,1,1) &&
             !Counts(piece with{Uses=[]}).Complete,"cabinet status distinguishes collected, partial, unchecked and unrelated");
        test(!Eligible(piece) && !Eligible(box) && Eligible(box with{ByJob=true}) &&
            Eligible(box with{Uses=[Use(30),Use(40)]}),
            "cabinet excludes owned item and partial set, allows alternative job or unknown item");
        test(!login.Observe(known,[20],800,true) && login.Observe(known,[20],900,true) &&
            Eligible(piece) && login.Contains(20)==true && login.Contains(10)==false,
            "cabinet manual withdrawal and deposit replace snapshot even when count is unchanged");
        test(!login.Observe(known,[],1000,false) && !login.Observe(known,[],1100,false) &&
            login.Contains(20)==true,"cabinet teardown cannot erase cache");
        test(!login.Observe(known,[],1200,true) && login.Observe(known,[],1300,false) &&
            login.Count==0 && login.Contains(20)==false,"cabinet empty state witnessed open survives closing");
        login.ConfirmStored(40);
        var refreshed=new CabinetCache(root,456);
        refreshed.Load();
        test(refreshed.Count==1 && refreshed.Contains(40)==true && refreshed.Contains(20)==false,
            "cabinet verified storage survives immediate close");
        test(!refreshed.Observe([10,20,30,40],[40],1400,false) &&
             refreshed.Observe([10,20,30,40],[40],1500,false) && !refreshed.ReadThisLogin,
             "cabinet teardown observations do not qualify as a live read");
        login.InvalidateRead();
        test(!login.CanOpen(ForIds(20,30)) && !refreshed.CanOpen(ForIds(20,30)),
            "cabinet logout and verified single deposits cannot authorize early opening");
        other.ConfirmStored(10);
        test(other.Contains(10)==true && other.Contains(20)==null,
            "cabinet isolated confirmed item does not mark unknown items missing");
        string path=Path.Combine(root,"cabinet","457.json");
        File.Copy(Path.Combine(root,"cabinet","456.json"),path,true);
        bool Rejected()
        {
            var bad=new CabinetCache(root,457);
            try{bad.Load();return false;}
            catch(Exception ex) when(ex is InvalidDataException or System.Text.Json.JsonException)
            {return bad.Contains(10)==null && bad.ReadAt==null;}
        }
        test(Rejected(),"cabinet rejects mismatched owner");
        File.WriteAllText(path,"{");
        test(Rejected(),"cabinet rejects incomplete file");
    }

    private static void CheckSaddle(Action<bool,string> test)
    {
        test(SaddleLayout.Capacity(true,456,456,false)==70 &&
             SaddleLayout.Capacity(true,456,456,true)==140 &&
             SaddleLayout.Capacity(false,456,456,true)==0 &&
             SaddleLayout.Capacity(true,123,456,true)==0 &&
             SaddleLayout.Capacity(true,0,0,true)==0,
             "Audit only current loaded character can enable the expanded saddlebag");
        var physical=Enumerable.Range(0,140).ToArray();
        SourceSlot[] Slots(int[] indices)=>indices.Select(i=>new SourceSlot(i/35,i%35)).ToArray();
        var main=physical[..70];
        var extra=physical[..70];
        var basic=SaddleLayout.Order([35,35],Slots(main));
        test(basic!=null && basic.Apply(main).SequenceEqual(main) &&
            basic.PhysicalAt(69)==new SourceSlot(1,34),"Audit ordinary bird has two 35-slot containers");
        var invalid=Slots(extra);
        invalid[69]=invalid[0];
        test(SaddleLayout.Order([35,35,35,35],Slots(main))==null &&
            SaddleLayout.Order([35,35,35],[..Slots(main),..Slots(extra)])==null &&
            SaddleLayout.Order([35,35,34,36],[..Slots(main),..Slots(extra)])==null &&
            SaddleLayout.Order([35,35,35,35],[..Slots(main),..invalid])==null &&
            SaddleLayout.Order([35,35,35,35],[..Slots(main),..Slots(physical[70..])])==null &&
            SaddleLayout.Order([35,35],[..Slots(main),..Slots(extra)])==null &&
            SaddleLayout.Order([35,35,35,35,35,35],[..Slots(main),..Slots(extra),..Slots(extra)])==null,
            "Audit reject missing, duplicate, malformed or wrongly based premium pages");
        var random=new Random(140);
        bool roundTrip=true;
        for(int pass=0;pass<200 && roundTrip;pass++)
        {
            if(pass>0){random.Shuffle(main);random.Shuffle(extra);}
            var order=SaddleLayout.Order([35,35,35,35],[..Slots(main),..Slots(extra)]);
            if(order==null){roundTrip=false;break;}
            var rendered=order.Apply(physical);
            roundTrip=physical.All(i=>
            {
                int raw=i<70?main[i]:70+extra[i-70];
                var coordinate=new SourceSlot(raw/35,raw%35);
                return rendered[i]==raw && order.PhysicalAt(i)==coordinate &&
                       order.DisplayAt(coordinate)==i && order.DisplayAt(raw)==i;
            });
        }
        test(roundTrip,"Audit 200 independent 70+70 saddlebag display permutations round-trip to the right containers");
        var gate=new InventoryGate(WindowTarget.ReadBird,1,1,0);
        var watch=new ManualWatch();
        var full=new Stack?[140];
        full[139]=new Stack(201,true,3,999,0);
        var scope=new Dictionary<string,Stack?[]>{{"bag",new Stack?[140]}};
        test(SaddleLayout.PlanFits(scope,0),"Audit unrelated transfers require no saddlebag access");
        scope["bird"]=full;
        test(SaddleLayout.PlanFits(scope,140) && !SaddleLayout.PlanFits(scope,70) &&
             !SaddleLayout.PlanFits(scope,0) && !SaddleLayout.PlanFits(scope,210) &&
             !SaddleLayout.Matches(210,210),
             "Audit expiry, unavailable state or unknown layouts invalidate planned moves across warehouses");
        test(gate.Step(50,false,true,true,false,null)==WindowAction.Wait &&
             gate.Step(100,false,true,true,false,full)==WindowAction.Wait &&
             gate.Step(250,false,true,true,false,full)==WindowAction.Ready &&
             watch.Due("bird",0,false) && !watch.Observe(0,full) &&
             !watch.Observe(50,new Stack?[105]) && !watch.Observe(100,full) && watch.Observe(150,full),
             "Audit manual and automatic bird reads require complete stable snapshots");
    }

    private static void CheckInventoryScope(Action<bool,string> test)
    {
        Store Row(string key,int count,bool cached=false)=>
            new(key,"private-name",new Stack?[count],DateTime.Now){Cached=cached};
        Dictionary<string,string> names=new(){{"secret-key","private-roster"},{"second","another"}};
        Dictionary<string,Store> live=new(){{"bag",Row("bag",140)},{"second",Row("second",175)}};
        Dictionary<string,Store> disk=new(){{"secret-key",Row("secret-key",175,true)},{"bird",Row("bird",70,true)}};
        disk["bird"].Slots[0]=new Stack(798123,false,19,999,6);
        var scope=new InventoryScope(live,disk,names,RosterSource.Live,140);
        bool All(string key)=>true;
        bool Second(string key)=>key=="second";
        test(!scope.Missing(Second,true,true).Any() && scope.Stores().Count()==3,
            "Scope excluded retainer and bird do not block readiness or hide searchable rows");
        test(scope.Missing(All,true).SequenceEqual(["bird"]) &&
             scope.Missing(All,true,true).SequenceEqual(["secret-key","bird"]),
            "Scope mismatched saddle capacity and cached retainer are never live stock");
        var normal=scope with{BirdCapacity=70};
        test(!normal.Missing(All,true).Any() && normal.Stores().Count()==4 &&
             normal.Stores(true).Select(x=>x.Key).SequenceEqual(["bag","second"]),
            "Scope selected archives available for preview but not execution");
        var cached=normal with{Source=RosterSource.Cached};
        test(!cached.Missing(All,true).Any() && cached.Missing(Second,true,true).SequenceEqual(["roster"]),
            "Scope archived roster cannot pass live checks");
        var legacy=normal with{Source=RosterSource.Legacy};
        test(legacy.Missing(All,true).SequenceEqual(["roster"]) && legacy.Stores().Any(x=>x.Key=="secret-key") &&
             !legacy.Missing(Second,false).Any(),"Scope legacy search does not imply a complete roster");
        var invalid=normal with{Source=RosterSource.Invalid};
        test(invalid.Missing(All,true).SequenceEqual(["roster"]) && invalid.Stores().Count()==2,
            "Scope invalid roster cannot reintroduce archived retainers");
        test(InventoryScope.VerifiedSources(new Dictionary<string,Store>{{"bird",Row("bird",70)},
            {"second",Row("wrong",175)},{"secret-key",Row("secret-key",174)}},["secret-key","second","bird"],140).Count==0,
            "Scope reject wrong capacity, identity and partial read across pickup rounds");
        live.Remove("bag");
        test(!scope.Missing(Second,true,freshBag:true).Any() && scope.Missing(Second,true).SequenceEqual(["bag"]),
            "Scope IPC uses the freshly read backpack without changing preview readiness");
        var report=scope.Diagnostics(new Version(1,2,3),false,true,All,false,false,new(70,true,false,false));
        test(report.Contains("只读到第一页") && report.Contains("容量 140") && report.Contains("缓存 70 格") &&
             !report.Contains("private") && !report.Contains("secret-key") && !report.Contains("798123"),
            "Scope partial bird diagnostic reports progress without names, keys or items");
        test(new BirdRead(140,true,false,false).Stage(140).Contains("顺序待核对") &&
             new BirdRead(0,false,false,false).Stage(0).Contains("权限") &&
             new BirdRead(70,false,true,false).Stage(70).Contains("顺序已核对"),
            "Scope separate permission, sorter and complete reads");
    }

    private static void CheckRosterCache(string root,Action<bool,string> test)
    {
        const ulong owner=7001;
        var cache=new RetainerCache(root,owner);
        var now=DateTime.Now;
        var ids=Enumerable.Range(1,10).Reverse().ToDictionary(i=>i.ToString(),i=>"雇员"+i);
        for(int n=100;n<170;n++)cache.Save(new Store(n.ToString(),"旧"+n,new Stack?[175],now));
        foreach(var pair in ids)cache.Save(new Store(pair.Key,pair.Value,new Stack?[175],now));
        cache.Save(new Store("bird","鸟包",new Stack?[140],now));
        cache.SaveRoster(ids);
        var live=new Dictionary<string,Store>();
        Store[] Read()=>new InventoryScope(live,cache.Rows,cache.Roster,
            cache.InvalidRoster?RosterSource.Invalid:cache.HasRoster?RosterSource.Cached:RosterSource.Legacy,140).Stores().ToArray();
        test(cache.Load()==0 && cache.HasRoster && Read().Select(s=>s.Key).SequenceEqual(ids.Keys.Append("bird")),
            "Audit load all ten current retainer IDs in order and expanded bird before obsolete snapshots");
        test(!RetainerCache.LegacyKeys(cache.Rows).Any(),"Audit ambiguous legacy archives require roster refresh");
        cache.SaveRoster(new(){{"5","改名后"},{"1","雇员1"}});
        cache.Load();
        test(Read().Select(x=>x.Name).SequenceEqual(["改名后","雇员1","鸟包"]),
            "Audit renaming and suspended contracts preserve ID-bound inventory");
        cache.SaveRoster(new(){{"1","同名"},{"2","同名"}});
        cache.Load();
        test(Read().First().Key=="5","Audit duplicate names cannot replace a verified list");
        cache.SaveRoster(new());
        cache.Load();
        test(cache.HasRoster && Read().Single().Key=="bird",
            "Audit a verified empty roster prevents resurrecting archived retainers");
        File.WriteAllText(Path.Combine(root,"retainers",owner.ToString(),"roster.json"),"{");
        test(cache.Load()==1 && cache.InvalidRoster && Read().Single().Key=="bird",
            "Audit invalid roster cannot revive archived retainers or hide the saddlebag");
    }

    internal static void Run(Action<bool,string> test)
    {
        CheckSaddle(test);
        CheckInventoryScope(test);
        string root=Path.Combine(Path.GetTempPath(),"CrossSortCache-"+Guid.NewGuid().ToString("N"));
        try
        {
            TestCabinet(root,test);
            CheckRosterCache(root,test);
            var now=DateTime.Now.AddDays(-1);
            Stack Oil(int n,bool hq=false)=>new(201,hq,n,999,6);
            Store Ret(string key,params Stack[] content)
            {
                var a=new Stack?[175];
                content.CopyTo(a,73);return new(key,"雇员"+key,a,now);
            }
            var bag=new Store("bag","背包",new Stack?[140],DateTime.Now);
            bag.Slots[0]=Oil(3);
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
            InventoryScope Legacy(int capacity=70)=>new(live,login.Rows,new Dictionary<string,string>(),RosterSource.Legacy,capacity);
            InventoryScope Listed(IReadOnlyDictionary<string,string> names)=>new(live,login.Rows,names,RosterSource.Live,70);
            var read=Legacy().Stores().ToList();
            test(read.Count==4 && new StockIndex(read,_=>true).Stock(201)==125,
                "cached material lookup before retainer roster is loaded");
            var actual=Ret("11",Oil(2,true));
            live["11"]=actual;
            var visible=Listed(new Dictionary<string,string>{{"11","新名字"},{"13","三"}}).Stores().ToList();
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
            var stale=new Dictionary<string,Store>{{"11",Ret("11",Oil(100,true))}};
            test(Restock.CheckSources(formula,o,bag,read,stale,["12"]).SetEquals(["12"]),
                "Scope recheck ignores a formerly verified retainer outside the remaining scope");
            test(Restock.CheckSources(formula,o,bag,read,new Dictionary<string,Store>{{"11",login.Rows["11"]}},allowed)
                .SetEquals(["11"]),"Scope cached stock never counts as a verified pickup");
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
            var expanded=bird with{Slots=new Stack?[140]};
            expanded.Slots[70]=Oil(8,false);
            expanded.Slots[139]=Oil(22,true);
            var scan=new BellScan();
            test(!scan.Accept("bird",expanded.Slots) && scan.Accept("bird",expanded.Slots),
                "Audit expanded bird must accept two stable 140-slot snapshots");
            file.Save(expanded);
            login.Load();
            test(login.Rows["bird"].Slots is {Length:140} extended &&
                 extended[70] is {Count:8,Hq:false} && extended[139] is {Count:22,Hq:true},
                 "Audit extended bird preserves the first and last slots of premium storage");
            bool ArchivedBird(int capacity)=>Legacy(capacity).Stores().Any(x=>x.Key=="bird");
            test(ArchivedBird(140) && !ArchivedBird(70) && !ArchivedBird(0),
                "Audit ignore premium bird cache on expiry or when character state is unavailable");
            var extraReady=login.Rows["bird"].ForPreview(x=>x with{Limit=999,Group=9});
            var extraBag=new Store("bag","背包",new Stack?[140],now);
            var extraGoal=new Dictionary<string,Stack?[]>{{"bag",extraBag.Slots.ToArray()},{"bird",extraReady.Slots.ToArray()}};
            extraGoal["bag"][0]=extraGoal["bird"][139];
            extraGoal["bird"][139]=null;
            var extraPlan=TransferPlanner.Forecast([extraBag,extraReady],new(extraGoal,[]));
            test(extraPlan.OnDemand && extraPlan.Count==1 &&
                extraPlan.Visits.Single().Moves.Single().From==new Cell("bird",139),
                "Audit cached bird move can withdraw from the last premium container");
            file.Save(bird with{Slots=new Stack?[140]});
            login.Load();
            test(ArchivedBird(140) && login.Rows["bird"].Slots.All(x=>x==null),
                "Audit empty expanded bird persists all 140 slots");
            bird.Slots[69]=Oil(21,true);
            file.Save(bird);
            test(login.Load()==2 && login.Rows["bird"].Slots.Length==70 &&
                 login.Rows["bird"].Slots[69] is {Hq:true,Count:21} && login.Rows["bird"].Cached &&
                 other.Load()==0 && !other.Rows.ContainsKey("bird"),"saddlebag persists across login for this character only");
            test(ArchivedBird(70) && !ArchivedBird(140),"Audit ordinary bird cache needs refresh after upgrade");
            var all=Legacy().Stores().ToList();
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
            var active=Listed(new Dictionary<string,string>{{"11","雇员11"}}).Stores().ToList();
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
            test(Listed(login.Roster).Stores().Select(x=>x.Key).SequenceEqual(["bag","13","11","bird"]),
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
