using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace CrossSort;

public sealed partial class Plugin
{
    private void BeginEarlyWave(CabinetRun queue)
    {
        if(queue.TryCachedStart(o=>CachedBox(o) && queue.Bind(BatchPiece(o.Item.Id,false))))
            log.Information($"CrossSort 本次已授权提前开箱 · 最多 {queue.Plan.CachedBoxes} 箱，开柜复核后收纳");
    }

    private unsafe bool CofferInventoryBusy()
    {
        var manager=InventoryManager.Instance();
        if(manager==null || SorterBusy("bag"))return true;
        foreach(ref var op in manager->PendingOperations)
            if(!op.IsEmpty)return true;
        return false;
    }

    // The route owns movement and the deadline for reaching its destination.
    // Each submitted box has its own immutable order and shorter response timeout.
    private unsafe void SendCoffer(GearJob job,int slot,long now)
    {
        var item=job.Order.Item;
        var (page,index)=Resolve(new("bag",slot),item);
        if(job.Use.Attempts>0)job.Approval=job.OpenConsent;
        if(!AuthorizeGear(job,GearAction.Open,now))return;
        var context=AgentInventoryContext.Instance();
        if(context==null)throw new InvalidOperationException("开箱接口不可用。");
        job.Enter(GearStep.Opening,"已请求开箱，等待核对产物");
        job.OpenConsent=job.Approval;
        job.Approval=null;
        job.UseError="";
        job.Use.Sent(now,Interlocked.Read(ref lastInventoryChange));
        long result=context->UseItem(item.Id,page,index);
        log.Information($"CrossSort 请求开箱 #{item.Id} · {page}/{index} · 第 {job.Use.Attempts} 次 · 返回 {result} · 预期 {job.Order.Outputs.Length} 件");
    }

    private unsafe void TryWalkingBox(GearJob route,long now)
    {
        if(route.Storage is not {Plan.CachedBoxes:>0,Index:0,Depositing:false} queue ||
           route.WalkingBox!=null || route.InTransit!=null || route.Zone!=client.TerritoryType ||
           !FreshCabinetRead || Visible("Cabinet") || Visible("CabinetWithdraw") ||
           LifeBusy() || Telepo.Instance()==null || Telepo.Instance()->ActiveTeleportRequest ||
           now-Interlocked.Read(ref lastInventoryChange)<900 || CofferInventoryBusy())return;
        var actions=ActionManager.Instance();
        if(actions==null || actions->AnimationLock!=0)return;
        if(!queue.CachedWave)BeginEarlyWave(queue);
        if(!queue.CachedWave || queue.NextBox(int.MaxValue)==null)return;
        var bag=Read(Bag,140);
        if(bag==null || !Ordered("bag") ||
           queue.WalkingCandidate(bag.Count(x=>x==null),CurrentJob()) is not {} order ||
           !CachedBox(order) || order.Outputs.Any(x=>InCabinet(x.Cabinet!)==true) ||
           actions->GetActionStatus(ActionType.Item,order.Item.Id)!=0)return;
        CheckCofferBatch(queue);
        CheckGearStart(order,true);
        int slot=Array.FindIndex(bag,x=>x==order.Item);
        if(slot<0)throw new InvalidOperationException("途中待开箱子已变化。");
        var box=new GearJob(order,route.Owner){Storage=queue,Zone=route.Zone};
        route.WalkingBox=box; // The game may report a refusal inside UseItem.
        SendCoffer(box,slot,now);
        if(box.Step!=GearStep.Opening)throw new InvalidOperationException("未能核实提前开箱授权。");
        route.Message="寻路中，正在核对「"+Name(order.Item.Id)+"」的产物";
        log.Information($"CrossSort 寻路中开箱 #{order.Item.Id} · {route.Walking}");
    }

    private unsafe bool WalkingBoxSettled(GearJob route,long now)
    {
        var box=route.WalkingBox!;
        var order=box.Order;
        if(now>=box.Deadline && !box.Opened && box.Zone==client.TerritoryType)
            throw new InvalidOperationException(CofferTimeout(box));
        if(now>=box.Deadline || box.Zone!=client.TerritoryType)
            throw new InvalidOperationException("途中开箱未能核实，请检查背包和兵装库。未重复开箱。");
        if(route.Following && AtGearActor(route,out _))StopGearPath(route);
        if(box.Reopen==null)
        {
            if(!CofferVerified(route,box,now))return false;
            route.Storage!.Received(order,ReadCofferContents(order));
            box.Opened=true;
            box.Reopen=new(now);
            box.Deadline=now+25000;
            route.Message="途中开箱已核实，等待动作和库存稳定";
        }
        var actions=ActionManager.Instance();
        if(!box.Reopen.Settled(now,actions==null?float.NaN:actions->AnimationLock,
           CofferInventoryBusy(),Interlocked.Read(ref lastInventoryChange),BlockingReason()!=""))return false;
        CheckCofferBatch(route.Storage!);
        route.WalkingBox=null;
        route.Message="已核实途中开箱产物，继续前往"+(route.Inn?.Clerk.Name??"收藏柜");
        return true;
    }
}
