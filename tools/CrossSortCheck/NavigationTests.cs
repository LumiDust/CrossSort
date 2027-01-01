using System.Numerics;
using CrossSort;

internal static class NavigationTests
{
    internal static void Run(Action<bool,string> test)
    {
        RouteProgress New(GearNavigation provider=GearNavigation.Navex)=>new(provider,31,Vector3.Zero,1,"柜",0);
        var route=New();
        RouteResult Read(long time,bool? active,PlanState state=PlanState.Invalid,int step=-1)=>
            route.Observe(time,Vector3.Zero,new(active,state,step));
        test(Read(0,true)==RouteResult.Waiting && !route.Moving,
            "Nav IPC: a legacy active ID alone cannot authorize a walking coffer");
        test(Read(1,true,PlanState.Planning)==RouteResult.Waiting && !route.Moving &&
             Read(2,true,PlanState.Ready)==RouteResult.Waiting && !route.Moving &&
             Read(3,true,PlanState.Moving)==RouteResult.Waiting && route.Moving,
            "Nav IPC: only confirmed movement enables in-transit work");
        test(Read(100,true,PlanState.Paused)==RouteResult.Paused && !route.Moving &&
             Read(50000,false,PlanState.Paused)==RouteResult.Paused &&
             Read(50001,true,PlanState.Moving)==RouteResult.Waiting &&
             Read(50002,true,PlanState.Arrived)==RouteResult.Waiting && !route.Moving &&
             Read(50003,false,PlanState.Arrived)==RouteResult.Arrived,
            "Nav IPC: a pause outlives the progress timer and arrival waits for release");
        foreach(var state in new[]{PlanState.Canceled,PlanState.UserCanceled,PlanState.StuckAborted,PlanState.PlanFailed})
        {
            route=New();
            test(Read(0,false,state)==(state is PlanState.Canceled or PlanState.UserCanceled?RouteResult.Canceled:RouteResult.Failed),
                "Nav IPC: explicit terminal result "+state);
        }
        route=New();
        test(Read(0,true)==RouteResult.Waiting && Read(100,false)==RouteResult.Waiting &&
            Read(500,true)==RouteResult.Waiting && Read(600,false)==RouteResult.Waiting &&
            Read(1050,false)==RouteResult.Recheck,"Nav IPC: legacy active ID must remain idle");
        route=New();
        test(Read(0,true,PlanState.Moving)==RouteResult.Waiting && Read(50,null)==RouteResult.Waiting &&
            !route.Moving && Read(4950,true,PlanState.Moving)==RouteResult.Waiting &&
            Read(5100,null)==RouteResult.Waiting && Read(10100,null)==RouteResult.Unavailable,
            "Nav IPC: recover from transient loss and retire after persistent loss");
        route=New();
        test(Read(0,true,PlanState.Moving,0)==RouteResult.Waiting &&
            Read(29000,true,PlanState.Moving,1)==RouteResult.Waiting &&
            route.Observe(58000,Vector3.UnitX,new(true,PlanState.Moving,1))==RouteResult.Waiting &&
            route.Observe(88000,Vector3.UnitX,new(true,PlanState.Moving,1))==RouteResult.Stalled,
            "Nav IPC: only sustained lack of both step and physical progress stalls");
        route=New(GearNavigation.Vnavmesh);
        test(Read(0,false)==RouteResult.Waiting && Read(1999,false)==RouteResult.Waiting &&
            Read(2000,false)==RouteResult.Recheck,"Nav IPC: vnavmesh has time to start before first idle");
    }
}
