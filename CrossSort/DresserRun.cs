using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace CrossSort;

public sealed partial class Plugin
{
    private const string DresserAddon="MiragePrismPrismBox";
    private enum DresserPhase { Start, Leaving, Inspect, Approach, Loading, Restore, Deposit, Between }
    private sealed class DresserTask(DresserReview review,GearOrder[] orders)
    {
        internal readonly DresserReview Review=review;
        internal readonly GearOrder[] Orders=orders;
        internal readonly DresserTransfer Transfer=new(review);
        internal DresserPhase Phase,AfterClose;
        internal uint Window,DepositWindow;
        internal readonly HashSet<uint> Deposited=[],Deferred=[],Skipped=[];
        internal readonly CofferUse Exit=new();
        internal long Earliest;
        internal bool WaitingForCabinet=>Phase==DresserPhase.Inspect;
    }

    private bool DresserBlocked()=>gui.GameUiHidden || client.IsGPosing || client.IsPvP ||
        BellOpen() || UnsafeWindow() || Visible("InventoryBuddy") || Visible("Request") ||
        Visible("JournalResult") || Visible("Repair") || Visible("Talk") || Visible("CabinetWithdraw") ||
        Visible("MiragePrismMiragePlate") || Visible("MiragePrismMiragePlateConfirm") ||
        Visible("MiragePrismPrismSetConvert") || Visible("MiragePrismPrismSetConvertC");

    private int CheckDresserPlan(DresserSlot[] selection)
    {
        if(Running || sortDialog || native!=null || production!=null || repairUntil!=0 || ipcRequest?.Active==true ||
           !GalleryReady || !opened || DresserBlocked() || Visible("SelectString") || Visible("Cabinet"))
            throw new InvalidOperationException("请结束其他交互或任务后再转存。");
        if(InventoryConflict() is {Length:>0} conflict)throw new InvalidOperationException(conflict);
        bool Nearby(string name)=>objects.Any(x=>x.Address!=0 &&
            x.ObjectKind is ObjectKind.EventObj or ObjectKind.HousingEventObject && x.Name.TextValue==name);
        if(!InnStop.All.Any(x=>x.Room==client.TerritoryType) &&
           (!Nearby("收藏柜") || !Visible(DresserAddon) && !Nearby("投影台")))
            throw new InvalidOperationException("请先进入有投影台和收藏柜的客房。转存不会跨区传送。");
        if(DresserData is not {} snapshot || Visible(DresserAddon) && !DresserLive ||
           !TryReadDresserCarry(out var carry,out int free))
            throw new InvalidOperationException("等待投影台、背包和兵装库稳定后重试。");
        if(free==0)throw new InvalidOperationException("背包已满。请先腾出至少 1 格，即可自动分批转存。");
        var sets=RegisteredGear();var reserved=DresserReserved();
        foreach(var slot in selection)
        {
            if(!snapshot.Items.Contains(slot))throw new InvalidOperationException(Name(slot.Id)+" · 投影台格位或保护状态已变，请重新勾选。");
            string reason=DresserBlock(slot,snapshot,carry,sets,reserved);
            if(reason!="")throw new InvalidOperationException(Name(slot.Id)+" · "+reason);
        }
        return free;
    }

    private void StartDresserTransfer(DresserReview review,long now)
    {
        if(!ReferenceEquals(review,transferReview) || !review.Valid(character,client.TerritoryType,settings.GearPath,now,transferConsent) ||
           transferPicks.Count!=review.Slots.Length || review.Slots.Any(x=>transferPicks.GetValueOrDefault(x.Id)!=x) ||
           !review.CheckCabinet && !FreshCabinetRead)
            throw new InvalidOperationException("转存清单、路线或登录状态已变化，请重新确认。");
        int free=CheckDresserPlan(review.Slots);
        var items=data.GetExcelSheet<Item>();
        gearIndex??=new(data.GetExcelSheet<CraftLeve>(),data.GetExcelSheet<Cabinet>(),id=>items.GetRowOrDefault(id));
        var orders=review.Slots.Select(s=>
        {
            var source=gearIndex.Get(s.Id);
            if(source.Box || source.Uses is not [{Cabinet:not null} use] || use.Id!=s.Id)
                throw new InvalidOperationException(Name(s.Id)+" · 无法核对收藏柜目录。");
            var stack=Make(s.Id,false,1);
            if(stack.Locked || stack.Limit!=1)throw new InvalidOperationException(Name(s.Id)+" · 物品状态异常。");
            return new GearOrder(source,use,null,[use],null,new("dresser",s.Slot),stack,null);
        }).ToArray();
        var task=new DresserTask(review,orders);
        task.Transfer.FitWave(free);
        StopBell();
        var job=new GearJob(orders[0],character){Dresser=task,Zone=review.Zone};
        job.Enter(GearStep.Dresser,"检查投影台与收藏柜",20);
        ResetDresserReview();failedStep=null;tourFailed=false;tourNotice="";
        gearJob=job;
        log.Information($"CrossSort 投影台转存已确认 · {orders.Length} 件 · 背包空 {free} 格 · 先核对收藏柜 {review.CheckCabinet}");
    }

    private static void DresserLeaving(GearJob job,DresserTask task,long now,DresserPhase next)
    {
        task.Phase=DresserPhase.Leaving;task.AfterClose=next;
        task.Exit.Ready(now,false);task.Exit.Closing(now);task.Window=0;
        job.Actor=0;job.Arrival.Reset();
        job.Enter(GearStep.Dresser,"等待交互完全结束和库存稳定",25);
    }

    private unsafe void CloseDresser(GearJob job,DresserTask task,long now,DresserPhase next)
    {
        var win=Ready(DresserAddon);
        var agent=AgentMiragePrismPrismBox.Instance();
        if(win==null || win->Id==0 || win->Id!=task.Window || !DresserLive || win->NumBlockingAddons!=0 ||
           agent==null || !agent->IsAgentActive() || agent->GetAddonId()!=win->Id || task.Transfer.Pending)
            throw new InvalidOperationException("投影台状态已变，未关闭窗口。");
        DresserLeaving(job,task,now,next);
        agent->Hide();
    }

    // The ordinary cabinet state machine only opens the deposit list on this
    // first visit. Never let this branch enter Bind or Store before receipt.
    private unsafe void FinishDresserInspection(GearJob job,DresserTask task,long now)
    {
        if(!cabinetReady || cabinetCache?.ReadThisLogin!=true || cabinetWarning!="")
        {job.Message="等待收藏柜完成本次登录的实读";return;}
        var win=Ready("Cabinet");
        var agent=AgentCabinet.Instance();
        if(win==null || win->Id==0 || win->NumBlockingAddons!=0 || agent==null || !agent->IsAgentActive() || agent->GetAddonId()!=win->Id)
            throw new InvalidOperationException("收藏柜有其他弹窗或无法核对放入窗口。");
        foreach(var order in task.Orders)
            if(InCabinet(order.Target.Cabinet!)!=false || cabinetCache.Contains(order.Item.Id)!=false)
                throw new InvalidOperationException(order.Target.Name+" · 已收录或状态未知，未取出。请重新勾选。");
        DresserLeaving(job,task,now,DresserPhase.Approach);
        agent->Hide();
    }

    private unsafe void ApproachDresser(GearJob job,DresserTask task,long now)
    {
        if(BlockingReason()!="" || Visible(DresserAddon) || Visible("Cabinet"))
            throw new InvalidOperationException("前往投影台时出现其他交互。");
        if(!AtGearActor(job,out var actor))
        {
            if(actor==null){job.Message="等待当前区域的投影台加载";return;}
            job.Arrival.Reset();ApproachGear(job,actor.Position,"投影台",true);return;
        }
        StopGearPath(job);
        if(!job.Arrival.Settled(actor!.GameObjectId,objects.LocalPlayer!.Position,now))return;
        var targets=TargetSystem.Instance();
        var obj=(NativeObject*)actor.Address;
        if(obj==null || targets==null || actor.Name.TextValue!="投影台" || actor.GameObjectId==0)
            throw new InvalidOperationException("无法核实投影台目标。");
        if(targets->GetTargetObject()!=obj)targets->SetHardTarget(obj);
        if(targets->GetTargetObject()!=obj)throw new InvalidOperationException("未选中投影台。");
        job.Actor=actor.GameObjectId;task.Phase=DresserPhase.Loading;
        job.Enter(GearStep.Dresser,"等待投影台完成加载",20);
        targets->InteractWithObject(obj,true);
    }

    private void DresserHandoff(GearJob job,DresserTask task)
    {
        var storage=task.Transfer.BindStorage(task.Orders,id=>BatchPiece(id,true));
        if(!ReferenceEquals(job.Order,storage.Current))
            throw new InvalidOperationException("待收纳装备与本批起点不符。");
        foreach(var order in storage.Plan.Lines)
        {
            CheckGearProtection(order);
            if(cabinetCache?.Contains(order.Item.Id)!=false)
                throw new InvalidOperationException("收录状态变化，已取出的装备保留在身上。");
        }
        task.Phase=DresserPhase.Deposit;
        job.Storage=storage;
        job.Actor=0;job.CabinetChecked=false;job.Arrival.Reset();
        job.Enter(GearStep.Locate,$"本批已取出 {storage.Plan.Lines.Length} 件，前往收藏柜收纳",120);
    }

    // A completed queue is never polled again. Wait for the game inventory
    // and the two matching cabinet reads before closing our deposit window.
    private unsafe void ReturnForDresserWave(GearJob job,DresserTask task,long now)
    {
        var transfer=task.Transfer;
        if(job.Storage is not {} queue || transfer.Complete || Visible(DresserAddon))
            throw new InvalidOperationException("无法确认本批转存结果。");
        var cabinet=AgentCabinet.Instance();
        bool open=task.DepositWindow!=0;
        if(open)
        {
            var win=Ready("Cabinet");
            if(win==null || win->Id!=task.DepositWindow || win->NumBlockingAddons!=0 ||
               cabinet==null || !cabinet->IsAgentActive() || cabinet->GetAddonId()!=win->Id)
                throw new InvalidOperationException("本批收藏柜窗口已变更，停止下一批。");
            if(!watchingCabinet || !cabinetReady || cabinetCache?.ReadThisLogin!=true || cabinetWarning!="")return;
        }
        else
        {
            // All pieces may have been deferred before we even walked to the cabinet.
            if(queue.Deferred!=queue.Plan.Lines.Length || Visible("Cabinet") || !FreshCabinetRead)
                throw new InvalidOperationException("本批没有可核实的收藏柜窗口，停止下一批。");
        }
        if(!TryReadDresserCarry(out var counts,out int free))return;
        foreach(var order in queue.Plan.Lines)
        {
            uint id=order.Item.Id;
            bool present=task.Deposited.Contains(id) || task.Skipped.Contains(id);
            if((!present && !task.Deferred.Contains(id)) || cabinetCache?.Contains(id)!=present ||
               open && InCabinet(order.Target.Cabinet!)!=present)
                throw new InvalidOperationException(order.Target.Name+" · 本批收录状态不符，已停止。");
        }
        foreach(var order in task.Orders.Skip(transfer.Index))
            if(cabinetCache?.Contains(order.Item.Id)!=false || open && InCabinet(order.Target.Cabinet!)!=false ||
               counts.GetValueOrDefault(order.Item.Id)!=0)
                throw new InvalidOperationException(order.Target.Name+" · 后续装备的收录或持有状态发生变化，未继续取出。");

        transfer.AdvanceWave(queue,task.Deposited,counts,free);
        task.DepositWindow=0;
        var next=new GearJob(task.Orders[transfer.WaveStart],job.Owner){Dresser=task,Zone=job.Zone};
        DresserLeaving(next,task,now,DresserPhase.Approach);
        gearJob=next;
        if(open)cabinet->Hide();
        log.Information($"CrossSort 投影台转存第 {transfer.Wave} 批 · 背包空 {free} 格 · 剩余 {transfer.Count-transfer.Index} 件");
    }

    // Both inspection and deposit share the ordinary cabinet interaction.
    private unsafe bool PollDresser(GearJob job,DresserTask task,long now)
    {
        if(job.Zone!=task.Review.Zone || job.Owner!=task.Review.Owner || task.Review.Path!=settings.GearPath ||
           DresserBlocked() || Visible("SelectString") && job.Step!=GearStep.LoadCabinet)
            throw new InvalidOperationException("出现其他交互或转存环境改变。");
        if(task.Phase==DresserPhase.Deposit || task.WaitingForCabinet)
        {
            if(Visible(DresserAddon) || Visible("Cabinet") && job.Actor==0)
                throw new InvalidOperationException("出现了非本次转存打开的装备窗口。");
            var cabinetWindow=Ready("Cabinet");
            if(task.DepositWindow!=0 && (cabinetWindow==null || cabinetWindow->Id!=task.DepositWindow))
                throw new InvalidOperationException("收藏柜放入窗口已关闭或变更。");
            if(task.Phase==DresserPhase.Deposit && cabinetWindow!=null && job.Step==GearStep.LoadCabinet)
                task.DepositWindow=cabinetWindow->Id;
            if(job.Step!=GearStep.Store)return false;
            if(task.DepositWindow==0 || task.Phase!=DresserPhase.Deposit || cabinetWindow==null || cabinetWindow->NumBlockingAddons!=0)
                throw new InvalidOperationException("收藏柜有其他弹窗或无法核对本次收纳窗口。");
            if(!cabinetReady || cabinetCache?.ReadThisLogin!=true || cabinetWarning!="")
            {job.Message="等待收藏柜记录稳定";return true;}
            if(DresserReserved().Contains(job.Order.Item.Id) || ArmoryLayout.Registered(job.Order.Item.Id,RegisteredGear()))
                throw new InvalidOperationException("待转存装备已登记套装或设为保留。");
            return false;
        }
        if(InventoryConflict(false) is {Length:>0} busy)throw new InvalidOperationException(busy);
        var actions=ActionManager.Instance();
        bool idle=actions!=null && actions->AnimationLock==0 && !CofferInventoryBusy() &&
            now-Interlocked.Read(ref lastInventoryChange)>=900;
        if(task.Phase==DresserPhase.Between)
        {
            if(idle)ReturnForDresserWave(job,task,now);
            return true;
        }
        if(task.Phase==DresserPhase.Start)
        {
            if(Visible(DresserAddon))
            {
                var initial=Ready(DresserAddon);
                if(!DresserLive || !idle || initial==null)return true;
                task.Window=initial->Id;
                if(task.Review.CheckCabinet)CloseDresser(job,task,now,DresserPhase.Inspect);
                else task.Phase=DresserPhase.Restore;
            }
            else DresserLeaving(job,task,now,task.Review.CheckCabinet?DresserPhase.Inspect:DresserPhase.Approach);
            return true;
        }
        if(task.Phase==DresserPhase.Leaving)
        {
            var box=AgentMiragePrismPrismBox.Instance();var cabinet=AgentCabinet.Instance();
            if(!task.Exit.Ready(now,idle && !Visible(DresserAddon) && !Visible("Cabinet") &&
               (box==null || !box->IsAgentActive()) && (cabinet==null || !cabinet->IsAgentActive()) && BlockingReason()==""))return true;
            if(task.AfterClose==DresserPhase.Deposit)DresserHandoff(job,task);
            else if(task.AfterClose==DresserPhase.Inspect)
            {
                task.Phase=DresserPhase.Inspect;
                job.Enter(GearStep.Locate,"前往收藏柜核实收录，尚未取出装备",120);
            }
            else
            {
                if(!FreshCabinetRead)throw new InvalidOperationException("收藏柜记录已失效，未继续取出。");
                task.Phase=DresserPhase.Approach;
                job.Enter(GearStep.Dresser,$"前往投影台取第 {task.Transfer.Wave} 批装备",120);
            }
            return true;
        }
        if(task.Phase==DresserPhase.Approach){ApproachDresser(job,task,now);return true;}
        if(task.Phase==DresserPhase.Loading)
        {
            var win=Ready(DresserAddon);
            if(win==null || !DresserLive)return true;
            task.Window=win->Id;task.Phase=DresserPhase.Restore;
            job.Enter(GearStep.Dresser,"已到投影台，核实装备与剩余空位",20);
            return true;
        }
        if(task.Phase!=DresserPhase.Restore)throw new InvalidOperationException("转存阶段异常。");
        var window=Ready(DresserAddon);
        if(window==null || task.Window==0 || window->Id!=task.Window)
            throw new InvalidOperationException("投影台窗口已关闭或被替换。");
        if(!idle || now<task.Earliest || !DresserLive || !TryReadDresserCarry(out var counts,out int free))return true;
        if(!TryReadLiveDresser(job.Owner,out var live,out string error))
        {job.Message=error;return true;}
        if(DresserData is not {} snapshot || !snapshot.Items.SequenceEqual(live))return true;
        PollDresserItems(job,task,now,snapshot,live,counts,free);
        return true;
    }

    private void PollDresserItems(GearJob job,DresserTask task,long now,DresserSnapshot snapshot,
        DresserSlot[] live,Dictionary<uint,int> counts,int free)
    {
        var transfer=task.Transfer;
        if(!FreshCabinetRead)throw new InvalidOperationException("本次登录的收藏柜记录已失效。");
        if(transfer.Pending)
        {
            var slot=transfer.Current;
            int count=counts.GetValueOrDefault(slot.Id);
            switch(transfer.Check(live,count))
            {
                case RestoreResult.Waiting:return;
                case RestoreResult.Mismatch:throw new InvalidOperationException("投影台格位或到账数量异常。");
            }
            var piece=BatchPiece(slot.Id,true);
            transfer.Accept(live,count,piece);
            job.Enter(GearStep.Dresser,$"已核实取出 {transfer.Index}/{transfer.Count} 件，等待库存稳定",20);
            task.Earliest=now+1100;return;
        }
        transfer.FitWave(free);
        transfer.CheckReceipts(id=>BatchPiece(id,true));
        var sets=RegisteredGear();var reserved=DresserReserved();
        foreach(var piece in transfer.WaveReceipts)
            if(settings.GearProtected(piece.Id) || reserved.Contains(piece.Id) || ArmoryLayout.Registered(piece.Id,sets))
                throw new InvalidOperationException(Name(piece.Id)+" · 已取出的装备新增了保护，已停止。");
        if(transfer.WaveFull)
        {
            transfer.CheckRestored(live,counts);
            CloseDresser(job,task,now,DresserPhase.Deposit);
            return;
        }
        if(!transfer.CanRequest(live,counts,free))
            throw new InvalidOperationException("投影台、身上同款装备或空位已变化，请核对后重新选择。");
        foreach(var remaining in task.Review.Slots.Skip(transfer.Index))
        {
            string block=DresserBlock(remaining,snapshot,counts,sets,reserved);
            if(block!="" || cabinetCache?.Contains(remaining.Id)!=false)
                throw new InvalidOperationException(Name(remaining.Id)+" · "+(block!=""?block:"收藏柜记录未知"));
        }
        var item=transfer.Current;
        transfer.BeginRequest(item);
        job.Enter(GearStep.Dresser,"等待投影台移除且身上收到「"+Name(item.Id)+"」",16);
        task.Earliest=now+1100;
        if(!TryRestoreDresser(job.Owner,item,out string reason))throw new InvalidOperationException(reason);
        log.Information($"CrossSort 已请求从投影台取出 #{item.Id} · 槽位 {item.Slot+1}");
    }
}
