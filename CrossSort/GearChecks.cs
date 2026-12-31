using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private GearDestination? DeliveryTarget(GearLeve task)
    {
        var leve=data.GetExcelSheet<Leve>().GetRow(task.Id);
        var craft=data.GetExcelSheet<CraftLeve>().GetRow(leve.DataId.RowId);
        if(craft.Leve.RowId!=task.Id || craft.Item.Count(x=>x.RowId!=0)!=1)return null;
        return GearOrder.Receiver(leve,id=>data.GetExcelSheet<ENpcBase>().GetRowOrDefault(id),
            id=>data.GetExcelSheet<ENpcResident>().GetRow(id).Singular.ToString());
    }

    private unsafe bool Accepted(uint id)
    {
        var q=QuestManager.Instance();
        return q!=null && id<=ushort.MaxValue && q->GetLeveQuestById((ushort)id)!=null &&
            q->GetLeveQuestById((ushort)id)->LeveId==id;
    }

    private unsafe void CheckDelivery(GearOrder order,bool requireAccepted=true,HashSet<uint>? preceding=null)
    {
        if(order.Leve is not {} task)return;
        if(requireAccepted && !Accepted(task.Id))throw new InvalidOperationException("请先接取「"+task.Name+"」。不会自动消耗理符额度。");
        var leves=data.GetExcelSheet<Leve>();
        foreach(ref readonly var active in QuestManager.Instance()->LeveQuests)
        {
            if(active.LeveId==0 || active.LeveId==task.Id || !requireAccepted && preceding?.Contains(active.LeveId)==true)continue;
            if(leves.GetRowOrDefault(active.LeveId) is not {} other ||
               other.LevelLevemete.ValueNullable?.Object.RowId==order.Destination!.Actor)
                throw new InvalidOperationException("同一收货人还有其他理符，无法保证只交这一件。");
        }
        foreach(string module in DeliveryModules)
            if(DeliveryEnabled(module)==null)
                throw new InvalidOperationException("需要启用 Daily Routines 并安装模块 "+module+"。");
        if(!pi.GetIpcSubscriber<string,bool,bool>("DailyRoutines.LoadModule").HasFunction ||
           !pi.GetIpcSubscriber<string,bool,bool,bool>("DailyRoutines.UnloadModule").HasFunction)
            throw new InvalidOperationException("DR 未提供模块管理接口。");
    }

    private static readonly InventoryType[] EquipmentPages=[
        InventoryType.Inventory1,InventoryType.Inventory2,InventoryType.Inventory3,InventoryType.Inventory4,
        InventoryType.ArmoryMainHand,InventoryType.ArmoryOffHand,InventoryType.ArmoryHead,InventoryType.ArmoryBody,
        InventoryType.ArmoryHands,InventoryType.ArmoryLegs,InventoryType.ArmoryFeets,InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck,InventoryType.ArmoryWrist,InventoryType.ArmoryRings,InventoryType.EquippedItems];

    // 交装扫描可跳过已确认受保护的装备，但库存或套装不可读时必须中止。
    private sealed class ProtectedGearException(string message):InvalidOperationException(message) { }

    // Inspect both possible destinations of a coffer. Reject duplicate copies,
    // equipped/registered gear and modified pieces before any hand-in.
    private static unsafe InventoryItem* SingleGear(uint id,bool gear,bool validate=true)
    {
        var manager=InventoryManager.Instance();
        if(manager==null)throw new InvalidOperationException("库存未就绪。");
        InventoryItem* found=null;
        foreach(var page in EquipmentPages)
        {
            var container=manager->GetInventoryContainer(page);
            if(container==null || !container->IsLoaded)throw new InvalidOperationException("背包或兵装库尚未就绪。");
            for(int i=0;i<container->Size;i++)
            {
                var p=container->GetInventorySlot(i);
                if(p==null || p->ItemId==0 || p->GetBaseItemId()!=id)continue;
                if(found!=null || p->Quantity!=1 || page==InventoryType.EquippedItems || p->IsSymbolic)
                    throw new ProtectedGearException($"物品 #{id} 有重复、已穿戴或数量不符。");
                found=p;
            }
        }
        if(found==null || !validate)return found;
        if((found->Flags & ~InventoryItem.ItemFlags.HighQuality)!=0)
            throw new ProtectedGearException("物品有特殊标记，已保护。");
        if(!gear)return found;
        var sets=RaptureGearsetModule.Instance();
        if(sets==null)throw new InvalidOperationException("无法核对装备套装。");
        if(sets->IsItemRegisteredToGearset(found) || found->GetMateriaCount()!=0 ||
           found->GetGlamourId()!=0 || found->GetStain(0)!=0 || found->GetStain(1)!=0)
            throw new ProtectedGearException("装备已登记套装、有魔晶石、投影或染色，已保护。");
        if(found->SpiritbondOrCollectability>=10000)
            throw new ProtectedGearException("装备精炼度已满，请先提取魔晶石。");
        return found;
    }

    private unsafe int FindGearset(uint jobId)
    {
        var sets=RaptureGearsetModule.Instance();
        if(sets!=null)
            for(int i=0;i<100;i++)
            {
                if(!sets->IsValidGearset(i))continue;
                var set=sets->GetGearset(i);
                if(set!=null && set->ClassJob!=0 && set->ClassJob==jobId &&
                    set->Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists) &&
                    !set->Flags.HasFlag(RaptureGearsetModule.GearsetFlag.MainHandMissing))return i;
            }
        return -1;
    }

    private int Gearset(string job)
    {
        int index=FindGearset(data.GetExcelSheet<ClassJob>().FirstOrDefault(r=>r.Name.ToString()==job).RowId);
        return index>=0?index:throw new InvalidOperationException("请先为"+job+"保存带主手武器的套装。");
    }

    private string CurrentJob()=>data.GetExcelSheet<ClassJob>().GetRow(player.ClassJob.RowId).Name.ToString();

    private bool ReservedGear(uint id)=>settings.GearReserved(id,supplyTree,sessionLocks);

    private void CheckGearProtection(GearOrder order)
    {
        foreach(uint id in order.Outputs.Select(x=>x.Id).Prepend(order.Item.Id))
        {
            if(ReservedGear(id))
                throw new InvalidOperationException("「"+Name(id)+"」已受保护，请检查装备保护、背包常用、库存上下限、物资清单及备料。");
        }
    }

    private unsafe bool AuthorizeGear(GearJob job,GearAction action,long now)
    {
        var order=job.Order;
        CheckGearProtection(order);
        if(action==GearAction.Open && order.Source.ByJob && (CurrentJob()!=order.Target.OpeningJob || OpenerBlock(order.Target)!=""))
            throw new InvalidOperationException("尚未切换到所选的已解锁职业，未开箱。");
        if(InventoryConflict() is {Length:>0} reason)throw new InvalidOperationException(reason);
        var manager=InventoryManager.Instance();
        if(manager==null)throw new InvalidOperationException("库存未就绪。");
        foreach(ref var op in manager->PendingOperations)
            if(!op.IsEmpty)throw new InvalidOperationException("仍有道具操作未完成。");
        uint window=0;
        if(action==GearAction.Store)
        {
            var cabinet=AgentCabinet.Instance();
            var addon=Ready("Cabinet");
            if(addon==null || cabinet==null || !cabinet->IsAgentActive() ||
               (window=cabinet->GetAddonId())==0 || window!=addon->Id)
                throw new InvalidOperationException("无法核实收藏柜窗口。");
        }
        var context=new GearContext(action,player.ContentId,client.TerritoryType,job.Actor,
            player.ClassJob.RowId,order.Leve?.Id??0,window);
        GearPiece ReadPiece(uint id)
        {
            var p=SingleGear(id,action!=GearAction.Open);
            if(p==null)throw new InvalidOperationException("待处理物品不在原处。");
            return new(id,(int)p->Container,p->Slot,p->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality),
                p->CrafterContentId,p->Condition,p->SpiritbondOrCollectability);
        }
        GearPiece[] live;
        if(action==GearAction.Open)live=[ReadPiece(order.Item.Id)];
        else
        {
            if(!order.Source.Box)CheckSourceQuality(order);
            var remaining=order.Outputs.Skip(job.Stored).ToArray();
            if(action==GearAction.Store)
            {
                bool skipDuplicates=job.Storage is {CachedWave:true,Depositing:true};
                foreach(var piece in remaining)
                {
                    var present=InCabinet(piece.Cabinet!);
                    if(present==null || present.Value && !skipDuplicates)
                        throw new InvalidOperationException("收藏柜状态已改变或尚未就绪。");
                }
            }
            live=remaining.Select(x=>ReadPiece(x.Id)).ToArray();
            if(action==GearAction.Store)job.StorePiece=live[0];
        }
        if(job.Storage is {} storage)
        {
            if(job.Zone!=client.TerritoryType || !(job.CabinetChecked || action==GearAction.Open && job.CacheOpening) || gui.GameUiHidden || client.IsGPosing ||
               Visible("Request") || Visible("JournalResult") || Visible("SelectString") || Visible("Talk") ||
               action==GearAction.Open && order.Source.ByJob && CurrentJob()!=order.Target.OpeningJob ||
               !storage.Allows(order,action,job.Stored,live,window))
                throw new InvalidOperationException("收藏柜、物品或职业与统一确认清单不符。");
            return true;
        }
        if(job.Sequence is {} queue)
        {
            if(!queue.Allows(order,action,Allowances(),Accepted(order.Leve!.Id),live) ||
               action==GearAction.HandIn && !job.Opened)
                throw new InvalidOperationException("实际理符、额度或产物超出批量确认范围。");
            if(action==GearAction.Open)job.BatchSource??=live[0];
            else job.BatchResult??=live[0];
            if((action==GearAction.Open?job.BatchSource:job.BatchResult)!=live[0])
                throw new InvalidOperationException("确认过的物品或格位有变化。");
            return true;
        }
        if(job.Approval==null)
        {
            if(job.Stored!=0)throw new InvalidOperationException("本次收纳授权已失效。");
            job.Approval=new(context,live,now);
            job.Deadline=job.Approval.Expires;
            job.Message="等待二次确认";
            return false;
        }
        if(!job.Approval.Matches(context,live,job.Stored,now))
            throw new InvalidOperationException("职业、目标、物品或格位变化，确认已失效。");
        return job.Approval.Approved;
    }

    private static unsafe void CheckSourceQuality(GearOrder order)
    {
        var p=SingleGear(order.Item.Id,true);
        if(p==null || p->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality)!=order.Item.Hq)
            throw new InvalidOperationException("来源装备或品质已变化。");
    }

    private unsafe void CheckGearStart(GearOrder order,bool picked,bool requireAccepted=true,HashSet<uint>? preceding=null)
    {
        if(demo || character==0 || !client.IsLoggedIn || player.ContentId!=character ||
            client.IsPvP || condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat])
            throw new InvalidOperationException("需要登录角色并脱离战斗。");
        if(Visible("Request") || Visible("JournalResult") || UnsafeWindow())
            throw new InvalidOperationException("请先关闭其他交纳或确认界面。");
        if(InventoryConflict() is {Length:>0} conflict)throw new InvalidOperationException(conflict);
        CheckGearProtection(order);
        CheckDelivery(order,requireAccepted,preceding);
        if(order.Source.ByJob && OpenerBlock(order.Target) is {Length:>0} why)
            throw new InvalidOperationException($"{order.Target.OpeningJob} · {why}。");
        if(order.Leve is {} task && (CurrentJob()!=task.Crafter ||
            order.Source.ByJob && order.Target.OpeningJob!=task.Crafter))Gearset(task.Crafter);
        if(order.Source.Box && data.GetExcelSheet<Item>().GetRow(order.Source.Id).ItemAction.Value.Action.RowId is not (4647 or 29153))
            throw new InvalidOperationException("这个箱子没有可用的开箱动作。");
        bool here=picked || order.Pickup==null;
        var src=SingleGear(order.Item.Id,!order.Source.Box);
        if(here!=(src!=null) || here && (src->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality)!=order.Item.Hq ||
            !Bag.Any(x=>(InventoryType)x==src->Container)))
            throw new InvalidOperationException("背包中的来源物品或品质不符。");
        if(order.Leve==null && !order.Source.Box && src!=null && CabinetDurability.NeedsRepair(src->GetCondition()))
        {
            RecordRepair(order.Item.Id,src->GetCondition());
            throw new InvalidOperationException($"耐久度 {CabinetDurability.Percent(src->GetCondition())}% ，已列入待修清单。");
        }
        foreach(var item in order.Outputs)
        {
            if(order.Source.Box && SingleGear(item.Id,true,false)!=null)
                throw new InvalidOperationException("已有「"+item.Name+"」，不会重复开箱。");
            if(order.Leve==null && (InCabinet(item.Cabinet!)==true || !picked && KnownCabinet(item)==true))
                throw new InvalidOperationException("收藏柜已有「"+item.Name+"」。");
        }
    }
}
