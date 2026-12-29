using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private (Vector3 From,Vector3 To,Task<List<Vector3>> Path)? bellStepCheck;
    private Vector3? bellStepGoal;
    private bool CanStepAtBell=>allowBellWalk && AutoBellWalk && !bellFault &&
        (tour is {BeforeFirstBell:true} || tour==null && run==null && gate==null);

    // A rejected interaction is not a reason to re-enter city selection or travel.
    // Probe locally, issue at most one short ground path, and keep manual movement available.
    private void StepAtBell(ulong id,Vector3 playerPosition,Vector3 bell)
    {
        if(!CanStepAtBell || id!=bellSession.RetryTarget || OtherRouteActive())return;
        try
        {
            var path=AvailablePath();
            if(path==GearNavigation.Navex)
            {
                var project=pi.GetIpcSubscriber<Vector3,Vector3,Vector3?>("Navex.Query.Ground.NearestPoint");
                var direct=pi.GetIpcSubscriber<Vector3,Vector3,bool>("Navex.Query.Ground.HasLineOfSight");
                if(project.HasFunction && direct.HasFunction)
                    foreach(var goal in BellStance.Options(playerPosition,bell))
                    {
                        if(project.InvokeFunc(goal,new Vector3(0.3f,0.4f,0.3f)) is not {} point ||
                           !BellStance.Safe(playerPosition,bell,goal,point) || !direct.InvokeFunc(playerPosition,point))continue;
                        StartGearPath(bellWalk,path,point,"雇员铃新站位",BellStance.StepRadius);
                        TrackBellStep(id,point);
                        return;
                    }
            }
            else if(path==GearNavigation.Vnavmesh)
            {
                var project=pi.GetIpcSubscriber<Vector3,float,float,Vector3?>("vnavmesh.Query.Mesh.NearestPoint");
                var route=pi.GetIpcSubscriber<Vector3,Vector3,bool,Task<List<Vector3>>>("vnavmesh.Nav.Pathfind");
                if(project.HasFunction && route.HasFunction)
                    foreach(var goal in BellStance.Options(playerPosition,bell))
                    {
                        if(project.InvokeFunc(goal,0.3f,0.4f) is not {} point ||
                           !BellStance.Safe(playerPosition,bell,goal,point))continue;
                        if(route.InvokeFunc(playerPosition,point,false) is not {} pathCheck)continue;
                        bellStepCheck=(playerPosition,point,pathCheck);
                        return;
                    }
            }
            log.Information("CrossSort 未找到可直达的开铃站位，等待手动移步。");
        }
        catch(Exception ex){log.Warning(ex,"CrossSort 无法核对开铃站位，等待手动移步。");}
    }

    // Run only after the same UI, owner, focus and idle checks as a real retry.
    // Never block a game frame on a path query or start moving from a continuation.
    private bool WaitForBellStepCheck(ulong id,Vector3 position)
    {
        if(bellStepCheck is not {} check)return false;
        if(Vector3.Distance(position,check.From)>0.1f)
        {
            bellStepCheck=null;
            return false;
        }
        if(!check.Path.IsCompleted)return true;
        bellStepCheck=null;
        try
        {
            var move=pi.GetIpcSubscriber<List<Vector3>,bool,object>("vnavmesh.Path.MoveTo");
            if(check.Path.IsCompletedSuccessfully && check.Path.Result is {} steps &&
               BellStance.ShortPath(position,check.To,steps) && move.HasAction &&
               AvailablePath()==GearNavigation.Vnavmesh && !OtherRouteActive())
            {
                // Use only the verified segment. Do not queue another path search.
                move.InvokeAction(steps,false);
                bellWalk.Walking=GearNavigation.Vnavmesh;
                bellWalk.WalkStarted=Environment.TickCount64;
                TrackBellStep(id,check.To);
                log.Information("CrossSort vnavmesh 正在前往雇员铃新站位");
            }
            else log.Information("CrossSort 未能核实开铃短路线，等待手动移步。");
        }
        catch(Exception ex){log.Warning(ex,"CrossSort 开铃补走不可用，等待手动移步。");}
        return true;
    }

    private void TrackBellStep(ulong id,Vector3 point)
    {
        bellStepGoal=point;
        walkBellId=id;
        bellWalk.Arrival.Reset();
    }

    private bool FinishingBellStep(long now,Vector3 position)
    {
        if(bellWalk.Walking==GearNavigation.Manual)return false;
        long elapsed=now-bellWalk.WalkStarted;
        bool active=bellWalk.Walking==GearNavigation.Navex?CurrentNavex()==bellWalk.Plan:VnavBusy() || elapsed<600;
        if(active && elapsed<2000 && bellStepGoal is {} goal &&
           Vector3.Distance(position,goal) is >BellStance.StepRadius and <=1.5f)return true;
        StopBellWalk();
        bellWalk.Arrival.Reset();
        log.Information("CrossSort 开铃补走结束 · "+(bellSession.ChangedPosition(position)?"已移步，等待站稳":"位置未变，等待手动移步"));
        return true;
    }
}
