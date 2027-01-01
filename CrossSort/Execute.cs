using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.Exd;
using Inv=Dalamud.Game.Inventory.GameInventoryType;

namespace CrossSort;

public sealed partial class Plugin
{
    private TransferRun? run;
    private RunMetrics? CurrentMetrics=>run?.Metrics??(pendingNote is {Refill:true} request?request.Metrics:null);
    private readonly List<RunSummary> recentRuns=[];
    private RunSummary RecordRun(TransferRun job,bool completed)
    {
        var summary=job.Metrics.Snapshot(Environment.TickCount64,completed,job);
        recentRuns.Insert(0,summary);
        if(recentRuns.Count>5)recentRuns.RemoveAt(5);
        log.Information($"CrossSort {summary.Title}。{summary.Detail}");
        return summary;
    }
    private bool requiresRead;
    private readonly HashSet<uint> sessionLocks=[];
    private Transfer? failedStep;

    private void OnTransferError(ref Dalamud.Game.Text.SeStringHandling.SeString message,ref bool isHandled)
    {
        if(bellSession.Phase==BellPhase.Opening)bellSession.PositionError(Environment.TickCount64,message.TextValue);
        if(gearJob!=null)ObserveCofferError(message.TextValue);
        if(gearJob is {Step:GearStep.Verify} gear && CabinetDurability.Rejected(message.TextValue))
            gear.DurabilityRejected=true;
        // Observe only while a command is in flight. Never suppress a game message.
        if(run is not {} job || job.Trace.Length==0 ||
           !job.Executing && !(job.Recovery==RecoveryPhase.Settling && job.Pending!=null))return;
        var text=message.TextValue.ReplaceLineEndings(" ").Trim();
        if(text.Length>0)job.ErrorToast=text[..Math.Min(text.Length,160)];
    }
    private bool Moving=>run is {Executing:true};

    private TransferRun NewRun(Schedule path,RecipeBatch? batch,RunMetrics? metrics=null)
    {
        metrics=RunMetrics.Tracking(JournalConfirmed,metrics);
        // A selective top-up is not a new departure. Keep existing trip receipts
        // for unrelated items and let normal observations fence mixed quantities.
        if((batch is {FromKit:true,FromAdvice:false} || path.Target is {Refill:true,Returns:null}) && metrics.TripLists==null)
        {
            metrics.TripLists=settings.TripMembers();
            // Persist IDs assigned to pre-1.7 lists before recording the first receipt.
            if(metrics.TripLists.Count!=0 && !tripIdsSaved){SavePreferences();tripIdsSaved=true;}
        }
        // Notebook and live-only plans use the same clean visit checks as
        // forecasts. A polling reward can change the bag after confirmation.
        var allowed=path.Armory!=null?null:batch?.DirectNeeds().Needs.Keys.ToHashSet()??restockIds;
        string? only=batch==null && RetainerOnlyPreview?view:null;
        if((allowed!=null || only!=null) && path.RetainerVisits>0)path=path with{OnDemand=true};
        return new(path,character,client.TerritoryType)
        {
            Fast=path.Armory==null && (batch==null?fastSort:settings.FastSort),Width=batch==null?batchWidth:settings.BatchWidth,
            LocatePhysical=LocatePhysical,AutoRecover=batch==null?autoRecover:settings.AutoRecover,
            OnlyRetainer=only,RestockIds=allowed,Notebook=batch,Metrics=metrics,ReadArmoryPiece=ReadArmoryPiece
        };
    }
    private void ConfirmSort(Schedule path,RecipeBatch? batch=null,RunMetrics? metrics=null)
    {
        if(demo || Running || path.Count==0 || character==0 || player.ContentId!=character)return;
        failedStep=null;
        run=NewRun(path,batch,metrics);
        StartTour();
    }

    // A recent preview authorizes planning only. Every visited inventory
    // still has to pass TickBatch's live comparison before the first call.
    private unsafe void BeginTransfers(Stack?[] bag,TransferRun job,bool continueInPlace=false)
    {
        if(job.Path.Target is {Limits:not null} receipt && journal?.CanReturn(receipt,bag)!=true)
        {EndTour("归还记录或背包数量已变化，请重新核对本次余量。");return;}
        if(!SaddleLayout.PlanFits(job.Expected,CurrentBirdCapacity()))
        {EndTour("鸟包可用格数与预览不符，未开始本轮移动。请刷新库存。");return;}
        if(job.Owner!=player.ContentId || job.Owner!=character || job.Zone!=client.TerritoryType ||
           job.Path.Before.Keys.Any(k=>(k=="bag" || !job.UsingPreview || !job.Path.OnDemand) && !Ordered(k)))
        {EndTour("角色、场景或显示格位已改变，请重新读取。");return;}
        if(job.UsingPreview)
        {
            if(!bag.SequenceEqual(job.Expected["bag"]))
            {RecoverOrStop(job,"开始前背包与预览不符。",PreviewDrift.Start);return;}
            log.Information($"CrossSort 复用预览，已核对背包，按计划逐仓核对，预计打开雇员物品栏 {job.Path.RetainerVisits} 次。");
        }
        else
        {
            var verified=staged.ToDictionary(x=>x.Key,x=>x.Value.Slots);
            verified["bag"]=bag;
            if(!job.Verify(verified))
            {EndTour("库存、格位或整理范围有变化，未执行。请重新读取并核对预览。");return;}
        }
        var manager=InventoryManager.Instance();
        if(manager==null){EndTour("库存接口尚未就绪。");return;}
        foreach(var move in job.Path.Visits.SelectMany(v=>v.Moves))
        {
            if(!NeedsUniqueCheck(move) || !Owned(manager,move.Item.Id))continue;
            failedStep=move;
            EndTour($"未执行。角色已有唯一物品「{Name(move.Item.Id)}」，请检查背包、兵装库和已穿戴装备。");
            return;
        }
        if(job.Recoveries==0)job.StartedAt=Environment.TickCount64;
        log.Information($"CrossSort 开始整理，共 {job.Path.Count} 步，{job.Path.Visits.Count} 段，批量移动={job.Fast}，每批最多 {job.Limit} 步。");
        job.Executing=true;job.LastProgress=0;
        job.Description="准备移动物品";
        if(continueInPlace)
        {
            stableInventory.Clear();
            log.Information("CrossSort 全部库存核对通过，在当前雇员窗口直接开始整理。");
            return;
        }
        AdvanceVisit(job);
    }

    private void CompleteTransfers(TransferRun job,Stack?[]? bag)
    {
        if(!job.Done || job.Pending!=null || bag==null || !job.Path.Goal["bag"].SequenceEqual(bag) ||
           job.Path.Goal.Any(e=>!job.Expected[e.Key].SequenceEqual(e.Value)) ||
           job.Path.Goal.Keys.Any(k=>k!="bag" && !job.VerifiedEnd(k,staged.GetValueOrDefault(k)?.Slots)))
        {RecoverOrStop(job,"最终库存与预览不符，需重新读取。");return;}
        Remember("bag",Label("bag"),bag);
        foreach(var s in staged.Values.Where(s=>s.Key!=ArmoryLayout.Key))Remember(s.Key,s.Name,s.Slots,s.Time);
        int storesChecked=staged.Count+(RetainerOnlyPreview?0:1);
        int untouched=job.Path.Goal.Count-1-staged.Count;
        if(job.Path.HasDeposits)ClearDeposits();
        if(job.Path.Merge!=null)ResetMergeSelection();
        var picked=gearPickup;
        var summary=RecordRun(job,true);
        var elapsed=TimeSpan.FromMilliseconds(summary.Elapsed);
        log.Information($"CrossSort 完成整理，已确认 {job.TotalConfirmed} 步，其中 {job.BatchedMoves} 步分 {job.Batches} 批发送，打开雇员物品栏 {job.RetainerOpens} 次，自动恢复 {job.Recoveries} 次，耗时 {elapsed.TotalSeconds:F1} 秒。");
        var closing=standaloneBird;
        run=null;EndTour(completed:true);
        if(spaceRequest is {Active:true} task)FinishSpace(task,bag);
        else if(closing is {OpenedBird:true})
        {
            standaloneBird=closing;
            SwitchWindow(WindowTarget.CloseStorageBird);
        }
        if(job.Path.Armory!=null)
        {
            section=noticePage=ArmoryPage;
            ResetArmory();dirty=true;
            if(!job.Path.InternalArmory)armorPending=null;
            tourNotice=job.Path.InternalArmory?$"兵装库整理完成，核实 {job.TotalConfirmed} 步。":
                $"兵装库已入库 {job.Path.Visits.SelectMany(v=>v.Moves).Count(m=>m.From.Key=="bag")} 件，背包中转格已归还。";
            return;
        }
        if(picked!=null)
        {
            requiresRead=false;dirty=true;status=detail="";
            gearJob=picked;
            picked.Deadline=Environment.TickCount64+300000;
            return;
        }
        if(!BagOnlyPreview && !RetainerOnlyPreview){requiresRead=false;section=job.RestockIds!=null?6:job.Path.Merge!=null?SpacePage:0;}
        dirty=true;status=detail="";
        if(RetainerOnlyPreview)ShowRetainerPreview(view);
        else {page=0;view=job.Path.Transit!=null?FirstSortStore():"bag";}
        noticePage=section;
        tourNotice=(job.Path.Merge!=null?"合堆完成":job.Path.PartialSort?"已合堆并排列各仓，其他调仓因空间不足暂缓":"整理完成")+$"，已核对 {storesChecked} 个仓库的格位，确认 {job.TotalConfirmed} 步   ·   用时 {(int)elapsed.TotalMinutes} 分 {elapsed.Seconds} 秒"+
            (job.Path.Transit!=null?"   ·   背包已核对，中转格已归还":"")+
            (job.RetainerOpens>0?$"   ·   打开雇员物品栏 {job.RetainerOpens} 次（重复 {summary.Repeats} 次）":"")+
            (job.Recoveries>0?$"   ·   自动恢复 {job.Recoveries} 次":"")+
            (untouched>0?$"   ·   {untouched} 仓未操作，沿用预览":"");
        if(job.Notebook is {} batch)
        {
            if(batch.FromKit){FinishNotebook(KitResult(batch,stores["bag"]),true);return;}
            var remaining=batch.ShortKinds(new StockIndex([stores["bag"]],_=>true),settings);
            FinishNotebook(remaining==0?"本次配方材料已补齐。":$"已取可用部分，仍有 {remaining} 种材料不足。");
        }
    }

    private bool UnsafeWindow()=>Visible("SelectYesno") || Visible("InputNumeric") || Visible("ContextMenu") ||
        Visible("RetainerItemTransferList") || Visible("SelectIconString") || Visible("Trade") ||
        Visible("RetainerSell") || Visible("RetainerSellList") || Visible("Shop") || Visible("SalvageDialog");

    private void LocalTransfers(long now,TransferRun job)
    {
        if(now<nextTour)return;
        if(BellOpen() || UnsafeWindow() || BlockingReason()!="" || job.Owner!=player.ContentId || job.Zone!=client.TerritoryType)
        { EndTour("角色忙碌或操作窗口已改变。");return; }
        Stack?[]? remote=null;
        if(job.Current.Key=="bird")
        {
            if(!Visible("InventoryBuddy")){EndTour("鞍囊已关闭。");return;}
            if((remote=ReadSaddle())==null)
            {RecoverOrStop(job,"鞍囊未加载完整。");return;}
        }
        string key=job.Current.Key;
        if(TickBatch(job,now,key,remote))
        {
            if(key==ArmoryLayout.Key)
            {
                staged[ArmoryLayout.Key]=new(ArmoryLayout.Key,"兵装库",job.Expected[ArmoryLayout.Key].ToArray(),DateTime.Now);
            }
            else if(remote!=null)
            {
                staged["bird"]=new("bird",Label("bird"),remote,DateTime.Now);
                Remember("bird",Label("bird"),remote,staged["bird"].Time);
            }
            AdvanceVisit(job);
        }
        else nextTour=now+job.PollMs;
    }

    private static bool NeedsUniqueCheck(Transfer move)=>
        move.Item.Unique && move.To.Key=="bag" && move.From.Key is not ("bag" or ArmoryLayout.Key);

    private static unsafe bool Owned(InventoryManager* manager,uint id)=>
        manager->GetInventoryItemCount(id,false,true,true)>0 || manager->GetInventoryItemCount(id,true,true,true)>0;

    private unsafe bool SorterBusy(string key)
    {
        var order=ItemOrderModule.Instance();
        if(order==null || order->InventorySorter==null || order->InventorySorter->SortFunctionIndex!=-1)return true;
        if(key is "bag" or ArmoryLayout.Key)return false;
        if(key=="bird" && (birdCapacity==0 || birdCapacity==SaddleLayout.Expanded &&
            (order->PremiumSaddleBagSorter==null || order->PremiumSaddleBagSorter->SortFunctionIndex!=-1)))return true;
        var sorter=key=="bird"?order->SaddleBagSorter:order->GetActiveRetainerSorter();
        return sorter==null || sorter->SortFunctionIndex!=-1;
    }

    // MoveItemSlot reads the client's own EXD Item rows, not Dalamud's
    // Lumina cache. A missing row can reject a merge before it updates either slot.
    private static unsafe bool NativeRow(uint id)=>ExdModule.GetItemRowById(id)!=null;
    private Queue<uint>? warmRows;
    private int coldRows,checkedRows,lookups;
    private long nextWarm;

    // Warm partial bag stacks in small batches on the framework thread. No row
    // pointers survive the call. Dispatch always checks the current rows again.
    private void WarmBagRows(long now)
    {
        if(now<nextWarm || warmRows is {Count:0} || character==0 || character!=player.ContentId ||
           !stores.TryGetValue("bag",out var bag) || condition.Any(ConditionFlag.BetweenAreas,
               ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))return;
        if(warmRows==null)
        {
            warmRows=new(bag.Slots.OfType<Stack>().Where(x=>!x.Locked && x.Count<x.Limit)
                .Select(x=>x.Id).Distinct());
            checkedRows=warmRows.Count;coldRows=lookups=0;
        }
        nextWarm=now+200;
        int batch=Math.Min(warmRows.Count,8);
        for(int i=0;i<batch;i++)
        {
            var id=warmRows.Dequeue();
            if(!NativeRow(id))
            {
                if(lookups<checkedRows){coldRows++;warmRows.Enqueue(id);}
            }
            else if(lookups>=checkedRows)
                log.Information($"CrossSort 原生物品表 #{id} 首次未就绪，后续查询已加载。");
            lookups++;
        }
        if(warmRows.Count==0)
            log.Information($"CrossSort 背包可合堆物品表预读 {checkedRows} 种，首次查询未就绪 {coldRows} 种。");
    }

    private unsafe MoveSlots ResolvePair(Transfer move)
    {
        run?.Path.Transit?.Guard(move);
        if(run?.Path.Armory is {} layout && move.From.Key=="bag")
            ArmoryContinuation.GuardDeposit(layout,move,settings,Info(move.Item.Id),ReadArmoryPiece);
        var source=move.SplitSource??(move.Pick is {Partial:false}?move.Pick:null);
        if(source is {} pick && (move.From.Key!="bag" || move.From.Slot!=pick.Slot ||
            displayOrders["bag"].PhysicalAt(pick.Slot)!=pick.Physical || !pick.Matches(move.Item)))
            throw new InvalidOperationException("选中的背包格位已变更，已停止入库。");
        if(move.Pick is {} delivery && (move.From.Key!="bag" || move.To.Key=="bag" ||
            delivery.Target!=null && delivery.Target!=move.To.Key || move.Item.Count!=delivery.Amount ||
            !Transfer.SameKind(move.Item,delivery.Item)))
            throw new InvalidOperationException("标记入库的数量、品质或目标不符。");
        var (from,i)=Resolve(move.From,move.Item);
        var (to,j)=Resolve(move.To,move.Other);
        if(from==to && i==j)throw new InvalidOperationException("来源与目标重复。");
        if(move.Merging)
        {
            var manager=InventoryManager.Instance();
            if(manager==null)throw new InvalidOperationException("库存服务暂不可用。");
            var a=manager->GetInventorySlot(from,i);
            var b=manager->GetInventorySlot(to,j);
            if(a==null || b==null || a->GetBaseItemId()!=move.Item.Id || b->GetBaseItemId()!=move.Item.Id ||
               a->GetItemId()!=b->GetItemId() || a->Quantity!=move.Item.Count || b->Quantity!=move.Other!.Count)
                throw new InvalidOperationException("游戏中的两堆物品编号、品质或数量不一致，未发送合堆。");
        }
        return new((int)from,i,(int)to,j);
    }

    private static unsafe int IssueMove(MoveSlots pair)=>InventoryManager.Instance()->MoveItemSlot(
        (InventoryType)pair.From,pair.I,(InventoryType)pair.To,pair.J,true);

    private string DescribeMove(TransferRun job,Transfer move)=>
        job.Path.Armory is {} armory && move.From.Key==ArmoryLayout.Key?
            $"{Name(move.Item.Id)}   {armory.Position(move.From.Slot)} → "+
            (move.To.Key==ArmoryLayout.Key?armory.Position(move.To.Slot):$"背包中转格 {move.To.Slot+1}"):
            move.Describe(Name,Label,job.Path.Before.GetValueOrDefault("bird")?.Length??0);

    private unsafe bool DispatchBatch(TransferRun job,long now,string key)
    {
        if(job.Limit==1 || !job.Current.Moves[job.Index].Ordinary)return false;
        var details=new List<string>(job.Limit);
        bool sent=job.TryBatch(now,
            move=>move.RowsReady(NativeRow)?ResolvePair(move):null,
            (move,pair)=>
            {
                // Previous calls may have updated the native inventory already.
                // Check each untouched slot pair again, without draining the queue.
                if(!Moving || run!=job || player.ContentId!=job.Owner || client.TerritoryType!=job.Zone ||
                   UnsafeWindow() || InventoryManager.Instance()==null || ResolvePair(move)!=pair)
                    throw new InvalidOperationException("批量移动时窗口或格位发生变化，已停止发送。");
                if(key is not ("bag" or "bird"))
                {
                    var rm=RetainerManager.Instance();
                    if(tour?.Current is not {} row || row.Key!=key || !RetainerInventoryOwner(rm,key,row.Name) ||
                       !condition[ConditionFlag.OccupiedSummoningBell])
                        throw new InvalidOperationException("批量移动时雇员已改变，已停止发送。");
                }
                details.Add($"{DescribeMove(job,move)} #{move.Item.Id} [{pair.From},{pair.I}]→[{pair.To},{pair.J}]");
                job.Trace=$"第 {job.TotalConfirmed+1} 步起  "+string.Join(" | ",details);
                return IssueMove(pair);
            });
        if(!sent)return false;
        var names=job.Current.Moves.GetRange(job.Index,job.PendingCount).Select(x=>Name(x.Item.Id));
        job.Description=$"等待核对本批 {job.PendingCount} 步    "+string.Join("、",names);
        if(job.Result!=0 || job.ErrorToast!="")
        {
            job.Description+="  ·  已停止追加操作";
            log.Warning($"CrossSort 批量发送中断，返回 {job.Result}。{job.Trace} {job.ErrorToast}");
        }
        else if(job.Batches==0)log.Information($"CrossSort 已连续提交首批 {job.PendingCount} 步，等待整批确认。");
        return true;
    }

    private unsafe bool TickBatch(TransferRun job,long now,string key,Stack?[]? remote,bool stable=true)
    {
        if(job.Done || key!=job.Current.Key || client.TerritoryType!=job.Zone || player.ContentId!=job.Owner ||
           !client.IsLoggedIn || client.IsGPosing || gui.GameUiHidden || UnsafeWindow() ||
           condition.Any(ConditionFlag.InCombat,ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,
               ConditionFlag.LoggingOut,ConditionFlag.TradeOpen,ConditionFlag.Unconscious,ConditionFlag.Casting))
            throw new InvalidOperationException("角色、场景或窗口状态改变。");
        if(!SaddleLayout.PlanFits(job.Expected,CurrentBirdCapacity()))
            throw new InventoryDriftException("鸟包可用格数已变化，请重新读取。");
        if(key=="bird" && (BellOpen() || Ready("InventoryBuddy")==null || remote==null ||
            !SaddleLayout.Matches(remote.Length,job.Expected[key].Length)))
            throw new InvalidOperationException("鸟包窗口状态已改变。");
        if(key is not ("bag" or "bird" or ArmoryLayout.Key))
        {
            var rm=RetainerManager.Instance();
            if(!condition[ConditionFlag.OccupiedSummoningBell] || tour?.Current is not {} row ||
               row.Key!=key || !RetainerInventoryOwner(rm,key,row.Name) ||
               remote==null || Visible("RetainerList") || Visible("Talk") || Visible("SelectString") ||
               (Ready("InventoryRetainer")==null && Ready("InventoryRetainerLarge")==null))
                throw new InvalidOperationException("当前雇员身份或物品栏状态改变。");
        }
        var manager=InventoryManager.Instance();
        if(manager==null)throw new InvalidOperationException("库存服务暂不可用。");
        void Timeout(string detail)=>RecoverOrStop(job,(job.Retried?"已自动补发一次，":"")+
            (job.Result==0?"9 秒内未能核对全部格位。":$"游戏返回 {job.Result}，9 秒内未核实结果。")+detail);
        if(job.LastProgress==0)job.LastProgress=now;
        job.Prefetch(NativeRow);
        foreach(ref var op in manager->PendingOperations)
            if(!op.IsEmpty)
            {
                job.ResetObservation();job.ResetMergeDelay();
                if(job.Expired(now)){Timeout("游戏库存队列仍有操作未结束。");return false;}
                if(job.Pending==null && now-job.LastProgress>=9000)RecoverOrStop(job,"游戏库存仍有未完成操作。");
                return false;
            }
        if(job.Pending!=null && now-job.SentAt<job.MinCheckMs)return false;
        // Recovery can verify the final command while keeping this window
        // open. Recheck the complete layout once more before leaving it.
        var checking=job.Pending ?? job.Current.Moves.ElementAtOrDefault(job.Index);
        if((checking==null || key=="bird" || job.PendingCount>1 || checking.Merging || checking.Alignment ||
            checking.Ordinary && (job.Limit>1 || checking.Other==null)) && SorterBusy(key))
        {
            job.ResetObservation();job.ResetMergeDelay();
            if(job.Expired(now))Timeout("游戏仍在调整格位显示顺序。");
            else if(job.Pending==null && now-job.LastProgress>=9000)RecoverOrStop(job,"游戏仍在整理格位，未发送移动。");
            return false;
        }
        var bag=Read(Bag,140);
        if(key==ArmoryLayout.Key && bag!=null && job.Path.Armory!=null)remote=ReadArmory(bag).Items;
        if(bag==null || !Ordered("bag") || !Ordered(key))
        {RecoverOrStop(job,"无法核实游戏显示顺序，暂停移动。");return false;}
        if(job.VisitDrift==PreviewDrift.Visit &&
           (now-Interlocked.Read(ref lastInventoryChange)<1000 || SorterBusy(key)))
        {
            if(now-job.LastProgress>=15000)EndTour("当前仓库库存持续变化，未发送移动。");
            else job.Description="等待收货和库存更新完成";
            return false;
        }
        if(job.Pending==null && !job.Match(bag,remote))
        {
            if(job.Path.Armory!=null && remote!=null && remote.SequenceEqual(job.Expected[key]) &&
               job.AcceptArmoryRewards(bag))
            {
                job.Description="已核对雇员收货，继续存入中转装备";job.LastProgress=now;return false;
            }
            if(gearPickup==null || job.VisitDrift!=PreviewDrift.Visit)
            {RecoverOrStop(job,"实际库存与当前步骤不符。",job.VisitDrift);return false;}
            bool bagChanged=!bag.SequenceEqual(job.Expected["bag"]);
            bool remoteChanged=remote!=null && !remote.SequenceEqual(job.Expected[key]);
            if(!job.RefreshPickup(bag,remote,out var problem)){EndTour(problem);return false;}
            log.Information($"CrossSort 取件前已按实况更新空位 · 背包变化 {bagChanged} · 当前仓变化 {remoteChanged} · 来源格未变");
            job.Description="已更新取件空位，复核后继续";
            job.LastProgress=now;
            return false;
        }
        if(job.Pending!=null)
        {
            if(job.Expired(now))
            {
                string Item(Stack? x)=>x==null?"空格":$"{Name(x.Id)} {x.Grade} ×{x.Count}";
                var diff=new List<string>();
                void Compare(string store,Stack?[] actual)
                {
                    var expected=job.Expected[store];
                    for(int i=0;i<actual.Length && diff.Count<2;i++)
                        if(actual[i]!=expected[i])
                            diff.Add($"{Label(store)} {WorkspaceLayout.SlotLabel(store,actual.Length,i)}，预计 {Item(expected[i])}，实读 {Item(actual[i])}。");
                }
                Compare("bag",bag);
                if(remote!=null)Compare(key,remote);
                Timeout(diff.Count==0?"格位刚刚匹配，尚未通过稳定性核对。":"\n"+string.Join("\n",diff));
                return false;
            }
            if(!job.Acknowledged(bag,remote,now))
            {
                if(job.AlignmentCount>0)job.Description="检测到落格偏移，正在复核本批所有物品和空格";
                if(job.CanRetry(now) && job.Pending.RowsReady(NativeRow))
                {
                    var pair=ResolvePair(job.Pending);
                    if(job.RetryMerge(bag,remote,pair,now,()=>IssueMove(pair)))
                    {
                        job.Description=DescribeMove(job,job.Pending)+"  ·  已自动补发一次，等待核对";
                        log.Information($"CrossSort 合堆返回 6，库存与格位未变，自动补发结果 {job.Result}。{job.Trace}");
                    }
                }
                return false;
            }
            if(job.Result!=0 || job.Retried)log.Information($"CrossSort 库存已连续核实，返回 {job.Result}。{job.Trace} {job.ErrorToast}");
            int count=job.PendingCount;
            int align=job.AlignmentCount;
            bool chain=align==0 && (job.CanChain || count>1 && job.Result==0 && job.ErrorToast=="");
            if(align>0)
            {
                job.Description=$"已核实 {count} 步，追加 {align} 步仓内归位";
                log.Information($"CrossSort 第 {job.TotalConfirmed+1} 步起 {count} 步已核实，追加 {align} 步仓内归位。");
            }
            if((count>1 || job.Limit>1 && job.Pending.Ordinary) && (job.Result!=0 || job.ErrorToast!=""))
            {
                job.Width=1;
                log.Warning("CrossSort 本批出现异常后已完整核实，后续切换为逐步确认。");
            }
            var deposit=job.Pending;
            job.Confirm(now);
            if(deposit.Pick is {} pick)
            {
                deposits.Remove(pick.Slot);
                delivered[deposit.To]=job.Expected[deposit.To.Key][deposit.To.Slot]!;
                if(pick.Partial)delivered[new("bag",pick.Slot)]=job.Expected["bag"][pick.Slot]!;
            }
            if(align>0)
                foreach(var fix in job.Current.Moves.GetRange(job.Index,align))
                    log.Information("CrossSort 计划归位 "+DescribeMove(job,fix));
            if(job.TotalConfirmed%100<count)
                log.Information($"CrossSort 已核对 {job.TotalConfirmed}/{job.PriorConfirmed+job.Path.Count} 步，批量移动={job.Fast}，用时 {(now-job.StartedAt)/1000.0:F1} 秒。");
            if(job.Index<job.Current.Moves.Count && !chain)return false;
        }
        if(job.Index>=job.Current.Moves.Count)
        {
            // A successful move can be acknowledged on the first final frame.
            // Keep this visit open until the slots and physical map agree twice.
            if(!stable)
            {
                if(now-job.LastProgress>=9000)RecoverOrStop(job,"雇员库存或显示顺序未稳定。");
                return false;
            }
            job.Visit++;job.Index=0;job.LastProgress=0;
            job.Description="本仓已核对，正在返回";
            return true;
        }
        var move=job.Current.Moves[job.Index];
        if(move.Remote!=null && move.Remote!=key)throw new InvalidOperationException("计划超出当前仓库。");
        job.Description=(move.Alignment?"落格修正   ":"")+DescribeMove(job,move);
        if(!move.RowsReady(NativeRow))
        {
            job.ResetMergeDelay();
            if(!job.DataWaiting)log.Information($"CrossSort 等待游戏物品表，第 {job.TotalConfirmed+1} 步 #{move.Item.Id} 目标 #{move.Other?.Id??0}");
            job.DataWaiting=true;
            if(now-job.LastProgress>=9000)RecoverOrStop(job,$"游戏物品表未就绪，未发送 {job.Description}。");
            else job.Description+="  ·  正在加载游戏物品数据";
            return false;
        }
        if(job.DataWaiting)
        {
            log.Information($"CrossSort 游戏物品表已就绪，第 {job.TotalConfirmed+1} 步，等待 {now-job.LastProgress} ms");
            job.DataWaiting=false;
        }
        if(DispatchBatch(job,now,key))return false;
        var slots=ResolvePair(move);
        var (from,i,to,j)=slots;
        if(move.Merging && !job.MergeSettled(from,i,to,j,now))
        {
            if(now-job.LastProgress>=9000)RecoverOrStop(job,"合堆格位持续变化，未发送操作。");
            else job.Description+="  ·  等待格位稳定";
            return false;
        }
        job.Trace=$"第 {job.TotalConfirmed+1} 步 {job.Description}  #{move.Item.Id} {(InventoryType)from}[{i}] → {(InventoryType)to}[{j}] "+
            $"目标 #{move.Other?.Id??0} 背包空格 {bag.Count(x=>x==null)} 仓库空格 {remote?.Count(x=>x==null)}";
        if(NeedsUniqueCheck(move) && Owned(manager,move.Item.Id))
        {
            failedStep=move;
            EndTour("角色已有同款唯一物品，请检查背包、兵装库和已穿戴装备。");
            return false;
        }
        int result=move.Split>0 ? manager->SplitItem((InventoryType)from,i,move.Split) : IssueMove(slots);
        job.Sent(move,now,result,slots);
        if(result!=0)
        {
            string previous=job.Index>0?DescribeMove(job,job.Current.Moves[job.Index-1]):"本批第一步";
            log.Warning($"CrossSort 返回 {result}，等待库存核对。{job.Trace}  上一步 {previous}，间隔 {now-job.LastProgress} ms");
            job.Description+=$"  ·  返回 {result}，正在核对库存";
        }
        return false;
    }

    private static Inv[] StorePages(string key)=>key switch {"bag"=>Bag,"bird"=>Saddle,ArmoryLayout.Key=>ArmoryPages,_=>RetainerPages};

    private int LocatePhysical(string key,int container,ushort offset)
    {
        int page=Array.IndexOf(StorePages(key),(Inv)container);
        return page>=0 && displayOrders.TryGetValue(key,out var order)
            ?order.DisplayAt(new SourceSlot(page,offset)):-1;
    }

    private (InventoryType,ushort) Resolve(Cell cell,Stack? expected)
    {
        if(cell.Key=="bird" && (!SaddleLayout.Matches(birdCapacity,CurrentBirdCapacity()) ||
            (uint)cell.Slot>=birdCapacity))
            throw new InventoryDriftException("鸟包容量已变化，请重新读取。");
        var pages=StorePages(cell.Key);
        var loc=displayOrders[cell.Key].PhysicalAt(cell.Slot);
        var container=pages[loc.Page];
        var items=inventory.GetInventoryItems(container);
        if((uint)loc.Slot>=items.Length)throw new InvalidOperationException("实际槽位越界。");
        ref readonly var item=ref items[loc.Slot];
        if(expected==null?!item.IsEmpty:
           expected.Locked || item.IsEmpty || item.BaseItemId!=expected.Id || item.IsHq!=expected.Hq ||
           item.Quantity!=expected.Count || item.IsCollectable || item.IsRelic)
            throw new InventoryDriftException("底层物品校验未通过。");
        return ((InventoryType)container,(ushort)loc.Slot);
    }
}
