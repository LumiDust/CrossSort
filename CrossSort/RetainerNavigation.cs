using Dalamud.Game.ClientState.Conditions;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private RetainerTour? tour;
    private PreviewRead? previewRead;
    private bool CanUsePreview(Schedule path)=>!demo && (!requiresRead || path.InternalArmory) && character==player.ContentId &&
        (!BellOpen() || Visible("RetainerList") && (path.OnDemand || path.FirstRetainer!=null)) &&
        (path.OnDemand ? Ordered("bag") :
            previewRead?.Covers(character,client.TerritoryType,Environment.TickCount64,path)==true &&
            path.Before.All(e=>Ordered(e.Key) && stores.TryGetValue(e.Key,out var cached) &&
                cached.Slots.SequenceEqual(e.Value)));
    private readonly Dictionary<string,Store> staged=new();
    private readonly BellScan stableInventory;
    private long nextTour;
    private string tourNotice="";
    private int noticePage=-1;
    private bool tourFailed;
    private bool Running=>listing is {Confirmed:true} || gearJob!=null || tour?.Running==true || run!=null || gate!=null;

    // A standalone bell search has no tour. Keep it out of Running (which
    // drives the tour UI), but reserve the inventory until opening is over.
    private bool StockQueryConflict=>listing!=null || Running || native!=null || production!=null || pendingNote!=null ||
        sortDialog || order!=null || ReviewingGear || repairUntil!=0 || specialDraft!=null ||
        routeTrial!=null || presetReview!=null || (opened && section==1 && advice!=null) || bellSession.Pending;
    private bool IpcConflict=>companyTask!=null || loopTask!=null || spaceRequest is {Active:true} || InventoryTaskActive;
    private bool InventoryTaskActive=>StockQueryConflict || transferReview!=null || armorReview || kitPreview!=null || ReviewingExchangeKit;
    private bool NewTaskBlocked=>IpcConflict || ipcRequest?.Active==true;

    private void StopTasks(string reason)
    {
        CancelProduction();
        // EndTour releases the bell and also ends an intercepted native list.
        EndTour(reason);
    }

    private void EndTour(string reason="",bool completed=false)
    {
        if(listing!=null)FinishListing(reason);
        standaloneBird=null;
        if(!completed && spaceRequest is {Active:true} task)
        {
            task.Stop(false,reason==""?"库存操作已中止。":reason);
            RestoreSpaceWindow(task);
        }
        if(reason!="" && (tour!=null || gate!=null))
            log.Warning($"CrossSort 仓库任务结束 · 找铃={bellSession.Phase} · 雇员={tour?.Phase} · 切换={gate?.Target} · {reason}");
        if(reason!="")ipcRequest?.Stop();
        if(reason!="")sortChoice.Reset();
        gearPickup=null;
        if(gearJob!=null){EndGear(reason==""?"任务已取消。":reason);return;}
        if(reason!="" && production is {Phase:Stage.Pickup})EndProduction(reason);
        pendingNote=null;
        bool localSort=BagOnlyPreview && run?.Path.Before.Count==1;
        sortDialog=false;planning=null;frozen=null;
        if(run!=null)
        {
            previewRead=null;
            if(run.Executing || run.Recoveries>0)
            {
                if(run.Pending!=null && run.PendingCount==1)failedStep=run.Pending;
                log.Warning($"CrossSort 停止，已确认 {run.TotalConfirmed} 步。{reason} {run.Trace} 返回 {run.Result} 同期提示 {run.ErrorToast}");
                reason=$"已停止，已确认 {run.TotalConfirmed} 步。{reason}  已移动的物品不会自动撤回，请重新读取。";
                if(run.Path.Transit!=null)
                    reason+="\n请先核对背包里的中转物品。重新开始会保护当时背包中的所有物品。";
                if(run.Path.Armory!=null && !run.Path.InternalArmory)
                {
                    armorPending=ArmoryContinuation.Capture(run);
                    reason+="\n请检查中转装备。"+(armorPending==null?"":$"可在兵装库核对续存 {armorPending.Remaining.Length} 件。");
                }
                if(run.PendingCount>1)reason+=$"\n当前批次 {run.PendingCount} 步尚未全部核实，部分物品可能已经移动。";
                if(failedStep!=null)reason+=$"\n第 {run.TotalConfirmed+1} 步未确认    {DescribeMove(run,failedStep)}";
                if(run.ErrorToast!="")reason+=$"\n同期游戏提示    {run.ErrorToast}";
                foreach(var k in run.Path.Before.Keys.Where(k=>k!="bag"))stores.Remove(k);
                dirty=true;view="bag";page=0;
            }
            else if(reason=="") reason="已取消整理，未移动物品。";
            if(run.Path.HasDeposits)ClearDeposits();
            RecordRun(run,false);
            run=null;requiresRead=true;
        }
        gate=null;readBird=false;tour=null;stableInventory.Clear();staged.Clear();manual.Clear();
        StopBell();nextRead=nextBellPoll=0;
        tourFailed=reason!="";
        tourNotice=reason;noticePage=-1;
        if(tourFailed && !localSort) section=0;
        if(tourFailed && native!=null)StopNative(reason);
    }

    private bool tourWalkToBell;
    private void StartTour(bool walkToBell=true)
    {
        if(demo || tour!=null || gate!=null || Moving || !client.IsLoggedIn || character==0) return;
        if(run is not {Recovering:true} && InventoryConflict() is {Length:>0} conflict)
        {EndTour(conflict);return;}
        StopBell();tourWalkToBell=walkToBell;
        Open();
        selected.Clear();bagSelection.Clear();focus=dragging=0;focusSlot=-1;
        nextTour=0;status=detail=tourNotice="";tourFailed=false;
        staged.Clear();stableInventory.Clear();manual.Clear();
        var checks=pendingNote?.Check;
        if(spaceRequest is not {Active:true} && pendingNote==null &&
            (run==null?sortTarget:run.Path.Target)?.OnlySpace==true)
            standaloneBird??=new();
        readBird=run?.Path.Before.ContainsKey("bird") ?? checks?.Contains("bird") ?? Included("bird");
        bool reuse=run is {Recovering:false} confirmed && CanUsePreview(confirmed.Path);
        previewRead=null;
        if(!reuse && run is {Recovering:false,Path.OnDemand:true})
        {EndTour("请先返回雇员名单或退出交互，再开始整理。");return;}
        if(reuse && run is {} cached)
        {
            var bag=Read(Bag,140);
            if(bag==null || !Ordered("bag")){EndTour("当前背包未就绪，未移动物品。");return;}
            readBird=false;
            cached.UsingPreview=true;
            if(BellOpen() && cached.Path.FirstRetainer==null)
            {
                bellFault=false;nextBellPoll=0;
                tour=new(Environment.TickCount64,character,client.TerritoryType,[],[]);
                return;
            }
            BeginTransfers(bag,cached);
            return;
        }
        if(run is {} local && local.Path.Before.Count==1 && local.Path.Before.ContainsKey("bag"))
        {
            PublishTour();
            return;
        }
        if(run!=null ? run.Path.Before.Keys.All(k=>k is "bag" or "bird") :
            checks!=null?checks.All(k=>k=="bird"):
            settings.NoRetainers || roster.Count>0 && roster.Keys.All(settings.Exclude.Contains))
        {
            if((readBird || production?.Kit!=null) && Visible("RetainerList"))
            {
                // Empty selection closes only a verified list, without summoning anyone.
                bellFault=false;nextBellPoll=0;
                tour=new(Environment.TickCount64,character,client.TerritoryType,[],[]);
                return;
            }
            FinishRead();
            return;
        }
        // Validate the saddlebag first when possible so the last verified
        // retainer can stay open for the first move. Never skip a check.
        if(readBird && run is {Recovering:false} start && start.Path.ReuseAfterCheck(BellOpen())!=null)
            SwitchWindow(WindowTarget.CheckBirdFirst);
        else if(!BellOpen() && Visible("InventoryBuddy"))SwitchWindow(WindowTarget.Retainers);
        else BeginBellTour();
    }

    private void FinishRead()
    {
        if(run is {Executing:true} job){AdvanceVisit(job);return;}
        if(run is {UsingPreview:true,Executing:false,Recovering:false} && tour?.Queue.Count==0)
        {tour=null;PublishTour();return;}
        if(tour!=null && (staged.Count-(staged.ContainsKey("bird")?1:0)!=tour.Queue.Count || tour.Queue.Any(x=>!staged.ContainsKey(x.Key))))
        {EndTour("雇员库存数据不完整，请重新读取。");return;}
        if(readBird)SwitchWindow(WindowTarget.ReadBird);
        else PublishTour();
    }

    private void PublishTour()
    {
        if(staged.TryGetValue("bird",out var snapshot) && !SaddleLayout.Matches(snapshot.Slots.Length,CurrentBirdCapacity()))
        {EndTour("读取期间鸟包可用格数发生变化，请刷新库存。");return;}
        if(run is {Recovery:RecoveryPhase.Reading} recovering)
        {
            tour=null;gate=null;readBird=false;
            recovering.FinishReread(Environment.TickCount64);
            return;
        }
        var bag=Read(Bag,140);
        if(run is {} executing)
        {
            if(bag!=null) BeginTransfers(bag,executing);
            else EndTour("背包未就绪。");
            return;
        }
        if(bag==null || readBird && !staged.ContainsKey("bird"))
        {
            EndTour("库存数据不完整，请重新读取。");return;
        }
        int count=staged.Count-(readBird?1:0);
        string readSummary= (count>0?$"{count} 名雇员、":"")+
            (readBird?$"{staged["bird"].Slots.Length} 格鸟包和":"")+"背包"+(readBird?SaddleNotice:"");
        failedStep=null;
        Remember("bag","背包",bag);
        foreach(var s in staged.Values) Remember(s.Key,s.Name,s.Slots,s.Time);
        previewRead=new(character,client.TerritoryType,Environment.TickCount64,
            staged.Keys.Append("bag").ToHashSet());
        foreach(var key in stores.Keys.Where(k=>k!="bag" && k!="bird" && !roster.ContainsKey(k)).ToArray())
            stores.Remove(key);
        var note=pendingNote;
        if(note?.Check!=null)
        {
            if(staged.Keys.Any(k=>!Ordered(k)) || !note.Check.SetEquals(staged.Keys))
            {EndTour("实读仓库与本次补货范围不符，未移动物品。");return;}
            foreach(var (key,store) in staged)note.Verified[key]=store;
        }
        EndTour(completed:true);requiresRead=false;
        dirty=true;
        if(section==ArmoryPage){armorRefresh=0;armorReview=false;armoryPlan=null;}
        else if(section is not (1 or 2 or 6 or SpacePage) && !EquipmentPage)section=0;
        page=0;view=section==0?FirstSortStore():"bag";status=detail="";
        noticePage=section;
        tourNotice=$"读取完成   ·   已更新 {readSummary}   ·   {DateTime.Now:HH:mm:ss}";
        log.Information("CrossSort "+tourNotice);
        if(spaceRequest is {Active:true} task)
        {
            ContinueSpace(task,bag,true);
            return;
        }
        if(native is {Reading:true} list)
        {
            list.CheckedScope=true;list.Recheck();return;
        }
        if(note!=null)
        {
            if(note.Refill)RunNotebook(note);
            else FinishNotebook("库存已更新。");
        }
    }

    private unsafe AtkUnitBase* Ready(string name)
    {
        var p=gui.GetAddonByName<AtkUnitBase>(name);
        return p!=null && p->IsVisible && p->IsReady?p:null;
    }

    private bool rosterVerified;
    private static unsafe Dictionary<string,string>? ReadRoster(RetainerManager* manager)
    {
        if(manager==null || !manager->IsReady)return null;
        var slots=manager->Retainers;
        var entries=new RetainerIdentity[slots.Length];
        for(int i=0;i<slots.Length;i++)
        {
            ref readonly var entry=ref slots[i];
            entries[i]=new(entry.RetainerId,entry.RetainerId==0 || !entry.Available?"":entry.NameString,entry.Available);
        }
        return RetainerRoster.Available(entries,manager->MaxRetainerEntitlement,manager->DisplayOrder);
    }

    private void PublishRoster(Dictionary<string,string> names,bool displayed=false)
    {
        if(rosterVerified && (displayed?roster.SequenceEqual(names):
            roster.Count==names.Count && names.All(p=>roster.GetValueOrDefault(p.Key)==p.Value)))return;
        foreach(var key in roster.Keys)
        {
            if(!names.TryGetValue(key,out var name))
            {
                stores.Remove(key);displayOrders.Remove(key);orderState.Remove(key);
                bridgeReadings.Invalidate(key);
            }
            else if(stores.TryGetValue(key,out var store) && store.Name!=name)
                stores[key]=store with{Name=name};
        }
        roster.Clear();
        foreach(var entry in names)roster.Add(entry.Key,entry.Value);
        rosterVerified=true;
        previewRead=null;dirty=true;noteRefresh=0;
        RememberRoster();
    }

    // GetActiveRetainer is based on the last selection. The independent
    // inventory sorter must have switched to that same owner as well.
    private static unsafe bool RetainerInventoryOwner(RetainerManager* manager,string key,string name)
    {
        if(manager==null || !manager->IsReady)return false;
        var active=manager->GetActiveRetainer();
        var order=ItemOrderModule.Instance();
        return active!=null && active->Available && active->RetainerId!=0 &&
            active->RetainerId.ToString()==key && active->NameString==name &&
            manager->LastSelectedRetainerId==active->RetainerId && order!=null &&
            order->ActiveRetainerId==active->RetainerId;
    }

    // The list order can differ from the manager's storage order. Read the actual displayed names.
    private unsafe List<RetainerRow>? Rows(AtkUnitBase* list,RetainerManager* manager)
    {
        var names=ReadRoster(manager);
        if(names==null || list==null || list->AtkValues==null) return null;
        var visible=new List<(string Name,int Index)>();
        var values=list->AtkValuesSpan;
        for(int i=0;i<RetainerRoster.Capacity && 3+i*10+8<values.Length;i++)
        {
            int start=3+i*10;
            ref var label=ref values[start];
            ref var available=ref values[start+8];
            if(available.Type!=AtkValueType.Bool || available.Byte==0) continue;
            if(label.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString)
               || label.String.Value==null) return null;
            var display=MemoryHelper.ReadSeStringNullTerminated((nint)label.String.Value).TextValue.Trim();
            visible.Add((display,i));
        }
        var rows=RetainerRoster.Bind(names,visible);
        if(rows!=null)PublishRoster(rows.ToDictionary(r=>r.Key,r=>r.Name),true);
        return rows;
    }

    private static unsafe void ChooseRow(AtkUnitBase* list,RetainerRow row)
    {
        AtkValue* args=stackalloc AtkValue[4];
        args[0]=new(){Type=AtkValueType.Int,Int=2};
        args[1]=new(){Type=AtkValueType.UInt,UInt=(uint)row.Index};
        args[2]=args[3]=default;
        list->FireCallback(4,args,true);
    }

    private static unsafe void SelectEntry(AtkUnitBase* addon,int index,bool update=true)
    {
        AtkValue v=new(){Type=AtkValueType.Int,Int=index};
        addon->FireCallback(1,&v,update);
    }

    private unsafe (int Inventory,int Leave) MenuChoices(AtkUnitBase* menu,uint actionLabel=2378)
    {
        if(menu==null) return (-1,-1);
        var popup=&((AddonSelectString*)menu)->PopupMenu.PopupMenu;
        if(popup->EntryCount is <1 or >32 || popup->EntryNames==null) return (-1,-1);
        var entries=new List<string>();
        for(int i=0;i<popup->EntryCount;i++)
        {
            var s=popup->EntryNames[i].Value;
            if(s==null) return (-1,-1);
            entries.Add(MemoryHelper.ReadSeStringNullTerminated((nint)s).TextValue);
        }
        var labels=data.GetExcelSheet<Addon>();
        return (RetainerTour.MenuIndex(entries,labels.GetRow(actionLabel).Text.ToString()),
                RetainerTour.MenuIndex(entries,labels.GetRow(2383).Text.ToString()));
    }

    private static unsafe void AdvanceGreeting(AtkUnitBase* talk)
    {
        var stage=AtkStage.Instance();
        if(stage==null || talk==null) return;
        AtkEvent e=new(){Target=&stage->AtkEventTarget,Listener=(AtkEventListener*)talk,
            State=new(){StateFlags=(AtkEventStateFlags)132}};
        AtkEventData payload=default;
        talk->ReceiveEvent(AtkEventType.MouseDown,0,&e,&payload);
        talk->ReceiveEvent(AtkEventType.MouseClick,0,&e,&payload);
        talk->ReceiveEvent(AtkEventType.MouseUp,0,&e,&payload);
    }

    private unsafe void PollTour(long now)
    {
        if(tour is not {Running:true} job || now<nextTour) return;
        nextTour=now+200;
        if(job.Character!=player.ContentId || client.TerritoryType!=job.Territory || client.IsGPosing ||
           condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut,
                         ConditionFlag.InCombat,ConditionFlag.TradeOpen,ConditionFlag.Unconscious))
        { EndTour("角色或场景状态改变，读取已停止。");return; }
        if(bellFault || bellSession.Phase==BellPhase.Stopped)
        { EndTour(bellSession.Message);return; }
        var manager=RetainerManager.Instance();
        var list=Ready("RetainerList");
        var menu=Ready("SelectString");
        var talk=Ready("Talk");
        bool bell=condition[ConditionFlag.OccupiedSummoningBell];
        bool inv=Ready("InventoryRetainer")!=null || Ready("InventoryRetainerLarge")!=null;
        bool unsafeWindow=UnsafeWindow();
        if(listing is {Confirmed:true} sale)
        {
            if(!SaleOwnerValid(sale) || InventoryConflict(false)!="")
            {EndTour("角色、服务器或其他任务状态改变，上架已停止。");return;}
            if(!ListingPricingReady(sale) && sale.Receipt==null)
            {EndTour("DR 改价模块不可用，已停止后续上架。");return;}
            if(job.Phase==TourPhase.Inventory)
            {
                PollListing(sale,manager,bell,now);
                return;
            }
        }
        if(job.Phase==TourPhase.List)
        {
            bool venture=bell && (inv || menu!=null || talk!=null || Visible("RetainerTaskAsk") ||
                Visible("RetainerTaskResult") || Visible("RetainerTaskList") || Visible("RetainerTaskSupply"));
            bool busy=unsafeWindow || now-Interlocked.Read(ref lastInventoryChange)<1000;
            var inventory=InventoryManager.Instance();
            if(inventory==null)busy=true;
            else foreach(ref var op in inventory->PendingOperations)
                if(!op.IsEmpty){busy=true;break;}
            bool ready=bell && list!=null && manager!=null && manager->IsReady;
            bool wasWaiting=job.WaitingForList;
            Stack?[]? handoffBag=null;
            if(wasWaiting && ready && !busy && !venture && (run?.AtBellBoundary==true || pendingNote?.Check!=null))
            {
                if(!SorterBusy("bag"))handoffBag=Read(Bag,140);
                busy=handoffBag==null || !Ordered("bag");
            }
            // OccupiedSummoningBell can briefly rise and fall before any addon
            // appears. Do not start the 120s external handoff on that flag alone.
            bool observed=BellOpen() && (!bellSession.AwaitingReply || venture || list!=null);
            var handoff=job.Handoff(now,observed,ready,busy,
                !bellSession.Pending && !bellSession.CoolingDown(now) && BlockingReason()=="",venture);
            CurrentMetrics?.Handoff(now,job.WaitingForList && handoff!=BellHandoff.Stop);
            switch(handoff)
            {
                case BellHandoff.Wait:return;
                case BellHandoff.Stop:EndTour(job.Failure);return;
                case BellHandoff.Reopen:
                    log.Information("CrossSort 雇员轮询已退出，重新打开雇员铃一次");
                    StartBell(tourWalkToBell);return;
            }
            if(wasWaiting)log.Information("CrossSort 雇员名单和库存已稳定，接续任务");
            if(handoffBag!=null && run is {} moving && moving.BellBagChanged(handoffBag) && !moving.AcceptArmoryRewards(handoffBag))
            {
                RecoverOrStop(moving,"雇员轮询后背包变化，选人前按实况重算。",PreviewDrift.Bell);
                return;
            }
            if(handoffBag!=null && pendingNote is {Refill:true,Check:not null} note)
            {
                if(!NoteValid(note)){EndTour("配方或角色改变，已取消补货。");return;}
                var checks=NextChecks(note,new("bag","背包",handoffBag,DateTime.Now));
                if(!checks.SetEquals(note.Check))
                {
                    note.Check=checks;
                    readBird=checks.Contains("bird");
                    log.Information($"CrossSort 轮询后重新核对备料缺口，还需检查 {checks.Count} 个仓库");
                    tour=NoteTour(checks,now);
                    return;
                }
            }
        }
        if(unsafeWindow)
        { EndTour("出现其他操作窗口，已停止读取。请自行处理。");return; }
        var active=manager!=null && manager->IsReady && bell?manager->GetActiveRetainer():null;
        string? id=active==null || !active->Available || active->RetainerId==0 ||
            manager->LastSelectedRetainerId!=active->RetainerId?null:active->RetainerId.ToString();
        if(job.Phase==TourPhase.List && inv && bell && list==null && menu==null && talk==null &&
            !Moving && id!=null && roster.TryGetValue(id,out var known) && RetainerInventoryOwner(manager,id,known))
        {
            var inventoryManager=InventoryManager.Instance();
            var currentAgent=AgentRetainer.Instance();
            if(inventoryManager==null || currentAgent==null || !currentAgent->IsAgentActive())
            {EndTour("无法核实当前雇员物品栏。");return;}
            foreach(ref var op in inventoryManager->PendingOperations)
                if(!op.IsEmpty){EndTour("仍有库存操作未结束，请稍后再读取。");return;}
            if(job.BeginReturn(now,new(id,known,-1)))
            {
                log.Information("CrossSort 从已打开的雇员物品栏返回名单。");
                currentAgent->Hide();return;
            }
        }
        // While greeting, the manager may still hold the last selection. Verify the summoned actor
        // independently for the dialogue only. Inventory access still requires the actual manager ID.
        string? dialogueOwner=id;
        if(bell && job.Phase==TourPhase.Greeting && job.Current!=null && (talk!=null || menu!=null))
        {
            var actors=objects.Where(x=>x.ObjectKind==Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Retainer)
                .Select(x=>x.Name.TextValue).Take(2).ToArray();
            if(actors.Length==1 && actors[0]==job.Current.Name) dialogueOwner=job.Current.Key;
        }
        var rows=list!=null && job.Phase is TourPhase.List or TourPhase.Returning ? Rows(list,manager):null;
        if(rows!=null && listing is {} review && !CheckSaleRoster(review,rows))return;
        uint label=job.Phase==TourPhase.Greeting && listing is {Confirmed:true} selling
            ?selling.Leg.MenuLabel:2378u;
        var choices=menu!=null && bell && !inv && !Visible("RetainerList") && job.Phase is TourPhase.Greeting or TourPhase.Leaving
            ? MenuChoices(menu,label) : (-1,-1);
        bool verifiedMenu=choices.Item1>=0 && choices.Item2>=0;
        Stack?[]? snapshot=null;
        bool stable=false;
        if(job.Phase==TourPhase.Inventory && bell && inv && !Visible("RetainerList") &&
            active!=null && id!=null && id==job.Current?.Key && RetainerInventoryOwner(manager,id,job.Current.Name))
        {
            snapshot=Read(RetainerPages,175);
            bool valid=snapshot!=null && RetainerInventoryOwner(manager,id,job.Current.Name) &&
                snapshot.Count(s=>s!=null)==active->ItemCount;
            stable=stableInventory.Accept(id,valid?snapshot:null,displayOrders.GetValueOrDefault(id));
            nextTour=now+450;
        }
        else stableInventory.Clear();
        if(run is {Executing:true} executing && job.Phase==TourPhase.Inventory)
        {
            if(executing.Pending!=null || executing.Index!=0 || stable)
            {
                if(id==null || job.Current?.Key!=id || !inv || !bell || !RetainerInventoryOwner(manager,id,job.Current.Name))
                { EndTour("雇员库存不可用。");return; }
                if(snapshot==null){RecoverOrStop(executing,"雇员库存未加载完整。");return;}
                if(!TickBatch(executing,now,id,snapshot,stable))
                {
                    job.HoldInventory(now);nextTour=now+executing.PollMs;return;
                }
            }
        }
        var frame=new TourFrame(Visible("RetainerList"),bell,dialogueOwner,verifiedMenu || (job.Phase==TourPhase.List && menu!=null),
            talk!=null && menu==null,inv,stable);
        var action=job.Step(now,frame,rows);
        if(!job.Running && job.Phase!=TourPhase.Complete)
        {
            log.Warning($"CrossSort {job.Failure} List={list!=null}, rows={rows?.Count}, talk={talk!=null}, menu={menu!=null}, choices={choices}, inventory={inv}, loaded={snapshot?.Length}, used={snapshot?.Count(x=>x!=null)}, expected={(active!=null?(int)active->ItemCount:-1)}");
            EndTour(job.Failure);return;
        }
        if(action!=TourAction.None) log.Debug($"CrossSort {action} ({job.ReadCount}/{job.Queue.Count})");
        switch(action)
        {
            case TourAction.Choose:
                if(listing is {Confirmed:true} plan && (job.Current?.Key!=plan.Key || job.Current.Name!=plan.Name))
                {EndTour("雇员名单已变化，请重新选择。");return;}
                if(CurrentMetrics is {} selectedRun)selectedRun.Selections++;
                ChooseRow(list,job.Current!);break;
            case TourAction.Talk:
                AdvanceGreeting(talk);break;
            case TourAction.OpenInventory:
                if(listing is {Confirmed:true} offer)offer.EnterList(now);
                CurrentMetrics?.OpenRetainer(job.Current!.Key);
                SelectEntry(menu,choices.Item1);break;
            case TourAction.CloseInventory:
                var agent=AgentRetainer.Instance();
                if(agent==null || !agent->IsAgentActive()) {EndTour("无法确认道具管理窗口，读取已停止。");return;}
                staged[id!]=new(id!,job.Current!.Name,snapshot!,DateTime.Now);
                if(Moving)Remember(id!,job.Current.Name,snapshot!,staged[id!].Time);
                if(!readBird && run==null && pendingNote is {Refill:true,Check:not null} request &&
                   job.ReadCount==job.Queue.Count && TryRestockInPlace(job,request,now))return;
                if(!readBird && run is {Executing:false,Recovering:false} start &&
                   job.ReadCount==job.Queue.Count && start.Path.FirstRetainer==id)
                {
                    var pack=Read(Bag,140);
                    if(pack==null || !job.ContinueInPlace(now,start.NextRetainers()))
                    {EndTour("最后一次核对未能确认背包或雇员访问顺序，未移动物品。");return;}
                    BeginTransfers(pack,start,true);
                    return;
                }
                agent->Hide();break;
            case TourAction.Quit:
                SelectEntry(menu,choices.Item2);break;
            case TourAction.CloseList:
                SelectEntry(list,-1,false);break;
            case TourAction.Commit:
                if(listing is {Confirmed:true} batch){ContinueSaleWave(batch,now);return;}
                FinishRead();break;
        }
    }
}
