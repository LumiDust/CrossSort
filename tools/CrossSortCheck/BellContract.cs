using System.Reflection;
using System.Runtime.Loader;
using System.Numerics;

// No live client. Both navigation providers and all call gates are test doubles.
internal static class BellContract
{
    public static void Run(Assembly cross,Action<bool,string> test)
    {
        var context=AssemblyLoadContext.GetLoadContext(cross)!;
        var fixture=context.LoadFromAssemblyPath(typeof(BellContract).Assembly.Location);
        fixture.GetType(nameof(BellContract))!.GetMethod(nameof(Verify))!.Invoke(null,[cross,test]);
    }

    public static void Verify(Assembly cross,Action<bool,string> test)
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var type=cross.GetType("CrossSort.Plugin",true)!;
        var plugin=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        FieldInfo Field(string name)=>type.GetField(name,flags)!;
        object Init(string name)
        {
            var field=Field(name);
            var value=Activator.CreateInstance(field.FieldType,true)!;
            field.SetValue(plugin,value);return value;
        }
        object Port(Type service,Func<MethodInfo,object?[],object?> read)
        {
            var p=(BridgeContract.Port)DispatchProxy.Create(service,typeof(BridgeContract.Port));
            p.Handle=read;return p;
        }
        void Service(string name,Func<MethodInfo,object?[],object?> read)
        {
            var field=Field(name);
            field.SetValue(plugin,Port(field.FieldType,read));
        }
        HashSet<string> state=["Mounted","InFlight"];
        Service("condition",(m,args)=>m.Name=="Any"?
            ((Array)args[0]!).Cast<object>().Any(x=>state.Contains(x.ToString()!)):state.Contains(args[0]!.ToString()!));
        Service("client",(m,_)=>m.Name=="get_TerritoryType"?137u:m.Name=="get_IsLoggedIn");
        Service("player",(_,_)=>9UL);
        Service("gui",(m,_)=>Activator.CreateInstance(m.ReturnType));
        Service("objects",(m,_)=>Port(m.ReturnType,(prop,_)=>prop.Name=="get_Address"?(nint)1:Activator.CreateInstance(prop.ReturnType)));
        Service("log",(_,_)=>null);
        Field("character").SetValue(plugin,9UL);
        Field("allowBellWalk").SetValue(plugin,true);
        Init("settings");Init("bellWalk");Init("bellMount");
        var session=Init("bellSession");
        session.GetType().GetMethod("Start")!.Invoke(session,[1L,9UL,137u]);
        void Step(long time)=>type.GetMethod("CheckBells",flags)!.Invoke(plugin,[time]);
        bool Searching()=>(bool)session.GetType().GetProperty("Searching")!.GetValue(session)!;
        string Message()=>(string)session.GetType().GetProperty("Message")!.GetValue(session)!;
        Step(200);
        var flight=(Searching(),Message());
        session.GetType().GetMethod("Stop")!.Invoke(session,[""]);
        Init("bellMount");
        state.Remove("InFlight");
        session.GetType().GetMethod("Start")!.Invoke(session,[501L,9UL,137u]);
        Step(700);
        test(Searching() && flight.Item1 && flight.Item2.Contains("落地"),
            "Bell mounted requests remain active · flight "+flight.Item2+" · ground "+Message());
        state.Add("InCombat");
        Step(900);
        test(!Searching(),"Bell mount handling cannot bypass combat protection");
        state.Remove("InCombat");
        session.GetType().GetMethod("Start")!.Invoke(session,[1200L,9UL,137u]);
        Field("allowBellWalk").SetValue(plugin,false);
        Step(1400);
        test(!Searching(),"Bell passive/manual requests never initiate dismount");

        // Drive the real provider adapters from a timed-out first interaction.
        Field("allowBellWalk").SetValue(plugin,true);
        session=Init("bellSession");
        var candidate=cross.GetType("CrossSort.BellCandidate",true)!;
        var hits=Array.CreateInstance(candidate,1);
        hits.SetValue(Activator.CreateInstance(candidate,[0,1.5f,true,true,true,77UL,Vector3.Zero]),0);
        session.GetType().GetMethod("Start")!.Invoke(session,[1L,9UL,137u]);
        foreach(long time in new[]{100L,5100L})
            session.GetType().GetMethod("Step")!.Invoke(session,[time,9UL,137u,false,"",hits,null,true,false,null]);
        var bell=new Vector3(0,0,-1.5f);
        ulong plan=0;
        int moves=0,stops=0,probes=0;
        bool navex=true,blocked=false;
        Vector3 goal=default;
        float tolerance=0;
        var pending=new TaskCompletionSource<List<Vector3>>();
        Dictionary<string,Delegate> calls=new()
        {
            ["Navex.Nav.IsGroundReady"]=(Func<bool>)(()=>navex),
            ["Navex.Move.CurrentPlanID"]=(Func<ulong>)(()=>plan),
            ["Navex.Query.Ground.NearestPoint"]=(Func<Vector3,Vector3,Vector3?>)((p,_)=>p),
            ["Navex.Query.Ground.HasLineOfSight"]=(Func<Vector3,Vector3,bool>)((_,p)=>{probes++;return !blocked && p.X>0;}),
            ["Navex.Move.To"]=(Func<Vector3,int,float,ulong>)((p,mode,r)=>{moves++;goal=p;tolerance=r;return plan=mode==1?31UL:0;}),
            ["Navex.Move.Stop"]=(Action)(()=>{plan=0;stops++;}),
            ["vnavmesh.Nav.IsReady"]=(Func<bool>)(()=>!navex),
            ["vnavmesh.Path.IsRunning"]=(Func<bool>)(()=>false),
            ["vnavmesh.SimpleMove.PathfindInProgress"]=(Func<bool>)(()=>false),
            ["vnavmesh.Query.Mesh.NearestPoint"]=(Func<Vector3,float,float,Vector3?>)((p,_,_)=>p),
            ["vnavmesh.Nav.Pathfind"]=(Func<Vector3,Vector3,bool,Task<List<Vector3>>>)((_,p,_)=>{goal=p;return pending.Task;}),
            ["vnavmesh.SimpleMove.PathfindAndMoveCloseTo"]=(Func<Vector3,bool,float,bool>)((_,_,_)=>false),
            ["vnavmesh.Path.MoveTo"]=(Action<List<Vector3>,bool>)((points,fly)=>{if(points.Last()==goal && !fly)moves++;}),
            ["vnavmesh.Path.Stop"]=(Action)(()=>stops++)
        };
        Service("pi",(m,args)=>{
            string key=(string)args[0]!;
            return Port(m.ReturnType,(op,values)=>op.Name switch
            {
                "get_HasFunction" or "get_HasAction"=>calls.ContainsKey(key),
                "InvokeFunc" or "InvokeAction"=>calls[key].DynamicInvoke(values),
                _=>throw new InvalidOperationException(op.Name)
            });
        });
        object? Call(string name,params object?[] args)=>type.GetMethod(name,flags)!.Invoke(plugin,args);
        void Adjust()=>Call("StepAtBell",77UL,Vector3.Zero,bell);
        Adjust();
        test(probes==2 && moves==1 && plan==31 && tolerance is >0 and <0.3f && goal.X>0 && goal.Length()<1.25f,
            "Bell Navex checks both sides, sends one short ground step with a small tolerance");
        plan=99;
        Call("StopBellWalk");
        Adjust();
        test(stops==0 && moves==1 && plan==99,"Bell neither stops nor replaces an unrelated Navex plan");
        plan=0;blocked=true;
        Adjust();
        test(moves==1,"Bell blocked ground waits for a manual step");
        blocked=false;
        Adjust();
        Call("FinishingBellStep",Environment.TickCount64,goal*0.4f);
        test(stops==0 && plan==31,"Bell keeps moving toward the checked point after the first small displacement");
        int reply=4,requests=0;
        calls["Navex.Plan.GetInfo"]=(Func<ulong,(int,int,int,int,int,Vector3?,List<Vector3>)>)(id=>
        {
            requests++;
            return id==31?(reply,1,0,2,0,goal,[]):default;
        });
        Call("FinishingBellStep",Environment.TickCount64+2500,goal);
        test(moves==2 && stops==0 && plan==31 && requests!=0,
            "Bell waits for a paused Navex plan even at the goal, past the old two-second cutoff");
        Call("StopBellWalk");
        test(stops==1 && plan==0,"Explicit cancellation still stops our own Navex plan");
        calls.Remove("Navex.Plan.GetInfo");
        navex=false;
        Adjust();
        bool WaitPath()=>(bool)Call("WaitForBellStepCheck",77UL,Vector3.Zero)!;
        test(WaitPath() && moves==2,"Bell vnavmesh query waits without blocking the game");
        Call("StopBellWalk");
        pending.SetResult([goal]);
        test(!WaitPath() && moves==2,"Bell delayed path cannot move after cancellation");
        pending=new();
        Adjust();pending.SetResult([new Vector3(2,0,0),goal]);
        test(WaitPath() && moves==2,"Bell rejects a vnavmesh detour");
        pending=new();
        Adjust();pending.SetResult([goal]);
        test(WaitPath() && moves==3,"Bell vnavmesh accepts a short verified route");
        calls["vnavmesh.Path.IsRunning"]=(Func<bool>)(()=>true);
        Call("StopBellWalk");
        test(stops==1,"Bell vnavmesh short route does not stop another provider's task");

        // Exercise admission and cancellation on the plugin, not a copy of its predicates.
        Service("framework",(m,_)=>m.Name=="get_IsInFrameworkUpdateThread");
        Field("error").SetValue(plugin,"");
        Field("opened").SetValue(plugin,true);
        foreach(var name in new[]{"sortChoice","stableInventory","manual","staged"})Init(name);
        session=Init("bellSession");
        object Blank(Type t)=>System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
        object? Get(string name)=>Field(name).GetValue(plugin);
        bool Busy()=>(bool)type.GetProperty("IpcBusy",flags)!.GetValue(plugin)!;
        var query=Enum.ToObject(type.GetMethod("StockQuery",flags)!.GetParameters()[3].ParameterType,0);
        // An empty list reaches validation on the read path without loading item data.
        string Query(bool submit)=>(string)Call("StockQuery","[]",submit,null,query)!;
        bool Intercept(string name)=>(bool)Call("QueueNative",Blank(Field(name).FieldType),new object())!;
        void Stop()=>Call("StopTasks","用户停止。");
        test(!Busy(),"IPC idle before inventory review");
        foreach(string name in new[]{"transferReview","armorReview","kitPreview"})
        {
            var field=Field(name);
            object review=name=="armorReview"?true:Blank(field.FieldType);
            field.SetValue(plugin,review);
            test(Busy() && !(bool)Call("OpenStockPage",(object?)null)! && !(bool)Call("OpenStockPage",4552u)! &&
                 Query(true).Contains("\"busy\"") && Query(false).Contains("\"invalidRequest\"") &&
                 Intercept("vulcanEntry") && Get("native")==null && Equals(Get(name),review),
                 "IPC protects "+name+" against navigation and new work while retaining read-only validation");
            field.SetValue(plugin,null);
        }

        Call("StartBell",true);
        test(Searching() && Busy() && Intercept("artisanEntry") && Get("native")==null,
            "Standalone bell search rejects an Artisan list without passing through the start");
        long now=Environment.TickCount64;
        int SelectBell()=>(int)session.GetType().GetMethod("Step")!.Invoke(session,[now,9UL,137u,false,"",hits,null,true,false,null])!;
        test(SelectBell()==0 && !Searching() && Busy() && Intercept("vulcanEntry") && Get("native")==null,
            "A pending bell interaction also rejects Vulcan");
        Stop();
        session=Init("bellSession");
        test(Intercept("vulcanEntry") && Get("native")!=null,"Vulcan accepted after stopping the bell");
        Call("StartBell",true);
        test(!Searching(),"A native list excludes an independent bell request");
        // The list's own pickup still has to reach the bell.
        Field("tour").SetValue(plugin,Activator.CreateInstance(Field("tour").FieldType,
            [now,9UL,137u,new HashSet<string>(),null,null,null]));
        Call("StartBell",true);
        test(Searching(),"Native pickup may start a bell tour");
        // Simulate an older overlapping state, with a route now owned by someone else.
        Field("tour").SetValue(plugin,null);
        Field("bellTransit").SetValue(plugin,Blank(Field("bellTransit").FieldType));
        calls.Remove("vnavmesh.Path.IsRunning");navex=true;plan=0;
        Call("StartGearPath",Get("bellWalk"),Enum.Parse(cross.GetType("CrossSort.GearNavigation",true)!,"Navex"),bell,"bell",1f);
        plan=99;
        Stop();Stop();
        test(!Busy() && Get("native")==null && Get("bellTransit")==null && SelectBell()<0 && plan==99 && stops==1,
            "Repeated stop clears the list, pending travel and interaction without stopping a replacement path");
        plan=0;
        Call("StartBell",true);
        Call("StartGearPath",Get("bellWalk"),Enum.Parse(cross.GetType("CrossSort.GearNavigation",true)!,"Navex"),bell,"bell",1f);
        Stop();Stop();
        test(!Busy() && plan==0 && stops==2 && SelectBell()<0,
            "Repeated stop cancels an owned bell path once and dispatches no new interaction");

        // Gridania, 03:25. The clerk isn't loaded at 141.71 m and Navex
        // returns a partial path to <24,-8,100> at the counter.
        var marker=new Vector3(24,-8,100);
        var start=marker-new Vector3(91,-8,MathF.Sqrt(141.71f*141.71f-91*91-64));
        var clerk=new Vector3(23.6972f,-8.07207f,100.084f);
        Service("client",(m,_)=>m.Name=="get_TerritoryType"?132u:m.Name=="get_IsLoggedIn");
        Service("objects",(m,_)=>Port(m.ReturnType,(prop,_)=>prop.Name=="get_Position"?start:Activator.CreateInstance(prop.ReturnType)));
        var stopType=cross.GetType("CrossSort.InnStop",true)!;
        var gridania=((Array)stopType.GetField("All",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!).GetValue(0);
        object InnJob()
        {
            var t=Field("gearJob").FieldType;
            var job=Activator.CreateInstance(t,[Blank(cross.GetType("CrossSort.GearOrder",true)!),9UL])!;
            var inn=t.GetField("Inn")!;
            var dest=Activator.CreateInstance(cross.GetType("CrossSort.GearDestination",true)!,[1000102u,"安托瓦诺",132u,marker]);
            inn.SetValue(job,Activator.CreateInstance(inn.FieldType,[gridania,dest]));
            t.GetField("Zone")!.SetValue(job,132u);
            return job;
        }
        var visit=InnJob();
        calls["Navex.Query.Ground.IsConnected"]=(Func<Vector3,Vector3,bool>)((from,to)=>from==start && to.X>25);
        void Walk(bool loaded)=>Call("ApproachGear",visit,loaded?clerk:marker,"安托瓦诺",loaded);
        int before=moves;
        Walk(false);
        test(moves==before+1 && goal.X>25 && Vector3.Distance(goal,clerk)<2.5f && tolerance<=0.3f,
            "Inn Navex walks to a connected same-floor counter stance instead of the partial Gridania anchor");
        Walk(true);
        test(moves==before+1 && plan==31 && stops==2,
            "Inn NPC appearing during a valid approach keeps the existing plan");
        state.Clear();
        long tick=Environment.TickCount64+25000;
        void PollWalk()=>Call("PollGear",visit,tick+=250);
        bool RejectedWalk()
        {
            try{PollWalk();return false;}
            catch(TargetInvocationException e) when(e.InnerException is InvalidOperationException){return true;}
        }
        state.Add("Mounting");state.Add("Casting");
        test(!RejectedWalk() && plan==31 && stops==2,
            "Nav IPC: an active plan owns its mount transition, with no dismount or interaction");
        state.Clear();
        calls["Navex.Plan.GetInfo"]=(Func<ulong,(int,int,int,int,int,Vector3?,List<Vector3>)>)(_=> (4,1,1,2,0,goal,[]));
        plan=0;
        PollWalk();
        test(plan==0 && moves==before+1 && stops==2,
            "Nav IPC: paused plans win over a temporarily empty active ID");
        plan=31;
        calls.Remove("Navex.Plan.GetInfo");
        state.Add("Jumping");
        PollWalk();
        state.Clear();state.Add("Jumping61");
        PollWalk();
        test((string)Call("BlockingReason",false)! != "",
            "Inn route still blocks item use and interactions while airborne");
        state.Clear();
        test(!(bool)Call("WaitForRouteLanding",visit,false,tick)!,
            "Inn route resumes arrival checks once grounded");
        Walk(false);
        test(moves==before+1 && plan==31 && stops==2,
            "Inn route survives a jump at 25s without restarting the active plan");
        state.Add("Jumping61");
        tick+=6000;
        PollWalk();
        state.Add("TradeOpen");
        test(RejectedWalk(),"Inn route cannot use jumping to mask a trade");
        state.Remove("TradeOpen");
        state.Add("Casting");
        test(RejectedWalk(),"Inn route cannot use jumping to mask casting");
        state.Remove("Casting");
        PollWalk();
        tick+=5000;
        test(!RejectedWalk() && plan==31,"Nav IPC: active provider keeps walking through long jumps");
        state.Clear();
        // Complete the same Navex plan with no movement. Advance just
        // the existing 900 ms endpoint grace period, without a game timer.
        void Partial()
        {
            plan=0;
            calls["Navex.Plan.GetInfo"]=(Func<ulong,(int,int,int,int,int,Vector3?,List<Vector3>)>)(_=>(8,3,0,0,-1,goal,[]));
            var endpoint=visit.GetType().GetField("Endpoint")!.GetValue(visit)!;
            endpoint.GetType().GetMethod("Observe",flags)!.Invoke(endpoint,[Environment.TickCount64-1000,141.71f,false]);
            Walk(false);
        }
        var firstGoal=goal;
        Partial();
        var secondGoal=goal;
        Partial();
        test(moves==before+3 && Vector3.Distance(firstGoal,secondGoal)>=0.8f &&
            Vector3.Distance(goal,secondGoal)>=0.8f && Vector3.Distance(goal,firstGoal)>=0.8f,
            "Inn route partial at 141.71m retries different connected stances with no interaction");
        Partial();
        for(int i=0;i<12;i++)Walk(false);
        test(moves==before+3 && plan==0 && stops==2 &&
             visit.GetType().GetField("Message")!.GetValue(visit)!.ToString()!.Contains("手动靠近"),
            "Inn route retires after three attempts and keeps the manual approach available");
        calls.Remove("Navex.Plan.GetInfo");
        Call("StopGearPath",visit);
        visit=InnJob();
        Walk(true);
        plan=99;
        bool foreign=false;
        try{Walk(true);}catch(TargetInvocationException e) when(e.InnerException is InvalidOperationException){foreign=true;}
        Call("StopGearPath",visit);
        test(foreign && moves==before+4 && plan==99 && stops==2,
            "Inn route cannot interrupt or restart another plugin's movement");
        plan=0;visit=InnJob();
        var options=Get("settings")!;
        var pathSetting=options.GetType().GetProperty("GearPath")!;
        pathSetting.SetValue(options,Enum.Parse(pathSetting.PropertyType,"Manual"));
        Walk(false);
        test(moves==before+4 && plan==0,"Inn route respects manual navigation");
        pathSetting.SetValue(options,Enum.Parse(pathSetting.PropertyType,"Auto"));
        calls["Navex.Query.Ground.NearestPoint"]=(Func<Vector3,Vector3,Vector3?>)((p,_)=>p-Vector3.UnitY*11);
        Walk(false);
        test(moves==before+4 && plan==0,"Inn route never switches to the lower floor below Gridania's counter");
        Call("StopGearPath",visit);
        session=Init("bellSession");
        Service("objects",(m,_)=>Port(m.ReturnType,(prop,_)=>prop.Name=="get_Address"?(nint)1:Activator.CreateInstance(prop.ReturnType)));
        session.GetType().GetMethod("Start")!.Invoke(session,[tick,9UL,132u]);
        Call("StartGearPath",Get("bellWalk"),Enum.Parse(cross.GetType("CrossSort.GearNavigation",true)!,"Navex"),bell,"bell",1f);
        state.Add("Jumping");
        Step(tick+250);
        test(Searching() && plan==31 && stops==2,"Bell route preserves a ground plan during an automatic jump");
        state.Add("TradeOpen");
        Step(tick+500);
        test(!Searching(),"Bell route still stops for a trade during a jump");
        Call("StopBellWalk");

        // 04:08:29: the clerk was verified and interacted with, but the
        // client started loading before CrossSort saw the entry menu.
        Init("cabinetRepairs");
        uint territory=132;
        ulong owner=9;
        bool loaded=true;
        Service("client",(m,_)=>m.Name=="get_TerritoryType"?territory:m.Name=="get_IsLoggedIn");
        Service("player",(_,_)=>owner);
        Service("objects",(m,_)=>!loaded?null:Port(m.ReturnType,(prop,_)=>Activator.CreateInstance(prop.ReturnType)));
        var jobType=visit.GetType();
        FieldInfo Member(string key)=>jobType.GetField(key)!;
        object? ReadJob(string key)=>Member(key).GetValue(visit);
        void AtCounter(bool selected=false)
        {
            state.Clear();loaded=true;territory=132;owner=9;
            visit=InnJob();
            Member("Step").SetValue(visit,Enum.Parse(Member("Step").FieldType,"Inn"));
            Member("Actor").SetValue(visit,101UL);
            Member("MenuChosen").SetValue(visit,selected);
            Field("gearJob").SetValue(plugin,visit);
        }
        bool ActiveStep(string step)=>Get("gearJob")==visit && ReadJob("Step")!.ToString()==step;
        AtCounter();
        state.Add("BetweenAreas");
        PollWalk();
        test(ActiveStep("Inn"),"Inn loading from 132 waits even if the entry menu was skipped");
        loaded=false;territory=179;
        PollWalk();
        state.Clear();
        PollWalk();
        test(ActiveStep("Inn"),"Inn route waits for the local player in the planned room");
        loaded=true;
        PollWalk();
        test(ActiveStep("Inn"),"Inn route waits until the room has settled");
        tick+=1000;
        PollWalk();
        test(ActiveStep("Locate") && (uint)ReadJob("Zone")! ==179 && ReadJob("Inn")==null &&
            (ulong)ReadJob("Actor")! ==0 && moves==before+5,
            "Inn route resumes cabinet search on 132 to 179 without another interaction or movement");
        AtCounter(true);
        state.Add("BetweenAreas51");
        owner=0;loaded=false;territory=0;
        Call("Draw");
        PollWalk();
        test(ActiveStep("Inn") && (ulong)Get("character")! ==9,
            "Inn loading with a temporary empty owner cannot reset the task from Draw or PollGear");
        state.Clear();owner=9;loaded=true;territory=132;
        PollWalk();
        test(ActiveStep("Inn") && (int)ReadJob("TalkCount")! ==0,
            "Inn route does not advance the dialogue again while the old map ID lingers");
        territory=179;
        PollWalk();
        state.Add("OccupiedInEvent");
        tick+=1000;PollWalk();
        test(ActiveStep("Inn") && (long)ReadJob("ArrivedAt")! ==0,
            "Inn arrival waits for the game to release the clerk interaction");
        state.Clear();PollWalk();tick+=1000;PollWalk();
        test(ActiveStep("Locate") && (uint)ReadJob("Zone")! ==179,
            "Inn route resumes the same job after explicit menu selection");
        AtCounter();
        territory=179;PollWalk();tick+=1000;PollWalk();
        test(ActiveStep("Locate"),"Inn arrival also works when the loading flag is shorter than the polling interval");
        AtCounter();
        territory=179;PollWalk();
        state.Add("TradeOpen");
        Call("PollBells",(object?)null);
        test(Get("gearJob")==null,"Inn arrival aborts on a trade before the room settles");
        AtCounter();
        territory=178;PollWalk();
        test(Get("gearJob")==null,"Inn arrival rejects a different city's inn");
        AtCounter();
        state.Add("BetweenAreas");owner=10;
        PollWalk();
        test(Get("gearJob")==null,"Inn loading rejects a different character immediately");
        AtCounter();
        state.Add("BetweenAreas");state.Add("LoggingOut");
        PollWalk();
        test(Get("gearJob")==null,"Inn loading still stops on logout");
        AtCounter();
        Member("Step").SetValue(visit,Enum.Parse(Member("Step").FieldType,"Locate"));
        state.Add("BetweenAreas");PollWalk();
        test(Get("gearJob")==null,"Inn route rejects a map change before talking to the clerk");
        AtCounter();
        Member("Deadline").SetValue(visit,tick+100);
        state.Add("BetweenAreas");PollWalk();
        test(Get("gearJob")==null,"Inn loading cannot extend the existing deadline");

        // Verify the actual call gates, including idle gaps between vnavmesh phases.
        AtCounter();
        Field("gearJob").SetValue(plugin,null);
        Call("StopBellWalk");
        var walk=Get("bellWalk")!;
        int priorStops=stops,left=0;
        bool planning=false,running=false;
        plan=0;
        void Start(string provider)=>Call("StartGearPath",walk,Enum.Parse(pathSetting.PropertyType,provider),bell,"测试",1f);
        bool Waiting()=>(bool)Call("WaitForRoute",walk,tick+=250,Vector3.Zero)!;
        calls["vnavmesh.SimpleMove.PathfindAndMoveCloseTo"]=(Func<Vector3,bool,float,bool>)((_,_,_)=>planning=true);
        calls["vnavmesh.SimpleMove.PathfindInProgress"]=(Func<bool>)(()=>planning);
        calls["vnavmesh.Path.IsRunning"]=(Func<bool>)(()=>running);
        calls["vnavmesh.Path.NumWaypoints"]=(Func<int>)(()=>left);
        calls["vnavmesh.Path.ListWaypoints"]=(Func<List<Vector3>>)(()=>[goal]);
        Start("Vnavmesh");
        bool waited=Waiting();
        planning=false;waited&=Waiting();
        running=true;left=2;waited&=Waiting();
        running=false;waited&=Waiting();
        bool held=(bool)Call("NavigationBusy")!;
        left=0;
        test(waited && Waiting() && Waiting() && !Waiting() && stops==priorStops,
            "Nav IPC: vnavmesh planning, idle gap and remaining waypoints precede range checks without Stop");
        test(held,"Nav IPC: outstanding waypoints block new navigation requests");
        state.Add("Mounted");
        Init("bellMount");
        test((bool)Call("PollWalk",walk,tick+=250)!,
            "Nav IPC: bell transfer legs wait for dismount after route completion");
        state.Clear();Init("bellMount");
        Call("StopBellWalk");
        Start("Vnavmesh");
        planning=false;running=true;goal=new Vector3(9,0,0);
        Call("StopBellWalk");
        test(stops==priorStops,"Nav IPC: unrelated vnavmesh endpoint cannot be stopped");
        running=false;
        Start("Vnavmesh");
        planning=false;running=true;goal=bell;
        Call("StopBellWalk");
        test(stops==priorStops+1,"Nav IPC: explicit abort stops a verified vnavmesh route");
        running=false;
        calls["vnavmesh.Path.IsRunning"]=(Func<bool>)(()=>throw new InvalidOperationException());
        test((bool)Call("NavigationBusy")!,"Nav IPC: unreadable provider state blocks new requests");
        calls["vnavmesh.Path.IsRunning"]=(Func<bool>)(()=>false);
        Start("Navex");
        plan=0;
        calls["Navex.Plan.GetInfo"]=(Func<ulong,(int,int,int,int,int,Vector3?,List<Vector3>)>)(_=> (7,1,1,2,0,goal,[]));
        bool canceled=false;
        int sent=moves;
        try{Waiting();}
        catch(TargetInvocationException e) when(e.InnerException is InvalidOperationException){canceled=true;}
        Call("StopBellWalk");
        test(canceled && stops==priorStops+1 && moves==sent,"Nav IPC: user cancellation never reissues or stops a retired task");

        goal=new Vector3(25,0,0);
        calls["Navex.Plan.GetInfo"]=(Func<ulong,(int,int,int,int,int,Vector3?,List<Vector3>)>)(_=> (8,3,0,0,0,goal,[]));
        void FailLeg()
        {
            plan=0;
            Call("WaitForRoute",walk,Environment.TickCount64-1100,Vector3.Zero);
            Call("ApproachGear",walk,goal,"测试",true);
        }
        Call("ApproachGear",walk,goal,"测试",true);
        FailLeg();
        test(plan==31 && moves==sent+2,"Nav IPC: one failed distant leg can replan after the endpoint grace period");
        bool bounded=false;
        try{FailLeg();}
        catch(TargetInvocationException e) when(e.InnerException is InvalidOperationException){bounded=true;}
        Call("StopBellWalk");
        test(bounded && moves==sent+2 && stops==priorStops+1,"Nav IPC: a second failed leg cannot loop or send Stop");

        var saleType=Field("listing").FieldType;
        var sale=Blank(saleType);
        var module=saleType.GetField("Dr",flags)!;
        bool? enabled=true;
        calls["DailyRoutines.IsModuleEnabled"]=(Func<string,bool?>)(id=>id=="AutoRetainerWork"?enabled:null);
        module.SetValue(sale,Call("DrPricing"));
        test(Equals(module.GetValue(sale),true) && saleType.GetField("FixedPrice",flags)==null &&
            type.GetMethod("PollFixedSale",flags)==null,
            "Listing pricing: DR exclusively owns price and submission even if its dialog is missed");
        bool ReadyToList()=>(bool)Call("ListingPricingReady",sale)!;
        test(ReadyToList(),"Listing pricing: enabled retainer module permits a reviewed sale");
        foreach(var value in new bool?[]{false,null})
        {
            enabled=value;
            module.SetValue(sale,true);
            bool saleBlocked=!ReadyToList();
            enabled=true;
            test(saleBlocked && !ReadyToList(),"Listing pricing: disabled or unknown DR cannot silently resume an approved batch");
        }
        module.SetValue(sale,true);
        calls["DailyRoutines.IsModuleEnabled"]=(Func<string,bool?>)(_=>throw new InvalidOperationException());
        test(!ReadyToList(),"Listing pricing: an IPC error never switches to a native submission");
        module.SetValue(sale,true);
        calls.Remove("DailyRoutines.IsModuleEnabled");
        test(!ReadyToList(),"Listing pricing: missing DR blocks submission");

        var findModule=type.GetMethod("RetainerModuleName",BindingFlags.NonPublic|BindingFlags.Static)!;
        string? Find(params object[] modules)=>(string?)findModule.Invoke(null,[modules]);
        object DrModule(string title,string id)=>new{Info=new{Title=title},ModuleName=id};
        var retainer=DrModule("自动管理雇员","m_current");
        var other=DrModule("自动管理雇员助手","m_other");
        var resolved=Find(other,retainer);
        test(resolved=="m_current" && Find(other)==null && Find(retainer,DrModule("自动管理雇员","m_old"))==null &&
            Find(DrModule("Auto Retainer Routines",""))==null,
            "Listing pricing: discover only the unique exact DR parent, ignoring similarly named modules");
        var alias=Field("drRetainerModule");
        alias.SetValue(plugin,resolved);
        calls["DailyRoutines.IsModuleEnabled"]=(Func<string,bool?>)(id=>id=="m_current"?enabled:null);
        enabled=true;module.SetValue(sale,true);
        bool ready=ReadyToList();
        enabled=false;
        test(ready && !ReadyToList(),"Listing pricing: discovered DR identifier is checked live before every offer");
        calls.Remove("DailyRoutines.IsModuleEnabled");
        module.SetValue(sale,true);
        test(!ReadyToList() && alias.GetValue(plugin)==null,"Listing pricing: losing the DR gate discards the identifier and blocks the next offer");
    }
}
