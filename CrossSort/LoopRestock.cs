using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed class LoopPickup(LoopRestockPlan plan,ulong owner,uint zone,bool wasOpen)
    {
        internal readonly LoopRestockPlan Plan=plan;
        internal readonly ulong Owner=owner;
        internal readonly uint Zone=zone;
        internal readonly bool WasOpen=wasOpen;
        internal readonly long Deadline=Environment.TickCount64+180000;
        internal RetainerTour? Read;
        internal TransferRun? Transfer;
    }

    private LoopPickup? loopPickup;
    // A replacement request or a manual tour must never inherit the exemption.
    private bool LoopRestockOwnsInventory=>loopPickup is {} pickup &&
        (pickup.Transfer!=null ? ReferenceEquals(run,pickup.Transfer) :
            pickup.Read!=null && ReferenceEquals(tour,pickup.Read) && run==null);

    private SupplyKit? LoopSupplyKit(string kit)=>IpcReady && Guid.TryParseExact(kit,"N",out var id) && id!=Guid.Empty
        ?settings.Kits.FirstOrDefault(k=>k.Id==id):null;
    private string LoopRestockKitName(string kit)=>LoopSupplyKit(kit)?.Name??"未选择有效物资清单";

    private bool PickLoopRestockKit(ref string kit)
    {
        if(!IpcReady || !ImGui.BeginCombo("##loopRestockKit",LoopRestockKitName(kit)))return false;
        var previous=kit;
        try
        {
            if(ImGui.Selectable("不选择",string.IsNullOrEmpty(kit)))kit="";
            foreach(var list in settings.Kits)
            {
                if(list.Id==Guid.Empty || list.Items.Count==0)continue;
                var key=list.Id.ToString("N");
                if(ImGui.Selectable($"{list.Name} · {list.Items.Count} 种###loop{key}",key==kit))kit=key;
                if(ImGui.IsItemHovered())
                    ImGui.SetTooltip(string.Join("\n",list.Items.Take(12).Select(p=>$"{Name(p.Key)} ×{p.Value.Total}"))+
                        (list.Items.Count>12?"\n…":""));
            }
        }
        finally{ImGui.EndCombo();}
        return kit!=previous;
    }

    private void ResetLoopRestock()
    {
        if(loopPickup is not {} pickup)return;
        bool owns=LoopRestockOwnsInventory;
        loopPickup=null;
        if(owns)EndTour("副本补货已停止，请核对已取物品。");
        if(!pickup.WasOpen && pickup.Owner==character && !InventoryTaskActive)
            opened=false;
    }

    private string TickLoopRestock(LoopRequest task)
    {
        var access=task.Access;
        // 临时清单不会写入角色存档，也不按同名或相同编号回退到保存的清单。
        var list=task.IsInventory?task.RestockKit:LoopSupplyKit(access.Kit);
        if(list==null)return "failed:请先选择有效的物资清单。";
        if(condition.Any(ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56,ConditionFlag.BoundByDuty95,
            ConditionFlag.InCombat,ConditionFlag.Unconscious) || gui.GameUiHidden || client.IsGPosing || client.IsPvP)
            return "failed:请在副本外、非战斗状态下补货。";
        if(InventoryTaskActive && !LoopRestockOwnsInventory || ipcRequest?.Active==true || companyTask!=null)
            return "failed:其他任务正在使用库存。";
        try
        {
            if(loopPickup is not {} pickup)return BeginLoopPickup(list,access.RestockFreeSlots);
            if(pickup.Owner!=character || pickup.Zone!=client.TerritoryType || !pickup.Plan.Matches(list,settings))
                return "failed:角色、区域或清单已改变。";
            if(Environment.TickCount64>=pickup.Deadline)return "failed:雇员补货超时，请核对背包。";
            if(!opened || settings.NoRetainers || tourWalkToBell)return "failed:补货已中止，请在雇员铃旁操作。";
            if(LoopRestockOwnsInventory)return "running";
            if(tourFailed || requiresRead)return "failed:"+(tourNotice==""?"请在雇员铃旁重新核对库存。":tourNotice);

            if(pickup.Transfer is {} transfer)
            {
                if(!transfer.Done || transfer.Pending!=null || transfer.TotalConfirmed!=transfer.Path.Count)
                    return "failed:未确认全部补货步骤，请核对背包。";
                var bag=Read(Bag,140);
                return bag!=null && bag.Count(slot=>slot==null)>=access.RestockFreeSlots &&
                    pickup.Plan.Missing(new("bag","背包",bag,DateTime.Now),settings)==0
                    ?"succeeded":"failed:背包实读未达到清单要求或预留空格不足。";
            }
            return StartLoopTransfers(pickup);
        }
        catch(InvalidOperationException e){return "failed:"+e.Message;}
    }

    private string BeginLoopPickup(SupplyKit list,int reserve)
    {
        var plan=new LoopRestockPlan(list,settings,reserve);
        var slots=Read(Bag,140);
        if(slots==null || !Ordered("bag"))return "failed:无法核实背包，请稍后重试。";
        if(plan.Missing(new("bag","背包",slots,DateTime.Now),settings)==0)return "succeeded";
        if(settings.NoRetainers || roster.Count>0 && !roster.Keys.Any(Included))
            return "failed:没有参与补货的雇员。";
        if(BellOpen() || Visible("InventoryBuddy") || UnsafeWindow() || BlockingReason()!="")
            return "failed:请靠近雇员铃并关闭其他交互窗口。";
        if(InventoryConflict() is {Length:>0} reason)return "failed:"+reason;

        // Both passes use a nearby bell only. Never enable travel, mounts,
        // crafting, the saddlebag, or any of the player's other active lists.
        var pickup=loopPickup=new(plan,character,client.TerritoryType,opened);
        try{StartTour(false);}
        finally
        {
            readBird=false;
            pickup.Read=tour;
        }
        return pickup.Read!=null?"running":"failed:请在雇员铃旁启动补货。";
    }

    private string StartLoopTransfers(LoopPickup pickup)
    {
        if(pickup.Read is not {Phase:TourPhase.Complete} read || !rosterVerified ||
            previewRead is not {} scan || scan.Owner!=pickup.Owner || scan.Zone!=pickup.Zone ||
            !scan.Keys.SetEquals(read.Queue.Select(r=>r.Key).Append("bag")))
            return "failed:未能实读当前角色的雇员库存。";
        List<Store> source=[];
        foreach(var key in scan.Keys)
        {
            if(!Included(key) || key!="bag" && !roster.ContainsKey(key) ||
                !stores.TryGetValue(key,out var store) || !Ordered(key))
                return "failed:本次实读的仓库范围发生变化。";
            source.Add(store);
        }
        var path=pickup.Plan.Build(source,settings,Name);
        if(path.Count==0)return pickup.Plan.Missing(stores["bag"],settings)==0?"succeeded":"failed:没有可取物品。";
        if(!scan.Covers(character,client.TerritoryType,Environment.TickCount64,path) || !CanUsePreview(path))
            return "failed:库存快照失效，未开始移动物品。";

        // Keep the exact verified route. The normal interactive NewRun enables
        // on-demand replanning and combines memberships from unrelated lists.
        failedStep=null;
        pickup.Transfer=run=new(path,character,client.TerritoryType)
        {
            LocatePhysical=LocatePhysical,AutoRecover=false,Fast=false,
            RestockIds=pickup.Plan.Batch.Pickup!.Keys.ToHashSet(),Notebook=pickup.Plan.Batch,
            Metrics=RunMetrics.Tracking(JournalConfirmed)
        };
        StartTour(false);
        return "running";
    }
}
