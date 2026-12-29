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
        Call("FinishingBellStep",Environment.TickCount64,goal);
        test(moves==2 && stops==1 && plan==0,"Bell moved player stops only the owned step before settling");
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
    }
}
