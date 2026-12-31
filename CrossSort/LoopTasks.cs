using Dalamud.Game.ClientState.Conditions;
using Item=Lumina.Excel.Sheets.Item;

namespace CrossSort;

public sealed partial class Plugin
{
    private LoopRequest? loopTask;
    private long loopDeadline;
    private uint loopZone;
    private bool LoopSafe=>loopTask is {} task && IpcReady && task.Matches(character,task.IsInventory?null:CompanyAccess?.Maintenance) &&
        client.TerritoryType==loopZone &&
        (!InventoryTaskActive || task.Action==5 && LoopRestockOwnsInventory) &&
        !gui.GameUiHidden && !client.IsGPosing && !client.IsPvP && companyTask==null && ipcRequest?.Active!=true &&
        !condition.Any(ConditionFlag.InCombat,ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56,
            ConditionFlag.BoundByDuty95,ConditionFlag.Unconscious);

    private string BeginLoopTask(string raw,LoopChannel channel)
    {
        if(IpcBusy)return "failed:CrossSort 忙碌或角色未就绪。";
        bool inventory=channel!=LoopChannel.Duty;
        var task=inventory?LoopRequest.ParseInventory(raw,character,channel==LoopChannel.Desynth)
            :LoopRequest.Parse(raw,character,CompanyAccess?.Maintenance);
        if(task==null || companyRequests.Contains(task.Id))
            return inventory?"failed:背包维护请求无效、已处理或缺少目标。":
                "failed:请求无效、已处理或缺少目标。请在 /crosssort duty 核对当前角色的副本维护设置。";
        if(inventory && InventoryTargetError(task) is {} reason)return "failed:"+reason;
        loopZone=client.TerritoryType;
        loopTask=task;
        if(!LoopSafe){loopTask=null;return "failed:请在非战斗状态、副本外操作。";}
        companyRequests.Add(task.Id);
        loopDeadline=Environment.TickCount64+5000;
        companyNotice=task.Action switch{2=>"正在精炼魔晶石。",3=>"正在开装备箱。",4=>"正在分解装备。",_=>"正在从雇员补货。"};
        return "running";
    }

    private string? InventoryTargetError(LoopRequest task)
    {
        try
        {
            var sheet=data.GetExcelSheet<Item>();
            if(task.Action==4)
            {
                if(task.Desynth is {ProtectGearsetter:true} && !GearsetterAvailable())
                    return "无法通过 Gearsetter 查询套装升级推荐，未开始分解。";
                if(task.Desynth is {Mask:>0})return null;
                var target=task.Access;
                return sheet.GetRowOrDefault(target.DesynthId) is {} gear &&
                    target.CanDesynth(gear.LevelItem.RowId,gear.Rarity) && LoopItemAllowed(false,target.DesynthId)
                    ?null:"分解目标不符合品级、稀有度或装备保护规则。";
            }
            if(task.RestockKit is not {} list)return "补货清单无效。";
            foreach(var (id,amount) in list.Items)
            {
                if(sheet.GetRowOrDefault(id) is not {} item || !LoopItemsRules.RestockCandidate(item,amount.Hq>0))
                    return "补货物品或指定的品质无效。";
                if(!settings.CanRefill(id))return "背包规则禁止补货，未开始取货。";
            }
            return null;
        }
        catch(Exception e)
        {
            log.Warning(e,"无法核实背包维护目标");
            return "无法核实背包维护目标。";
        }
    }

    private string PollLoopTask(string id,bool cancel,LoopChannel channel)
    {
        if(!framework.IsInFrameworkUpdateThread || loopTask is not {} task || !task.Accepts(id,channel))
            return "failed:副本维护已结束或请求编号无效。";
        string result;
        try
        {
            if(cancel || Environment.TickCount64>=loopDeadline || !LoopSafe)
                result="failed:维护已取消、超时或角色状态与设置已变化。";
            else
            {
                loopDeadline=Environment.TickCount64+5000;
                var access=task.Access;
                result=task.Action switch
                {
                    2=>TickLoopMateria(access),
                    3=>TickLoopItems(true,access),
                    4=>TickLoopItems(false,access,task.Desynth),
                    5=>TickLoopRestock(task),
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
