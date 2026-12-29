using System.Reflection;
using System.Runtime.Loader;

internal static class BridgeContract
{
    public static void CheckReader(Assembly cross,Assembly partner,Action<bool,string> test)
    {
        var reader=cross.GetType("CrossSort.BridgeReader");
        test(reader!=null,"Stock bridge adapter available for "+partner.GetName().Name);
        for(int i=0;i<2;i++)
        {
            Func<uint,bool,int?> counts=(_,hq)=>hq?4:19;
            using var handle=(IDisposable)Activator.CreateInstance(reader!,BindingFlags.NonPublic|BindingFlags.Instance,null,
                [partner,counts],null)!;
            if(partner.GetName().Name=="GatherBuddyReborn")
            {
                var query=partner.GetType("GatherBuddy.Crafting.RetainerItemQuery",true)!;
                var ready=query.GetProperty("IsReady",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)!;
                test((bool)ready.GetValue(null)!,"Stock bridge adapter enables only Vulcan's retainer query "+i);
            }
            else
            {
                var query=partner.GetType("Artisan.IPC.RetainerInfo",true)!;
                var count=query.GetMethod("GetRetainerItemCount",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)!;
                var owner=partner.GetType("Artisan.Artisan",true)!;
                const BindingFlags fields=BindingFlags.Public|BindingFlags.NonPublic;
                var plugin=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(owner);
                var config=owner.GetField("Config",fields|BindingFlags.Instance)!;
                config.SetValue(plugin,System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(config.FieldType));
                var active=owner.GetField("P",fields|BindingFlags.Static)!;
                active.SetValue(null,plugin);
                try
                {
                    test((int)count.Invoke(null,[200u,true,false])! ==19 && (int)count.Invoke(null,[200u,true,true])! ==4,
                        "Stock bridge adapter provides Artisan total and HQ "+i);
                }
                finally{active.SetValue(null,null);}
            }
        }
    }

    // A minimal host exercising the real plugin against the installed public call-gate interfaces.
    public class Port : DispatchProxy
    {
        public required Func<MethodInfo,object?[],object?> Handle;
        protected override object? Invoke(MethodInfo? method,object?[]? args)=>Handle(method!,args??[]);
    }

    public static void Run(Assembly cross,Action<bool,string> test)
    {
        // DispatchProxy generates a type in the base class's load context.
        var context=AssemblyLoadContext.GetLoadContext(cross)!;
        var fixture=context.LoadFromAssemblyPath(typeof(BridgeContract).Assembly.Location);
        fixture.GetType(nameof(BridgeContract))!.GetMethod(nameof(Verify))!.Invoke(null,[cross,test]);
    }

    public static void Verify(Assembly cross,Action<bool,string> test)
    {
        var api=cross.GetType("CrossSort.Plugin",true)!.GetConstructors().Single().GetParameters()
            .Select(p=>p.ParameterType).Single(t=>t.Name=="IDalamudPluginInterface");
        var host=(Port)DispatchProxy.Create(api,typeof(Port));
        Dictionary<string,Delegate> calls=[];
        string? failOnce=null;
        string? failProbeOnce=null;
        Delegate? replacement=null;
        string? installed=null;
        int registrations=0;
        host.Handle=(m,args)=>{
            if(m.Name=="get_InstalledPlugins")
            {
                var exposed=m.ReturnType.GenericTypeArguments.Single();
                var plugins=Array.CreateInstance(exposed,installed==null?0:1);
                if(installed!=null)
                {
                    var other=(Port)DispatchProxy.Create(exposed,typeof(Port));
                    other.Handle=(op,_)=>op.Name=="get_InternalName"?installed:false;
                    plugins.SetValue(other,0);
                }
                return plugins;
            }
            string key=(string)args[0]!;
            var port=(Port)DispatchProxy.Create(m.ReturnType,typeof(Port));
            port.Handle=(op,values)=>{
                switch(op.Name)
                {
                    case "get_HasFunction":return calls.ContainsKey(key);
                    case "get_HasAction":return false;
                    case "RegisterFunc":registrations++;calls.Add(key,(Delegate)values[0]!);return null;
                    case "UnregisterFunc":
                        if(key==failOnce){failOnce=null;throw new InvalidOperationException("transient call gate failure");}
                        calls.Remove(key);return null;
                    case "InvokeFunc":
                        if(key==failProbeOnce)
                        {
                            failProbeOnce=null;
                            if(replacement!=null)calls[key]=replacement;
                            throw new InvalidOperationException("transient ownership probe failure");
                        }
                        return calls[key].DynamicInvoke(values);
                    default:throw new InvalidOperationException(op.Name);
                }
            };
            return port;
        };
        var bridge=cross.GetType("CrossSort.RetainerBridge");
        test(bridge!=null,"Stock bridge available to legacy IPC clients");
        IDisposable Start()=>(IDisposable)Activator.CreateInstance(bridge!,BindingFlags.NonPublic|BindingFlags.Instance,null,[host],null)!;
        const string occupied="AllaganTools.ItemCount";
        var real=new Func<uint,ulong,int,uint>((_,_,_)=>7);
        calls[occupied]=real;
        bool refused=false;
        try{using var collision=Start();}
        catch(TargetInvocationException e) when(e.InnerException is InvalidOperationException){refused=true;}
        test(refused && calls.Count==1 && ReferenceEquals(calls[occupied],real),"Stock bridge leaves a real provider alone");
        calls.Clear();
        const string ready="AllaganTools.IsInitialized";
        calls[ready]=new Func<bool>(()=>true);
        refused=false;
        try{using var collision=Start();}
        catch(TargetInvocationException e) when(e.InnerException is InvalidOperationException){refused=true;}
        test(refused && calls.Count==1 && ((Func<bool>)calls[ready])(),"Stock bridge rolls back all four earlier leases if the last channel is occupied");
        calls.Clear();
        using(var registered=Start())
        {
            test(calls.Count==5 && !((Func<bool>)calls["AllaganTools.IsInitialized"])() &&
                ((Func<uint,ulong,int,uint>)calls[occupied])(200,72,10000)==0,
                "Stock bridge fails closed before a live scan");
        }
        test(calls.Count==0,"Stock bridge releases all own channels on reload");
        using(var registered=Start())failOnce="AllaganTools.ItemCountOwned";
        test(calls.Count==0 && failOnce==null,"Stock bridge retries transient channel failure without leaving orphan providers");
        using(var registered=Start())failProbeOnce=occupied;
        test(calls.Count==0 && failProbeOnce==null,"Stock bridge retries an inconclusive ownership probe before releasing its channel");
        using(var registered=Start()){failProbeOnce=occupied;replacement=real;}
        test(calls.Count==1 && failProbeOnce==null && ReferenceEquals(calls[occupied],real),
            "Stock bridge rechecks ownership on retry and preserves an intervening replacement");
        calls.Clear();
        using(var registered=Start())calls[occupied]=real;
        test(calls.Count==1 && ReferenceEquals(calls[occupied],real),"Stock bridge must not unregister a replacement provider");
        calls.Clear();

        // Exercise the production poll and unload paths with no game or windows.
        var type=cross.GetType("CrossSort.Plugin",true)!;
        var plugin=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        FieldInfo Field(string name)=>type.GetField(name,flags)!;
        void Service(string name,Func<MethodInfo,object?> invoke)
        {
            var service=(Port)DispatchProxy.Create(Field(name).FieldType,typeof(Port));
            service.Handle=(method,_)=>invoke(method);
            Field(name).SetValue(plugin,service);
        }
        Field("pi").SetValue(plugin,host);
        Field("character").SetValue(plugin,9UL);
        bool login=true;
        Service("player",_=>9UL);
        Service("client",_=>login);
        Service("framework",_=>null);
        Service("log",_=>null);
        Service("condition",_=>false);
        Service("commands",m=>Activator.CreateInstance(m.ReturnType,
            Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(m.ReturnType.GenericTypeArguments))));
        var options=Field("settings").FieldType;
        var toggle=options.GetProperty("RetainerIpcBridge")!;
        var settings=System.Text.Json.JsonSerializer.Deserialize("{}",options)!;
        Field("settings").SetValue(plugin,settings);
        void Poll()=>type.GetMethod("PollBridge",flags)!.Invoke(plugin,[5000L,true]);
        Poll();
        test((bool)toggle.GetValue(settings)! && calls.Count==5,"Stock bridge starts by default with a legacy profile and closed UI");
        int starts=registrations;
        installed="Artisan";
        Poll();
        test(registrations==starts && calls.Count==5,"Stock bridge leaves unrelated plugins alone and reuses channels on periodic checks");
        toggle.SetValue(settings,false);
        Poll();
        test(calls.Count==0,"Stock bridge manual off releases existing channels immediately");
        toggle.SetValue(settings,true);
        installed="InventoryTools";
        Poll();
        test(calls.Count==0 && registrations==starts,"Stock bridge skips registration when Allagan Tools was installed first");
        installed=null;
        Poll();
        foreach(string name in new[]{"InventoryTools","AllaganTools"})
        {
            installed=name;
            Poll();
            test(calls.Count==0 && (bool)toggle.GetValue(settings)!,"Stock bridge yields to installed "+name+" even while disabled");
            installed=null;
            Poll();
            test(calls.Count==5,"Stock bridge resumes automatically after removal of "+name);
        }
        calls[occupied]=real;
        Poll();
        test(calls.Count==1 && ReferenceEquals(calls[occupied],real),"Stock bridge drops all other channels after replacement");
        calls.Clear();
        calls[ready]=new Func<bool>(()=>true);
        starts=registrations;
        Poll();
        test(registrations==starts && calls.Count==1,"Stock bridge preflights every channel before registering");
        calls.Clear();
        Poll();
        test(calls.Count==5,"Stock bridge resumes after the other IPC provider unloads");
        login=false;Poll();
        test(calls.Count==0,"Stock bridge releases all channels on logout");
        login=true;
        Field("settings").SetValue(plugin,System.Text.Json.JsonSerializer.Deserialize("{\"RetainerIpcBridge\":false}",options));
        Poll();
        test(calls.Count==0,"Stock bridge respects saved manual off after login");
        Field("settings").SetValue(plugin,settings);
        Poll();
        test(calls.Count==5,"Stock bridge can restart after a character change");
        type.GetMethod("UnregisterNative",flags)!.Invoke(plugin,null);
        test(calls.Count==0,"Stock bridge closes when the plugin unloads");
    }
}
