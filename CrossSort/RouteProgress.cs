using System.Numerics;

namespace CrossSort;

// The state values are the Navex.Plan.GetInfo wire contract. Never use a
// waypoint count, a pathfinding result, or target proximity as arrival.
internal enum PlanState { Invalid=0,Planning=1,Ready=2,Moving=3,Paused=4,Arrived=5,Canceled=6,UserCanceled=7,PlanFailed=8,StuckAborted=9 }
internal enum RouteResult { Waiting,Paused,Recheck,Arrived,Failed,Canceled,Replaced,Unavailable,Stalled }
internal readonly record struct RouteSample(bool? Active,PlanState State=PlanState.Invalid,int Step=-1,int PathStatus=-1);

internal sealed class RouteProgress(GearNavigation provider,ulong plan,Vector3 goal,float radius,string target,long started)
{
    internal GearNavigation Provider=>provider;
    internal ulong Plan=>plan;
    internal Vector3 Goal=>goal;
    internal float Radius=>radius;
    internal string Target=>target;
    internal bool Moving {get;private set;}
    private readonly long startedAt=started;
    private long progressAt=started;
    private Vector3? anchor;
    private int step=-1;
    private long? idleAt,unavailableAt;
    private bool observedActive;

    internal RouteResult Observe(long now,Vector3 position,RouteSample sample)
    {
        Moving=false;
        if(sample.Active==null)
        {
            idleAt=null;
            unavailableAt??=now;
            return now-unavailableAt>=5000?RouteResult.Unavailable:RouteResult.Waiting;
        }
        unavailableAt=null;
        if(sample.State is PlanState.Canceled or PlanState.UserCanceled)return RouteResult.Canceled;
        if(!sample.Active.Value)
        {
            if(sample.State==PlanState.Arrived)return RouteResult.Arrived;
            if(sample.State is PlanState.PlanFailed or PlanState.StuckAborted)return RouteResult.Failed;
            if(sample.State==PlanState.Invalid)
            {
                // Older IPC and vnavmesh can be idle for a frame between
                // planning and motion. Require stable idle before verifying range.
                idleAt??=now;
                long startup=provider==GearNavigation.Vnavmesh && !observedActive?2000:0;
                return now-startedAt>=startup && now-idleAt>=450?RouteResult.Recheck:RouteResult.Waiting;
            }
        }
        idleAt=null;
        observedActive|=sample.Active.Value;
        if(sample.State==PlanState.Paused)
        {
            progressAt=now;
            return RouteResult.Paused;
        }
        if(anchor==null || Vector3.DistanceSquared(position,anchor.Value)>=0.25f ||
           sample.Step>=0 && step!=sample.Step)
        {
            anchor=position;step=sample.Step;progressAt=now;
        }
        if(now-progressAt>=30000)return RouteResult.Stalled;
        // An ID without a phase can also mean planning or paused. Only a
        // confirmed move may authorize additional actions while travelling.
        Moving=sample.Active.Value && sample.State==PlanState.Moving;
        return RouteResult.Waiting;
    }
}
