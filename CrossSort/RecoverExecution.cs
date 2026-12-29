using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed class InventoryDriftException(string message):InvalidOperationException(message);
    private long nextRecoveryPoll;

    private void RecoverOrStop(TransferRun job,string reason,PreviewDrift drift=PreviewDrift.None)
    {
        if(run!=job)return;
        if(job.Path.Armory!=null){EndTour("兵装库任务已停止，请重新预览。"+reason);return;}
        if(gearPickup!=null){EndTour("装备取件与预览不符。"+reason);return;}
        if(!job.TryRecover(Environment.TickCount64,drift))
        {
            EndTour(reason+(job.Recoveries-job.Refreshes>=TransferRun.RecoveryLimit || job.Refreshes>=job.Path.Before.Count+1?"已达到自动恢复次数上限。":""));
            return;
        }
        log.Warning($"CrossSort 自动恢复 {job.Recoveries}，已确认 {job.TotalConfirmed} 步。{reason} {job.Trace}");
        gate=null;readBird=false;planning=null;
        if(!job.Refreshing && !job.CanResumeHere){tour=null;staged.Clear();}
        StopBell();bellFault=false;
        manual.Clear();stableInventory.Clear();
        nextRecoveryPoll=nextBellPoll=nextTour=0;
    }

    private unsafe bool PollRecovery(TransferRun job,long now)
    {
        if(job.Owner!=player.ContentId || job.Owner!=character || job.Zone!=client.TerritoryType ||
           gui.GameUiHidden || client.IsGPosing || job.Recovery!=RecoveryPhase.Reading && UnsafeWindow() ||
           condition.Any(ConditionFlag.InCombat,ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,
               ConditionFlag.LoggingOut,ConditionFlag.TradeOpen,ConditionFlag.Unconscious,ConditionFlag.Casting))
        {EndTour("自动恢复期间角色、场景或操作窗口发生变化。");return true;}
        // Normal bell and saddlebag state machines own the read phase.
        if(job.Recovery==RecoveryPhase.Reading)
        {
            if(gate!=null || tour is {Running:true})return false;
            EndTour("自动重读未能启动。");return true;
        }
        if(job.ErrorToast.Length>0){EndTour("等待库存稳定时收到游戏错误提示。");return true;}
        if(now<nextRecoveryPoll)return true;
        nextRecoveryPoll=now+200;
        if(now-job.RecoverySince>=15000)
        {EndTour("自动恢复等待库存稳定或重新规划超时。");return true;}
        var manager=InventoryManager.Instance();
        if(manager==null){EndTour("无法核对库存服务。");return true;}
        foreach(ref var op in manager->PendingOperations)
            if(!op.IsEmpty){stableInventory.Clear();job.StableBag(null,now);return true;}
        if(SorterBusy("bag")){stableInventory.Clear();job.StableBag(null,now);return true;}
        var bag=Read(Bag,140);
        if(bag==null || !Ordered("bag")){stableInventory.Clear();job.StableBag(null,now);return true;}
        if(!job.StableBag(bag,now)){stableInventory.Clear();return true;}
        Stack?[]? observed=null;
        if(job.Refreshing)
        {
            // Keep the current retainer open while rebuilding the route. Never
            // resolve a different retainer's physical slots from this window.
            var key=job.ObservedKey;
            if(key is not ("bag" or "bird"))
            {
                var rm=RetainerManager.Instance();
                var active=rm==null || !rm->IsReady?null:rm->GetActiveRetainer();
                if(!BellOpen() || tour?.Current?.Key!=key || active==null ||
                   !RetainerInventoryOwner(rm,key,tour.Current.Name) ||
                   (!Visible("InventoryRetainer") && !Visible("InventoryRetainerLarge")))
                {EndTour("重新规划时雇员身份或窗口发生变化。");return true;}
                if(!SorterBusy(key))observed=Read(RetainerPages,175);
                if(observed?.Count(x=>x!=null)!=active->ItemCount || !RetainerInventoryOwner(rm,key,tour.Current.Name))observed=null;
            }
            else if(key=="bird")
            {
                if(BellOpen() || !Visible("InventoryBuddy")){EndTour("重新规划时鸟包已关闭。");return true;}
                if(!SorterBusy(key))observed=ReadSaddle();
            }
            else if(BellOpen()?!Visible("RetainerList"):BlockingReason()!="")return true;

            if(key!="bag" && !stableInventory.Accept(key,Ordered(key)?observed:null,
                key=="bird"?null:displayOrders.GetValueOrDefault(key)))return true;
            if(job.Recovery==RecoveryPhase.Settling)
            {
                if(observed!=null)
                {
                    staged[key]=new(key,Label(key),observed,DateTime.Now);
                    Remember(key,Label(key),observed,staged[key].Time);
                }
                job.FinishReread(now);
            }
            else if(observed!=null && !observed.SequenceEqual(staged[key].Slots))
            {EndTour("重新规划期间当前仓库再次变化。");return true;}
        }
        else if(job.Recovery==RecoveryPhase.Settling)
        {
            if(job.Drift==PreviewDrift.Start)
            {
                if(BellOpen() && !Visible("RetainerList"))
                {EndTour("开始前雇员交互状态已改变。");return true;}
                if(!BellOpen() && BlockingReason()!="")return true;
            }
            else if(BellOpen()!=(!job.Done && job.Current.Key is not ("bag" or "bird")))
            {EndTour("自动恢复前雇员交互状态已改变。");return true;}
            else if(BellOpen())
            {
                var rm=RetainerManager.Instance();
                if(!roster.TryGetValue(job.Current.Key,out var name) || !RetainerInventoryOwner(rm,job.Current.Key,name) ||
                   (!Visible("InventoryRetainer") && !Visible("InventoryRetainerLarge")))
                {EndTour("无法确认中断时的雇员身份。");return true;}
                if(SorterBusy(job.Current.Key)){stableInventory.Clear();return true;}
                if(job.CheckOpenWindow(now) && tour is {Phase:TourPhase.Inventory,Current:{} row} open &&
                    row.Key==job.Current.Key && row.Name==name && SaddleLayout.PlanFits(job.Expected,CurrentBirdCapacity()))
                {
                    if(Visible("RetainerList") || Visible("SelectString") || Visible("Talk") ||
                       Ready("InventoryRetainer")==null && Ready("InventoryRetainerLarge")==null ||
                       now-Interlocked.Read(ref lastInventoryChange)<1000)
                    {stableInventory.Clear();return true;}
                    var slots=Read(RetainerPages,175);
                    var active=rm->GetActiveRetainer();
                    if(slots==null || !Ordered(row.Key) || active==null || !RetainerInventoryOwner(rm,row.Key,name) ||
                       slots.Count(x=>x!=null)!=active->ItemCount)
                    {bridgeReadings.Invalidate(row.Key);stableInventory.Clear();return true;}
                    if(!stableInventory.Accept(row.Key,slots,displayOrders[row.Key]))return true;
                    if(job.TryResumeHere(bag,slots,now))
                    {
                        stableInventory.Clear();
                        open.HoldInventory(now);
                        nextTour=now+job.PollMs;
                        log.Information($"CrossSort 原地恢复，{job.Description}，后续逐步核对。");
                        return true;
                    }
                }
            }
            else if(BlockingReason()!="" || bellSession.CoolingDown(now))return true;
            else if(job.CheckOpenWindow(now) && job.Current.Key is ("bird" or "bag") &&
                    SaddleLayout.PlanFits(job.Expected,CurrentBirdCapacity()))
            {
                // A delayed local batch must not cause a new tour of every
                // retainer. Never approve a partial or reordered saddlebag.
                if(now-Interlocked.Read(ref lastInventoryChange)<1000)
                {stableInventory.Clear();return true;}
                Stack?[]? saddle=null;
                if(job.Current.Key=="bird")
                {
                    if(Ready("InventoryBuddy")==null || SorterBusy("bird"))
                    {stableInventory.Clear();return true;}
                    saddle=ReadSaddle();
                    if(saddle==null || !Ordered("bird") || saddle.Length!=job.Expected["bird"].Length)
                    {stableInventory.Clear();return true;}
                    if(!stableInventory.Accept("bird",saddle))return true;
                }
                if(job.TryResumeHere(bag,saddle,now))
                {
                    stableInventory.Clear();nextTour=now+job.PollMs;
                    log.Information($"CrossSort 本地原地恢复，{job.Description}，后续逐步核对。");
                    return true;
                }
            }
            tour=null;staged.Clear();
            job.BeginReread();
            StartTour();
            return true;
        }
        if(!job.Refreshing && (BellOpen() || BlockingReason()!=""))return true;
        if(!job.Refreshing && staged.TryGetValue("bird",out var bird))
        {
            if(!Visible("InventoryBuddy") || SorterBusy("bird"))return true;
            var fresh=ReadSaddle();
            if(fresh==null || !Ordered("bird") || !fresh.SequenceEqual(bird.Slots))
            {EndTour("重新规划时鸟包库存发生变化。");return true;}
        }
        if(job.Recovery==RecoveryPhase.Checking)
        {
            if(!job.Refreshing && staged.Keys.Any(k=>!Ordered(k))){EndTour("重读后仍无法确认仓库显示格位。");return true;}
            var captured=job.Refreshing?job.RefreshScope(bag,observed):staged.ToDictionary(e=>e.Key,e=>e.Value.Slots.ToArray());
            if(!job.Refreshing)captured["bag"]=bag.ToArray();
            job.BeginReplan(now);
            Plan? allocation=null;
            if(job.NeedsAllocation(captured))
            {
                // Resolve game item metadata on the framework thread, just as
                // in preview. The worker sees only the immutable resulting plan.
                var scope=job.Path.Before.Keys.Select(k=>new Store(k,Label(k),captured[k],DateTime.Now)).ToList();
                var transit=job.TransitFor(captured["bag"]);
                allocation=job.Path.Merge is {} merge
                    ?job.TotalConfirmed==0 && job.Pending==null
                        ?MergePlanner.Build(scope,merge.Targets,settings,
                            settings.Targets.Count==0?new():SupplyTree.Calculate(new StockIndex(scope,_=>true),settings,Recipes),
                            deposits.Keys,Name)
                        :MergePlanner.Resume(scope,merge,settings,Name,transit)
                    :job.RestockIds!=null
                    ?Restock.Build(scope,settings,job.Notebook?.DirectNeeds()??
                        SupplyTree.Calculate(new StockIndex(scope,_=>true),settings,Recipes),Name)
                    :job.OnlyRetainer is {} only
                    ?Planner.RetainerOnly(scope.Single(s=>s.Key=="bag"),scope.Single(s=>s.Key==only),settings,Info)
                    :transit!=null
                    ?Planner.Build(scope,settings,Name,Info,transit:transit)
                    :CrossPlan(scope,job.TotalConfirmed==0?null:job.OriginalBag??job.Path.Before["bag"],job.Path.HasDeposits,job.Path.Quick,goal:job.Path.Target);
                if(allocation.Warnings.FirstOrDefault() is {} warning && warning.StartsWith("预览未应用"))
                {EndTour(warning);return true;}
                log.Information("CrossSort 实读物品或堆叠有变化，已按已确认的范围和分类规则重新分配。");
            }
            planning=Task.Run(()=>job.Replan(captured,allocation));
            return true;
        }
        if(planning is not {IsCompleted:true} result)return true;
        planning=null;
        if(result.IsFaulted)
        {EndTour("无法自动续排。"+result.Exception!.GetBaseException().Message);return true;}
        if(result.IsCanceled){EndTour("已取消重新规划。");return true;}
        var next=job.Resume(result.Result);
        log.Information($"CrossSort 重读完成，已确认 {next.TotalConfirmed} 步，重算剩余 {next.Path.Count} 步。");
        run=next;
        if(job.Refreshing && BellOpen())
        {
            if(Visible("RetainerList") && next.Path.FirstRetainer!=null)
            {
                // Reuse the same list even if the first destination changed.
                // AdvanceVisit arms the common handoff again before selecting.
                BeginTransfers(bag,next);
                return true;
            }
            if(!Visible("RetainerList") && next.Path.FirstRetainer==job.ObservedKey &&
                tour?.Rebind(now,next.NextRetainers(),roster)==true)
            {
                BeginTransfers(bag,next,true);
                return true;
            }
            // Return through the verified menu before switching to another window.
            tour=new(now,character,client.TerritoryType,[],[]);
            nextTour=0;
            return true;
        }
        BeginTransfers(bag,next);
        return true;
    }
}
