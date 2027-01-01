using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private static readonly string[] GearNavNames=["自动（优先 Navex）","Navex","vnavmesh","自行走到附近"];
    private static readonly string[] DeliveryModules=["AutoTalkSkip","AutoQuestComplete","AutoRequestItemSubmit"];
    private void GearPathSettings()
    {
        int id=(int)settings.GearPath;
        ImGui.SetNextItemWidth(180*Scale);
        if(ImGui.Combo("##gearPath",ref id,GearNavNames,GearNavNames.Length))
        {settings.GearPath=(GearNavigation)id;SavePreferences();}
    }

    // Navex can jump on a ground path. Keep the same plan and deadline,
    // but do not check arrival, interact or open a coffer while airborne.
    private bool WaitForRouteLanding(NavigationRun job,bool jumpOnly,long now)
    {
        if(!jumpOnly)
        {
            job.JumpStarted=null;
            return false;
        }
        if(job.JumpStarted is {} start)return job.Following || now-start<5000;
        job.JumpStarted=now;
        job.Arrival.Reset();
        log.Information("CrossSort 寻路中跳跃 · 落地后再检查交互");
        return true;
    }

    private void ApproachGear(NavigationRun job,Vector3 position,string target,bool realTarget=false)
    {
        if(job.Endpoint.Waiting)return;
        // Travel to an aethernet shard can share this job before we enter
        // the inn's territory. Only the actual clerk leg uses desk positions.
        var desk=job is GearJob {Step:GearStep.Locate,Repair:null,Inn:{} visit} gear &&
            visit.Stop.City==client.TerritoryType?gear:null;
        if(desk!=null && desk.Desk.Paused(objects.LocalPlayer!.Position))return;
        float radius=realTarget && job==bellWalk?BellStance.ApproachRadius:InteractionApproach.StopRadius;
        long now=Environment.TickCount64;
        if(WaitForRoute(job,now,objects.LocalPlayer!.Position))return;
        var path=AvailablePath();
        if(job.Endpoint.Stopped)
        {
            float distance=Vector3.Distance(objects.LocalPlayer.Position,position);
            var action=job.Endpoint.Observe(now,distance,realTarget);
            if(desk!=null && action!=EndpointAction.Recheck)
            {
                // The provider has no active plan and the live interaction
                // check is still false. Try another spot, never a new hop.
                job.Endpoint.Reset();
            }
            else switch(action)
            {
                case EndpointAction.Recheck:
                    job.Message=desk!=null?$"正在核对{target}的寻路结果 · 剩余 {distance:F1} 米":
                        $"已停止移动，复核{target}距离 {distance:F2} 米";return;
                case EndpointAction.WaitNearby:
                    job.Message=$"已靠近{target}，游戏尚未允许交互。请稍靠近，进入范围后自动继续。";
                    log.Warning($"CrossSort {target} 距离 {distance:F2} 米 · 游戏范围 {job.NativeRange} · 等待靠近");
                    return;
                case EndpointAction.StepCloser:
                    radius=PathEndpoint.CloseRadius;
                    break;
                case EndpointAction.Replan:
                    log.Information($"CrossSort 寻路返回失败 · 重新规划到{target}的步行路线一次 · 距离 {distance:F2} 米");
                    break;
                default:
                    throw new InvalidOperationException($"{path} 寻路已结束，距离{target}还有 {distance:F2} 米，未能核实交互距离。");
            }
        }
        if(path==GearNavigation.Manual)
        {
            job.Message=(settings.GearPath==GearNavigation.Manual?"":"所选寻路暂不可用，")+"请靠近"+target+"。";
            return;
        }
        if(desk!=null)
        {
            WalkToDesk(desk,path,position,target,realTarget);
            return;
        }
        StartGearPath(job,path,position,target,radius);
    }

    private void WalkToDesk(GearJob job,GearNavigation path,Vector3 position,string target,bool live)
    {
        Vector3 playerPosition=objects.LocalPlayer!.Position;
        Func<Vector3,Vector3?>? project=null;
        Func<Vector3,Vector3,bool>? connected=null;
        if(path==GearNavigation.Navex)
        {
            var nearest=pi.GetIpcSubscriber<Vector3,Vector3,Vector3?>("Navex.Query.Ground.NearestPoint");
            var link=pi.GetIpcSubscriber<Vector3,Vector3,bool>("Navex.Query.Ground.IsConnected");
            if(nearest.HasFunction)project=p=>nearest.InvokeFunc(p,new Vector3(0.6f,0.8f,0.6f));
            if(link.HasFunction)connected=(from,to)=>link.InvokeFunc(from,to);
        }
        else
        {
            var nearest=pi.GetIpcSubscriber<Vector3,float,float,Vector3?>("vnavmesh.Query.Mesh.NearestPoint");
            if(nearest.HasFunction)project=p=>nearest.InvokeFunc(p,0.6f,0.8f);
        }
        if(job.Desk.Pick(job.Inn!.Stop,playerPosition,position,live,project,connected) is not {} spot)
        {
            job.Message=$"未找到通往{target}的可用路线，请手动靠近接待人，进入交互范围后继续。";
            log.Warning($"CrossSort {path} 旅馆寻路受阻 · {target} · 已尝试 {job.Desk.Attempts} 个站位 · 等待靠近");
            return;
        }
        StartGearPath(job,path,spot,target,InnApproach.Radius);
        job.Message=$"{path} 正在前往{target} · 站位 {job.Desk.Attempts}/{InnApproach.Limit}";
        log.Information($"CrossSort {path} 旅馆站位 {job.Desk.Attempts} · {spot} · NPC 已加载 {live} · 连通性检查 {connected!=null}");
    }

    private bool? DeliveryEnabled(string module)
    {
        var ipc=pi.GetIpcSubscriber<string,bool?>("DailyRoutines.IsModuleEnabled");
        return ipc.HasFunction?ipc.InvokeFunc(module):null;
    }

    // Borrow only disabled modules for this interaction. Never invoke the
    // repeating batch leve module or change the user's saved DR preferences.
    private bool PrepareDelivery(GearJob job)
    {
        foreach(string module in DeliveryModules)
        {
            if(DeliveryEnabled(module)==true)continue;
            if(!job.Borrowed.Contains(module))
            {
                if(!pi.GetIpcSubscriber<string,bool,bool>("DailyRoutines.LoadModule").InvokeFunc(module,false))
                    throw new InvalidOperationException("DR 无法启用 "+module);
                job.Borrowed.Add(module);
            }
            return false;
        }
        return true;
    }
    private bool ReleaseDelivery(GearJob job)
    {
        bool ok=true;
        foreach(var module in job.Borrowed.AsEnumerable().Reverse())
        {
            try
            {
                if(!pi.GetIpcSubscriber<string,bool,bool,bool>("DailyRoutines.UnloadModule")
                    .InvokeFunc(module,false,false))ok=false;
            }
            catch(Exception ex){ok=false;log.Warning(ex,"CrossSort 释放 DR 模块失败 "+module);}
        }
        job.Borrowed.Clear();
        return ok;
    }
}
