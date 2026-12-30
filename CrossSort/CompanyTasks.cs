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
        !condition.Any(ConditionFlag.InCombat,ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56) &&
        !gui.GameUiHidden && companyTask!=null && companyTask.Allowed(CompanyAccess,character,player.GrandCompany.RowId) &&
        client.TerritoryType==CompanyDesk(companyTask.Company).City;

    private unsafe string BeginCompanyTask(string raw,bool submit)
    {
        if(IpcBusy)return "failed:CrossSort 忙碌或角色未就绪。";
        var request=CompanyTask.Parse(raw);
        if(request==null || companyRequests.Contains(request.Id))return "failed:副本请求无效或已处理。";
        if(!request.Allowed(CompanyAccess,character,player.GrandCompany.RowId))
            return "failed:请用 /crosssort duty 核实角色授权、白名单、兑换物品及军票保留值。";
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

    private string PollCompanyTask(string id,bool cancel)
    {
        if(!framework.IsInFrameworkUpdateThread || companyTask is not {} task || task.Id!=id)
            return "failed:副本维护已结束或请求编号无效。";
        string result;
        try
        {
            if(cancel || !CompanySafe || Environment.TickCount64>=companyDeadline)
                result="failed:任务已取消或中断。";
            else
            {
                companyDeadline=Environment.TickCount64+5000;
                var access=CompanyAccess!;
                result=task.Purchase
                    ? TickCompanyExchange(task.Product,Math.Max(task.Reserve,access.Reserve),Math.Min(task.Quantity,access.Limit),task.Threshold)
                    : TickCompanyDelivery(task,access);
            }
        }
        catch(Exception e)
        {
            log.Warning(e,"CrossSort 副本维护已停止");
            result="failed:无法核验交互窗口或库存。";
        }
        if(result!="running")EndCompanyTask(result=="succeeded"?"本次军团维护已完成。":result);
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
