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

    private GearNavigation AvailablePath()
    {
        if(settings.GearPath==GearNavigation.Manual)return GearNavigation.Manual;
        bool nx=PartnerFlag("Navex.Nav.IsGroundReady")==true &&
            pi.GetIpcSubscriber<Vector3,int,float,ulong>("Navex.Move.To").HasFunction &&
            pi.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID").HasFunction &&
            pi.GetIpcSubscriber<object>("Navex.Move.Stop").HasAction;
        bool vn=PartnerFlag("vnavmesh.Nav.IsReady")==true &&
            pi.GetIpcSubscriber<Vector3,bool,float,bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo").HasFunction &&
            pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").HasAction;
        return GearOrder.Choose(settings.GearPath,nx,vn);
    }

    private ulong CurrentNavex()=>pi.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID").InvokeFunc();
    private bool VnavBusy()=>PartnerFlag("vnavmesh.Path.IsRunning")==true ||
        PartnerFlag("vnavmesh.SimpleMove.PathfindInProgress")==true;

    private class NavigationRun
    {
        public GearNavigation Walking=GearNavigation.Manual;
        public ulong Plan;
        public long WalkStarted;
        public string Message="准备核对交纳条件";
        public readonly InteractionApproach Arrival=new();
        public readonly PathEndpoint Endpoint=new();
        public bool Following=>Walking!=GearNavigation.Manual && !Endpoint.Stopped;
        public bool NativeRange;
    }

    private void ApproachGear(NavigationRun job,Vector3 position,string target,bool realTarget=false)
    {
        if(job.Endpoint.Waiting)return;
        float radius=realTarget && job==bellWalk?BellStance.ApproachRadius:InteractionApproach.StopRadius;
        var path=job.Walking;
        if(path!=GearNavigation.Manual)
        {
            long now=Environment.TickCount64;
            if(path==GearNavigation.Navex)
            {
                ulong active=CurrentNavex();
                if(active==job.Plan){job.Endpoint.Moving();return;}
                if(active!=0)throw new InvalidOperationException("其他寻路任务已接管移动，本次已停止。");
            }
            else if(VnavBusy() || now-job.WalkStarted<2000){job.Endpoint.Moving();return;}
            float distance=Vector3.Distance(objects.LocalPlayer!.Position,position);
            if(!job.Endpoint.Stopped)
                log.Information($"CrossSort {path} 路线结束 · {target} {distance:F2} 米 · 游戏范围 {(realTarget?job.NativeRange.ToString():"无目标")}");
            switch(job.Endpoint.Observe(now,distance,realTarget))
            {
                case EndpointAction.Recheck:
                    job.Message=$"已停止移动，复核{target}距离 {distance:F2} 米";return;
                case EndpointAction.WaitNearby:
                    job.Walking=GearNavigation.Manual;
                    job.Message=$"已靠近{target}，游戏尚未允许交互。请稍靠近，进入范围后自动继续。";
                    log.Warning($"CrossSort {target} 距离 {distance:F2} 米 · 游戏范围 {job.NativeRange} · 等待靠近");
                    return;
                case EndpointAction.StepCloser:
                    job.Walking=GearNavigation.Manual;
                    radius=PathEndpoint.CloseRadius;
                    break;
                default:
                    throw new InvalidOperationException($"{path} 寻路已结束，距离{target}还有 {distance:F2} 米，未能核实交互距离。");
            }
        }
        else path=AvailablePath();
        if(path==GearNavigation.Manual)
        {
            job.Message=(settings.GearPath==GearNavigation.Manual?"":"所选寻路暂不可用，")+"请靠近"+target+"。";
            return;
        }
        StartGearPath(job,path,position,target,radius);
    }

    private void StartGearPath(NavigationRun job,GearNavigation path,Vector3 position,string target,float radius)
    {
        if(VnavBusy() || pi.GetIpcSubscriber<ulong>("Navex.Move.CurrentPlanID").HasFunction && CurrentNavex()!=0)
            throw new InvalidOperationException("已有寻路任务，未接管移动。");
        if(path==GearNavigation.Navex)
        {
            job.Plan=pi.GetIpcSubscriber<Vector3,int,float,ulong>("Navex.Move.To").InvokeFunc(position,1,radius);
            if(job.Plan==0)throw new InvalidOperationException("Navex 未接受寻路。");
        }
        else if(!pi.GetIpcSubscriber<Vector3,bool,float,bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo")
                    .InvokeFunc(position,false,radius))
            throw new InvalidOperationException("vnavmesh 未接受寻路。");
        job.Walking=path;job.WalkStarted=Environment.TickCount64;
        job.Message=GearNavNames[(int)path]+(radius==PathEndpoint.CloseRadius?" 尝试再靠近":" 正在前往")+target;
        log.Information($"CrossSort {job.Message} · 距离 {Vector3.Distance(objects.LocalPlayer!.Position,position):F2} 米");
    }

    private void StopGearPath(NavigationRun job)
    {
        var path=job.Walking;
        job.Walking=GearNavigation.Manual;
        job.Endpoint.Reset();
        if(path==GearNavigation.Navex && job.Plan!=0 && CurrentNavex()==job.Plan)
            pi.GetIpcSubscriber<object>("Navex.Move.Stop").InvokeAction();
        if(path==GearNavigation.Vnavmesh && VnavBusy())
            pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction();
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
