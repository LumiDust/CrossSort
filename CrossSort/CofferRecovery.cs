using Dalamud.Game.Chat;
using Telepo=FFXIVClientStructs.FFXIV.Client.Game.UI.Telepo;
using Dalamud.Game.Text;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace CrossSort;

public sealed partial class Plugin
{
    private void OnCofferMessage(IHandleableChatMessage message)
    {
        if(message.LogKind!=XivChatType.ErrorMessage)return;
        if(bellSession.Phase==BellPhase.Opening)bellSession.PositionError(Environment.TickCount64,message.Message.TextValue);
        if(gearJob!=null)ObserveCofferError(message.Message.TextValue);
    }

    private void ObserveCofferError(string message)
    {
        if(gearJob is {Changing.Length:>0} changing)
        {
            var error=message.ReplaceLineEndings(" ").Trim();
            if(error!="" && changing.ChangeError!=error)
            {
                changing.ChangeError=error[..Math.Min(120,error.Length)];
                log.Information($"CrossSort 套装 {changing.ChangeSet+1} 切换至{changing.Changing} · 同期游戏提示 {changing.ChangeError}");
            }
            return;
        }
        var box=gearJob?.WalkingBox??gearJob;
        if(box is not {Step:GearStep.Opening,Opened:false} || box.Order.Leve!=null)return;
        var text=message.ReplaceLineEndings(" ").Trim();
        if(text=="" || box.UseError==text)return;
        box.UseError=text[..Math.Min(120,text.Length)];
        bool refused=box.Use.Rejected(Environment.TickCount64,text);
        log.Information($"CrossSort 开箱 #{box.Order.Item.Id} · 同期游戏提示 {box.UseError} · 忙碌拒绝 {refused}");
    }

    private unsafe bool CofferIdle(GearJob box,long now,out string reason)
    {
        var actions=ActionManager.Instance();
        var agent=AgentCabinet.Instance();
        reason=BlockingReason();
        if(reason!="")return false;
        if(BellOpen() || UnsafeWindow() || Visible("Request") || Visible("JournalResult") ||
           Visible("InventoryBuddy") || Visible("Cabinet") || Visible("CabinetWithdraw") ||
           agent!=null && agent->IsAgentActive())reason="等待退出当前交互";
        else if(actions==null || actions->AnimationLock!=0)reason="等待动作结束";
        else if(CofferInventoryBusy() || now-Interlocked.Read(ref lastInventoryChange)<900)
            reason="等待背包与兵装库同步";
        else if(!box.Order.Source.ByJob || box.Order.Target.OpeningJob==CurrentJob())
        {
            uint status=actions->GetActionStatus(ActionType.Item,box.Order.Item.Id);
            if(status!=0)reason=$"等待游戏允许开箱（状态 {status}）";
        }
        return reason=="";
    }

    private bool CofferReady(GearJob job,long now)
    {
        if(job.Use.Ready(now,CofferIdle(job,now,out var reason)))return true;
        job.Message=reason==""?"等待关柜后交互状态稳定":reason;
        return false;
    }

    private unsafe string CofferTimeout(GearJob box)
    {
        var order=box.Order;
        bool present=SingleGear(order.Item.Id,false,false)!=null;
        var missing=order.Outputs.Where(x=>SingleGear(x.Id,true,false)==null).Select(x=>x.Name).ToArray();
        string why=present?"箱子仍在，未核实开箱":"箱子已消耗，未核实全部产物";
        string error=box.UseError==""?"":" 游戏提示「"+box.UseError+"」。";
        log.Warning($"CrossSort 开箱 #{order.Item.Id} · {why} · 未核实 {string.Join("、",missing)}");
        return $"「{Name(order.Item.Id)}」{why}，已请求 {box.Use.Attempts} 次，未继续开箱。"+error;
    }

    private unsafe bool CofferVerified(GearJob route,GearJob box,long now)
    {
        var order=box.Order;
        bool present=SingleGear(order.Item.Id,false,false)!=null;
        if(order.OpenVerified(present,id=>SingleGear(id,true)!=null))return true;
        if(order.Leve!=null)return false;

        bool drops=order.Outputs.Any(x=>SingleGear(x.Id,true,false)!=null);
        bool idle=false;
        string reason="";
        if(box.Use.RetryPending)idle=CofferIdle(box,now,out reason);
        long inventoryAt=Interlocked.Read(ref lastInventoryChange);
        if(!box.Use.Retry(now,inventoryAt,present,drops,idle))
        {
            route.Message=box.Use.Exhausted?"已达重试上限，等待核对最后一次开箱结果":
                box.Use.RetryPending
                ?$"游戏暂不允许操作，{(reason==""?"等待状态稳定":reason)}后重试开箱 {box.Use.Attempts}/2"
                :!present || drops?"等待背包与兵装库同步全部产物":"已请求开箱，等待核对产物";
            return false;
        }

        // Replay only the same authorized operation. AuthorizeGear checks the
        // physical slot and the complete original source, including quality.
        if(box.Zone!=client.TerritoryType || box.Owner!=player.ContentId ||
           box.Storage==null && box.OpenConsent is not {Approved:true} ||
           box.CacheOpening && !CachedBox(order) || !box.CacheOpening && !box.CabinetChecked ||
           box==route && !AtGearActor(box,out _) ||
           order.Source.ByJob && CurrentJob()!=order.Target.OpeningJob ||
           box!=route && (route.InTransit!=null || LifeBusy() ||
               Telepo.Instance()==null ||
               Telepo.Instance()->ActiveTeleportRequest))
            throw new InvalidOperationException("开箱环境或授权已变化，取消重试。");
        if(box.Storage is {PendingCount:>0} queue)CheckCofferBatch(queue);
        CheckGearStart(order,true);
        var bag=Read(Bag,140);
        if(bag==null || !Ordered("bag"))return false;
        int slot=Array.FindIndex(bag,x=>x==order.Item);
        if(slot<0 || bag.Count(x=>x==null)<CabinetBatch.Required(order))
            throw new InvalidOperationException("箱子或背包空位有变化，取消重试。");
        if(inventoryAt!=Interlocked.Read(ref lastInventoryChange))return false;
        SendCoffer(box,slot,now);
        return false;
    }
}
