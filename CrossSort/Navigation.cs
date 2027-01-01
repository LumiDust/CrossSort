using System.Numerics;
using PlanInfo=(int State,int PathStatus,int CurrentStep,int TotalSteps,int CurrentAction,System.Numerics.Vector3? Destination,System.Collections.Generic.List<System.Numerics.Vector3> Waypoints);

namespace CrossSort;

public sealed partial class Plugin
{
    private class NavigationRun
    {
        public RouteProgress? Route;
        public uint WalkZone;
        public GearNavigation Walking=>Route?.Provider??GearNavigation.Manual;
        public long? JumpStarted;
        public string Message="准备核对交纳条件";
        public readonly InteractionApproach Arrival=new();
        public readonly PathEndpoint Endpoint=new();
        public bool Following=>Route!=null;
        public bool NativeRange;
    }

    private GearNavigation AvailablePath()
    {
        if(settings.GearPath==GearNavigation.Manual)return GearNavigation.Manual;
        bool nx=PartnerFlag("Navex.Nav.IsGroundReady")==true &&
            pi.GetIpcSubscriber<Vector3,int,float,ulong>("Navex.Move.To").HasFunction &&
            pi.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID").HasFunction &&
            pi.GetIpcSubscriber<object>("Navex.Move.Stop").HasAction;
        bool vn=PartnerFlag("vnavmesh.Nav.IsReady")==true &&
            pi.GetIpcSubscriber<Vector3,bool,float,bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo").HasFunction &&
            pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning").HasFunction &&
            pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress").HasFunction;
        return GearOrder.Choose(settings.GearPath,nx,vn);
    }

    private bool NavigationBusy()
    {
        try
        {
            var id=pi.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID");
            return id.HasFunction && id.InvokeFunc()!=0 || VnavSample(starting:true).Active!=false;
        }
        catch(Exception){return true;} // A registered but failing gate does not imply idle.
    }

    private RouteSample NavexSample(RouteProgress route,out bool replaced)
    {
        replaced=false;
        var current=pi.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID");
        if(!current.HasFunction)return new(null);
        var active=current.InvokeFunc();
        if(active!=0 && active!=route.Plan){replaced=true;return new(false);}
        try
        {
            var info=pi.GetIpcSubscriber<ulong,PlanInfo>("Navex.Plan.GetInfo");
            if(info.HasFunction)
            {
                var p=info.InvokeFunc(route.Plan);
                if(p.State is >=1 and <=9)
                    return new(active!=0,(PlanState)p.State,p.CurrentStep,p.PathStatus);
            }
        }
        catch(Exception){/* Older providers expose only CurrentPlanID. */}
        return new(active!=0);
    }

    private RouteSample VnavSample(bool starting=false)
    {
        var planning=pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
        var running=pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        if(!starting && (!planning.HasFunction || !running.HasFunction))return new(null);
        if(planning.HasFunction && planning.InvokeFunc())return new(true,PlanState.Planning);
        bool moving=running.HasFunction && running.InvokeFunc();
        int left=-1;
        try
        {
            var count=pi.GetIpcSubscriber<int>("vnavmesh.Path.NumWaypoints");
            if(count.HasFunction)left=count.InvokeFunc();
        }
        catch(Exception){/* Optional progress detail, not the movement contract. */}
        if(moving)return new(true,PlanState.Moving,left);
        return left>0?new(true,PlanState.Ready,left):new(false);
    }

    // One pass per framework poll. A result only hands control back to the
    // caller: native target, inventory and area validation are still required.
    private bool WaitForRoute(NavigationRun job,long now,Vector3 position)
    {
        if(job.Route is not {} route)return false;
        bool replaced=false;
        RouteSample sample;
        try
        {
            sample=route.Provider==GearNavigation.Navex?NavexSample(route,out replaced):VnavSample();
        }
        catch(Exception){sample=new(null);}
        var result=replaced?RouteResult.Replaced:route.Observe(now,position,sample);
        if(result is RouteResult.Waiting or RouteResult.Paused)
        {
            if(sample.Active==null)job.Message=$"等待 {route.Provider} 恢复寻路状态";
            else if(result==RouteResult.Paused)job.Message=$"{route.Provider} 已暂停 · 等待继续前往{route.Target}";
            else job.Message=$"{route.Provider} {(sample.State==PlanState.Planning?"正在算路":"正在前往")}{route.Target} · 剩余直线距离 {Vector3.Distance(position,route.Goal):F1} 米";
            return true;
        }
        if(result==RouteResult.Stalled)
            throw new InvalidOperationException($"{route.Provider} 前往{route.Target}连续 30 秒没有进展，已停止。");
        // Retire the handle before notifying callers. A finished or replaced
        // plan must never send a global stop on the next cleanup path.
        job.Route=null;
        job.JumpStarted=null;
        job.Arrival.Reset();
        log.Information($"CrossSort {route.Provider} 路线结束 · {route.Target} · {result} · 状态 {sample.State} · 路径 {sample.PathStatus} · 距站位 {Vector3.Distance(position,route.Goal):F2} 米");
        if(result==RouteResult.Replaced)throw new InvalidOperationException("其他寻路任务已接管移动，本次已停止。");
        if(result==RouteResult.Canceled)throw new InvalidOperationException($"{route.Provider} 已取消寻路，未重新发起。");
        if(result==RouteResult.Unavailable)throw new InvalidOperationException($"{route.Provider} 寻路状态不可用，未重发。请检查角色移动。");
        job.Endpoint.Finished(now,result==RouteResult.Failed);
        return false;
    }

    // Every approach, including marker legs and checked bell sidesteps, goes
    // through this gate before testing range or issuing an interaction.
    private bool PollWalk(NavigationRun job,long now)
    {
        if(!job.Following && !job.Endpoint.Stopped)return false;
        if(job.WalkZone!=client.TerritoryType)
            throw new InvalidOperationException("步行途中地图发生变化。");
        var block=ActivityBlock(true,out bool jump);
        if(block!="" && !jump || UnsafeWindow() || Visible("Request") || Visible("JournalResult") ||
           Visible("InventoryBuddy") || BellOpen())
            throw new InvalidOperationException(block!="" && !jump?block+"，寻路已停止。":"其他操作窗口占用了交互，寻路已停止。");
        bool pending=WaitForRoute(job,now,objects.LocalPlayer!.Position);
        if(WaitForRouteLanding(job,jump,now))return true;
        if(jump)throw new InvalidOperationException("寻路结束后仍未落地，已停止。");
        if(pending)return true;
        if(NavigationBusy()){job.Message="等待其他寻路任务结束，再核对交互范围";return true;}
        return WaitForMount(job,job is GearJob gear?gear.Mount:bellMount,now);
    }

    private void StartGearPath(NavigationRun job,GearNavigation path,Vector3 position,string target,float radius)
    {
        if(job.Following || NavigationBusy())throw new InvalidOperationException("已有寻路任务，未接管移动。");
        ulong plan=0;
        if(path==GearNavigation.Navex)
        {
            plan=pi.GetIpcSubscriber<Vector3,int,float,ulong>("Navex.Move.To").InvokeFunc(position,1,radius);
            if(plan==0)throw new InvalidOperationException("Navex 未接受寻路。");
        }
        else if(path!=GearNavigation.Vnavmesh || !pi.GetIpcSubscriber<Vector3,bool,float,bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo")
                    .InvokeFunc(position,false,radius))
            throw new InvalidOperationException("vnavmesh 未接受寻路。");
        TrackPath(job,path,plan,position,target,radius);
    }

    private void TrackPath(NavigationRun job,GearNavigation path,ulong plan,Vector3 position,string target,float radius)
    {
        job.Route=new(path,plan,position,radius,target,Environment.TickCount64);
        job.WalkZone=client.TerritoryType;
        job.Endpoint.Moving();
        job.JumpStarted=null;
        job.Arrival.Reset();
        job.Message=GearNavNames[(int)path]+(radius==PathEndpoint.CloseRadius?" 尝试再靠近":" 正在前往")+target;
        log.Information($"CrossSort {job.Message} · 距离 {Vector3.Distance(objects.LocalPlayer!.Position,position):F2} 米 · 任务 {plan}");
    }

    private void StopGearPath(NavigationRun job)
    {
        var route=job.Route;
        job.Route=null;
        job.JumpStarted=null;
        job.Endpoint.Reset();
        if(job is GearJob gear)gear.Desk.Reset();
        if(route==null)return;
        if(route.Provider==GearNavigation.Navex)
        {
            var id=pi.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID");
            if(route.Plan!=0 && id.HasFunction && id.InvokeFunc()==route.Plan)
            {
                log.Information($"CrossSort 请求 Navex 停止 · {route.Target} · 任务 {route.Plan}");
                pi.GetIpcSubscriber<object>("Navex.Move.Stop").InvokeAction();
            }
            return;
        }
        // vnavmesh has only a global Stop. Never cancel a replacement or
        // a short step that has already yielded control to another caller.
        var points=pi.GetIpcSubscriber<List<Vector3>>("vnavmesh.Path.ListWaypoints");
        if(route.Radius!=BellStance.StepRadius && points.HasFunction &&
           PartnerFlag("vnavmesh.SimpleMove.PathfindInProgress")==false &&
           PartnerFlag("vnavmesh.Path.IsRunning")==true && points.InvokeFunc() is {Count:>0} path &&
           Vector3.Distance(path[^1],route.Goal)<=route.Radius+0.25f)
        {
            log.Information($"CrossSort 请求 vnavmesh 停止 · {route.Target} · 终点已核对");
            pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
        }
        else if(PartnerFlag("vnavmesh.Path.IsRunning")==true || PartnerFlag("vnavmesh.SimpleMove.PathfindInProgress")==true)
            log.Warning("CrossSort 无法确认 vnavmesh 路线归属，已停止本次任务。请检查角色移动。");
    }
}
