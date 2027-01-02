using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace CrossSort;

public sealed partial class Plugin
{
    private CompanyTask? companyTask;
    private readonly HashSet<string> companyRequests=new(StringComparer.OrdinalIgnoreCase);
    private long companyDeadline;
    private string companyNotice="";
    private CompanyPermissions? CompanyAccess=>config.CompanyAccess.GetValueOrDefault(character);
    private bool CompanySafe=>IpcReady && !InventoryTaskActive && ipcRequest?.Active!=true &&
        !client.IsGPosing && !client.IsPvP && loopTask==null &&
        !condition.Any(ConditionFlag.InCombat,ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56,
            ConditionFlag.BoundByDuty95,ConditionFlag.Unconscious) &&
        !gui.GameUiHidden && companyTask!=null && CompanyMatches(companyTask) &&
        client.TerritoryType==CompanyDesk(companyTask.Company).City;

    private bool CompanyMatches(CompanyTask task)=>
        task.Allowed(task.IsGeneral?null:CompanyAccess,character,player.GrandCompany.RowId);

    private unsafe string BeginCompanyTask(string raw,bool submit,bool general=false)
    {
        if(IpcBusy)return "failed:CrossSort 忙碌或角色未就绪。";
        var request=general?CompanyTask.ParseGeneral(raw):CompanyTask.Parse(raw);
        if(request==null || companyRequests.Contains(request.Id))return "failed:军团请求无效或已处理。";
        if(!CompanyMatches(request))
            return general?"failed:角色或军团与本次请求不符。":"failed:请用 /crosssort duty 核实当前角色、装备白名单、兑换物品及军票保留值。";
        if(!submit)return "ready";
        var inv=InventoryManager.Instance();
        if(inv==null || (request.Purchase?inv->GetCompanySeals(request.Company)<request.Threshold:
            inv->GetEmptySlotsInBag()>=request.Slots))return "failed:军票或背包已不满足触发条件。";
        companyTask=request;
        if(!CompanySafe){companyTask=null;return "failed:军部或角色状态不符。";}
        companyRequests.Add(request.Id);
        companyDeadline=Environment.TickCount64+5000;
        companyNotice=request.Purchase?"正在核实军票兑换。":"正在核实稀有品筹备。";
        return "running";
    }

    private string PollCompanyTask(string id,bool cancel,bool general=false)
    {
        if(!framework.IsInFrameworkUpdateThread || companyTask is not {} task || task.Id!=id || task.IsGeneral!=general)
            return "failed:军团操作已结束或请求编号无效。";
        string result;
        try
        {
            if(cancel || !CompanySafe || Environment.TickCount64>=companyDeadline)
                result="failed:任务已取消或中断。";
            else
            {
                companyDeadline=Environment.TickCount64+5000;
                var access=task.IsGeneral?null:CompanyAccess;
                if(task.Purchase)
                {
                    var terms=task.ExchangeTerms(access);
                    result=TickCompanyExchange(task.Product,terms.Reserve,terms.Limit,task.Threshold);
                }
                else result=TickCompanyDelivery(task,access);
            }
        }
        catch(Exception e)
        {
            log.Warning(e,"CrossSort 副本维护已停止");
            result="failed:无法核验交互窗口或库存。";
        }
        if(result=="succeeded")
        {
            var skipped=companyDelivery?.CapacityBlocked==true;
            var message=task.CompletionNotice(companyDelivery?.Count??0,skipped);
            if(skipped && task.IsGeneral)log.Information($"CrossSort {message}");
            EndCompanyTask(message);
        }
        else if(result!="running")EndCompanyTask(result);
        return result;
    }

    private void EndCompanyTask(string message)
    {
        if(companyTask==null)return;
        companyTask=null;
        companyNotice=message;
        companyDelivery=null;
        ResetCompanyExchange();
        dirty=true;
    }
}
