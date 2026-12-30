using Dalamud.Game.ClientState.Conditions;

namespace CrossSort;

public sealed partial class Plugin
{
    private LoopRequest? loopTask;
    private long loopDeadline;
    private uint loopZone;
    private bool LoopSafe=>loopTask is {} task && IpcReady && task.Owner==character &&
        client.TerritoryType==loopZone && task.Access==CompanyAccess?.Maintenance &&
        (!InventoryTaskActive || task.Action==5 && LoopRestockOwnsInventory) &&
        !gui.GameUiHidden && !client.IsGPosing && !client.IsPvP && companyTask==null && ipcRequest?.Active!=true &&
        !condition.Any(ConditionFlag.InCombat,ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56,
            ConditionFlag.BoundByDuty95,ConditionFlag.Unconscious);

    private string BeginLoopTask(string raw)
    {
        if(IpcBusy)return "failed:CrossSort 忙碌或角色未就绪。";
        var task=LoopRequest.Parse(raw,character,CompanyAccess?.Maintenance);
        if(task==null || companyRequests.Contains(task.Id))
            return "failed:请求无效或尚未授权。请在 /crosssort duty 核对当前角色的副本维护设置。";
        loopZone=client.TerritoryType;
        loopTask=task;
        if(!LoopSafe){loopTask=null;return "failed:请在非战斗状态、副本外操作。";}
        companyRequests.Add(task.Id);
        loopDeadline=Environment.TickCount64+5000;
        companyNotice=task.Action switch{2=>"正在精炼魔晶石。",3=>"正在开装备箱。",4=>"正在分解装备。",_=>"正在从雇员补货。"};
        return "running";
    }

    private string PollLoopTask(string id,bool cancel)
    {
        if(!framework.IsInFrameworkUpdateThread || loopTask is not {} task || task.Id!=id)
            return "failed:副本维护已结束或请求编号无效。";
        string result;
        try
        {
            if(cancel || Environment.TickCount64>=loopDeadline || !LoopSafe)
                result="failed:维护已取消、超时或授权已变更。";
            else
            {
                loopDeadline=Environment.TickCount64+5000;
                var access=task.Access;
                result=task.Action switch
                {
                    2=>TickLoopMateria(),
                    3=>TickLoopItems(true,access.CofferId,access.CofferLimit),
                    4=>TickLoopItems(false,access.DesynthId,access.DesynthLimit),
                    5=>TickLoopRestock(access.Kit),
                    _=>"failed:未知操作。"
                };
            }
        }
        catch(Exception e)
        {
            log.Warning(e,"CrossSort 副本维护已停止");
            result="failed:无法核实背包或交互状态。";
        }
        if(result!="running")EndLoopTask(result=="succeeded"?"本次副本维护已完成。":result);
        return result;
    }

    private void EndLoopTask(string message)
    {
        if(loopTask is not {} task)return;
        loopTask=null;
        companyNotice=message;
        dirty=true;
        switch(task.Action)
        {
            case 2: ResetLoopMateria();break;
            case 3: case 4: ResetLoopItems();break;
            case 5: ResetLoopRestock();break;
        }
    }
}
