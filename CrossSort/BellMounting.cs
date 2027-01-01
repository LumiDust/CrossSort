using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly BellMount bellMount=new();
    private string mountStatus="";
    private bool AutoBellWalk=>settings.WalkToBell && settings.GearPath!=GearNavigation.Manual;

    private MountPhase RideState()
    {
        if(condition[ConditionFlag.RidingPillion])return MountPhase.Passenger;
        if(condition.Any(ConditionFlag.InFlight,ConditionFlag.Diving))return MountPhase.Air;
        if(condition.Any(ConditionFlag.Mounting,ConditionFlag.Mounting71,ConditionFlag.MountOrOrnamentTransition))
            return MountPhase.Transition;
        if(condition[ConditionFlag.Mounted])
            return condition.Any(ConditionFlag.Jumping,ConditionFlag.Jumping61,ConditionFlag.BeingMoved)
                ?MountPhase.Transition:MountPhase.Ground;
        return MountPhase.Off;
    }

    // Review screens may admit a mounted request. Only the framework tick of an
    // explicit operation can request the dismount, after checking the owner and UI.
    private string PickupBlock()=>BlockingReason(AutoBellWalk);
    private static unsafe bool ActionIdle()
    {
        var actions=ActionManager.Instance();
        return actions!=null && !actions->ActionQueued && actions->AnimationLock==0;
    }

    private bool OtherRouteActive()=>LifeBusy() || NavigationBusy();

    private bool WaitForBellMount(long now)=>WaitForMount(bellWalk,bellMount,now);

    private unsafe bool WaitForMount(NavigationRun job,BellMount mount,long now)
    {
        if(job.Following)return true;
        var phase=RideState();
        if(phase==MountPhase.Off && !mount.Pending)return false;
        bool idle=mount.Pending && phase is MountPhase.Ground or MountPhase.Off &&
            ActionIdle() && !OtherRouteActive() && InventoryConflict(false)=="";
        var step=mount.Step(now,phase,idle);
        string text;
        switch(step)
        {
            case MountStep.Ready:
                mountStatus="";
                log.Information("CrossSort 已下骑且动作队列空闲，继续核对仓库。");
                return false;
            case MountStep.Land:
                text="请先落地或浮出水面，站稳后自动继续。";break;
            case MountStep.Manual:
                text="请手动下坐骑，站稳后自动继续。";break;
            case MountStep.Dismount:
                var actions=ActionManager.Instance();
                bool sent=actions!=null && RideState()==MountPhase.Ground && ActionIdle() &&
                    data.GetExcelSheet<Lumina.Excel.Sheets.GeneralAction>().GetRowOrDefault(BellMount.ActionId)?.Name.ToString()=="跳下" &&
                    actions->GetActionStatus(ActionType.GeneralAction,BellMount.ActionId)==0 &&
                    actions->UseAction(ActionType.GeneralAction,BellMount.ActionId);
                text=sent?"已请求下坐骑，等待动作结束。":"当前无法自动下骑，请手动下坐骑后继续。";
                break;
            default:
                text="等待坐骑切换及其他动作结束…";break;
        }
        job.Message=text;
        if(job!=bellWalk)return true;
        if(text!=mountStatus)log.Information("CrossSort 仓库寻路 · "+text);
        mountStatus=text;
        bellSession.Walking(text);
        return true;
    }
}
