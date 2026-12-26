using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace CrossSort;

public sealed partial class Plugin
{
    private enum RepairPhase { Leave, Approach, Window, Send, Verify, Return }

    private sealed class RepairTask(RepairReview review)
    {
        internal readonly RepairReview Review=review;
        internal readonly CofferUse Exit=new();
        internal RepairPhase Phase;
        internal int Index;
        internal uint Window;
        internal RepairLine Current=>Review.Lines[Math.Min(Index,Review.Lines.Length-1)];
    }

    private void ValidateRepairs(RepairReview review)
    {
        if(review.Owner!=player.ContentId || review.Path!=settings.GearPath ||
           review.Lines.Length==0 || demo || !client.IsLoggedIn || client.IsPvP)
            throw new InvalidOperationException("角色或修理计划已变化。");
        if(InventoryConflict() is {Length:>0} conflict)throw new InvalidOperationException(conflict);
        var stock=review.Vendor==null?DarkMatter():[];
        foreach(var line in review.Lines)
        {
            if(!line.Matches(RepairPiece(line.Order),false))
                throw new InvalidOperationException("装备或耐久已变化，请重新核对。");
            if(review.StoreAfter && (BatchPiece(line.Piece.Id,true)!=line.Piece ||
               line.Order.Outputs.Any(u=>KnownCabinet(u)==true)))
                throw new InvalidOperationException("收纳目标或收藏柜记录已改变，请重新核对。");
            if(review.Vendor!=null)continue;
            var item=data.GetExcelSheet<Item>().GetRow(line.Piece.Id);
            SelfRequirement(item);
            if(RepairLine.Reserve((int)item.ItemRepair.RowId,stock)==0)
                throw new InvalidOperationException("暗物质不足，未改用金币修理。");
        }
    }

    private unsafe void StartRepairs(RepairReview review)
    {
        long now=Environment.TickCount64;
        if(Running || native!=null || production!=null || repairUntil!=0 || !repairConsent ||
           !ReferenceEquals(review,repairReview) || review.Owner!=character ||
           now-review.Started is <1000 or >=60000 || !review.Trip.Current(client.TerritoryType,settings) ||
           !Affordable(review.Trip) || BellOpen() || UnsafeWindow() || Visible("Repair") ||
           Visible("CabinetWithdraw") || Visible("SelectString") || Visible("Talk") || Visible("InventoryBuddy"))
            throw new InvalidOperationException("请先结束其他交互并重新核对修理计划。");
        ValidateRepairs(review);
        var task=new RepairTask(review);
        if(Visible("Cabinet"))
        {
            var agent=AgentCabinet.Instance();
            var window=Ready("Cabinet");
            if(agent==null || window==null || !agent->IsAgentActive() || window->Id==0 || agent->GetAddonId()!=window->Id)
                throw new InvalidOperationException("无法核实收藏柜，未启动修理。");
            agent->Hide();task.Exit.Closing(now);
        }
        StopBell();
        gearJob=new(task.Current.Order,character){Repair=task,Zone=client.TerritoryType,Trip=review.Trip};
        gearJob.Enter(GearStep.Locate,"等待交互结束，准备修理",25);
        repairReview=null;repairConsent=false;cabinetReview=null;cabinetConsent=false;tourNotice=repairNotice="";
        log.Information($"CrossSort 启动修理 · {review.Method} · {review.Lines.Length} 件 · 修后收纳 {review.StoreAfter}");
    }

    private unsafe void PollRepairs(GearJob job,RepairTask task,long now)
    {
        var review=task.Review;
        var vendor=review.Vendor;
        bool npc=vendor!=null;
        var line=task.Current;
        if(client.IsGPosing || BellOpen() || Visible("InventoryBuddy") ||
           Visible("Request") || Visible("CabinetWithdraw") || Visible("JournalResult"))
            throw new InvalidOperationException("其他交互占用了修理流程。");
        if(gui.GameUiHidden || UnsafeWindow() || Visible("Talk") || Visible("SelectString"))
        {job.Message="等待当前对话结束，请自行核对游戏提示";return;}
        var actions=ActionManager.Instance();
        bool idle=actions!=null && actions->AnimationLock==0 && !CofferInventoryBusy() &&
            now-Interlocked.Read(ref lastInventoryChange)>=900;
        if(task.Phase==RepairPhase.Return)
        {
            if(!task.Exit.Ready(now,idle && !Visible("Repair") && !Visible("Cabinet") && BlockingReason()==""))return;
            if(review.Path!=settings.GearPath || (vendor==null?!review.Trip.Current(client.TerritoryType,settings):
                vendor.Territory!=client.TerritoryType || review.Inn?.Stop.City!=vendor.Territory))
                throw new InvalidOperationException("修理完成，但收纳路线已变化，请重新规划。");
            var storage=RepairLine.Storage(review.Lines,order=>
            {
                CheckGearStart(order,true);
                return BatchPiece(order.Item.Id,true);
            });
            // NPC repairs already consumed the confirmed trip. Walk to the local inn without another teleport.
            var trip=vendor==null?review.Trip:PlanTrip([]);
            BeginGearPickup(new(storage.Current,job.Owner){Storage=storage,Trip=trip,Inn=review.Inn},null);
            foreach(var repaired in review.Lines)cabinetChoices.Remove(repaired.Piece.Id);
            log.Information($"CrossSort 修理完成，开始收纳 {review.Lines.Length} 件 · 旅馆 {review.Inn?.Stop.City??0}");
            return;
        }
        if(task.Phase==RepairPhase.Leave)
        {
            if(!task.Exit.Ready(now,idle && !Visible("Cabinet") && BlockingReason()==""))return;
            ValidateRepairs(review);
            task.Phase=RepairPhase.Approach;
            job.Enter(GearStep.Locate,npc?"准备前往修理工":"准备自身修理",npc?240:15);
            return;
        }
        if(task.Phase==RepairPhase.Approach)
        {
            if(Visible("Repair") || Visible("Cabinet"))throw new InvalidOperationException("已有其他交互窗口。");
            if(BlockingReason()!="" || !idle)return;
            if(vendor!=null && vendor.Territory!=client.TerritoryType)
            {
                if(!review.Trip.Current(client.TerritoryType,settings))
                    throw new InvalidOperationException("传送起点或预算已变化。");
                job.Zone=0;
                BeginHop(job,vendor,now);
                return;
            }
            job.Zone=client.TerritoryType;
            if(vendor!=null)
            {
                if(!AtGearActor(job,out var actor))
                {
                    job.Arrival.Reset();
                    if(actor==null && Vector3.Distance(objects.LocalPlayer!.Position,vendor.Position)<3)
                    {StopGearPath(job);job.Message="等待修理工出现";return;}
                    ApproachGear(job,actor?.Position??vendor.Position,vendor.Name,actor!=null);
                    return;
                }
                StopGearPath(job);
                if(!job.Arrival.Settled(actor!.GameObjectId,objects.LocalPlayer!.Position,now))return;
                if(actor.BaseId!=vendor.Actor || !RepairVendor(actor.BaseId) || TargetSystem.Instance()==null)
                    throw new InvalidOperationException("无法核实修理工身份。");
                ValidateRepairs(review);
                job.Actor=actor.GameObjectId;
                var obj=(NativeObject*)actor.Address;
                TargetSystem.Instance()->SetHardTarget(obj);
                if(TargetSystem.Instance()->GetTargetObject()!=obj)throw new InvalidOperationException("目标已改变。");
                TargetSystem.Instance()->InteractWithObject(obj,true);
            }
            else
            {
                const uint action=6;
                if(actions==null || data.GetExcelSheet<GeneralAction>().GetRow(action).Name.ToString()!="修理" ||
                   !actions->UseAction(ActionType.GeneralAction,action))
                    throw new InvalidOperationException("游戏未允许打开自身修理。");
            }
            task.Phase=RepairPhase.Window;
            log.Information($"CrossSort 打开修理窗口 · 服务 {vendor?.Actor??0} · 清单 {review.Lines.Length} 件");
            job.Enter(GearStep.Locate,"等待核实修理窗口",20);
            return;
        }
        if(task.Phase==RepairPhase.Verify)
        {
            var current=RepairPiece(line.Order);
            if(!line.Matches(current,true))return;
            cabinetRepairs[current.Id]=current.Condition;
            cabinetChoices[current.Id]=[];
            log.Information($"CrossSort 已核实修理 #{current.Id} · {line.Piece.Condition} → {current.Condition}");
            if(++task.Index==review.Lines.Length)
            {
                var close=AgentRepair.Instance();
                if(close!=null && Ready("Repair")!=null && close->GetAddonId()==task.Window && close->IsAgentActive())
                    close->Hide();
                if(!review.StoreAfter){EndGear("");return;}
                task.Phase=RepairPhase.Return;
                task.Exit.Closing(now);
                job.Enter(GearStep.Locate,"已修好，等待修理交互结束后前往收藏柜",25);
                return;
            }
            task.Phase=RepairPhase.Send;
            job.Enter(GearStep.Locate,"等待上一件修理结束",20);
            return;
        }
        var window=Ready("Repair");
        var agent=AgentRepair.Instance();
        if(window==null || agent==null || !agent->IsAgentActive() || window->Id==0 || agent->GetAddonId()!=window->Id)
        {
            if(task.Phase!=RepairPhase.Window)throw new InvalidOperationException("修理窗口已关闭。");
            return;
        }
        if(!idle || agent->IsAddonRefreshPending || agent->DialogAddonId>0)
        {
            job.Message=agent->DialogAddonId>0?"等待游戏修理对话结束，请核对提示":"等待修理列表与库存稳定";
            return;
        }
        if(npc?(agent->NpcRepairCallback==null || agent->IsSelfRepairOpen || !AtGearActor(job,out var worker) ||
            worker==null || worker.BaseId!=vendor!.Actor || !RepairVendor(worker.BaseId) ||
            TargetSystem.Instance()==null || TargetSystem.Instance()->GetTargetObject()!=(NativeObject*)worker.Address)
            :!agent->IsSelfRepairOpen || agent->NpcRepairCallback!=null)
            throw new InvalidOperationException("修理方式或目标与确认不符，未提交。");
        if(task.Phase==RepairPhase.Window)
        {
            task.Window=window->Id;task.Phase=RepairPhase.Send;
            job.Enter(GearStep.Locate,"复核清单物品和修理方式",20);
            return;
        }
        if(task.Window!=window->Id || !line.Matches(RepairPiece(line.Order),false))
            throw new InvalidOperationException("修理窗口、物品格位或耐久已改变。");
        if(InventoryConflict() is {Length:>0} conflict)throw new InvalidOperationException(conflict);
        if(!npc)
        {
            var item=data.GetExcelSheet<Item>().GetRow(line.Piece.Id);
            SelfRequirement(item);
            if(RepairLine.Reserve((int)item.ItemRepair.RowId,DarkMatter())==0)
                throw new InvalidOperationException("暗物质不足，停止修理。");
        }
        var manager=RepairManager.Instance();
        if(manager==null)throw new InvalidOperationException("游戏修理接口未就绪。");
        task.Phase=RepairPhase.Verify;
        job.Enter(GearStep.Locate,"等待核实「"+Name(line.Piece.Id)+"」耐久",20);
        bool accepted=manager->RepairItem((InventoryType)line.Piece.Container,checked((ushort)line.Piece.Slot),npc);
        log.Information($"CrossSort 请求修理 #{line.Piece.Id} · 修理工 {npc} · 返回 {accepted}");
        if(!accepted)throw new InvalidOperationException("游戏未接受单件修理，未重复提交。");
    }
}
