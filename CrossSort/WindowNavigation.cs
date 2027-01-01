using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Dalamud.Game.ClientState.Conditions;

namespace CrossSort;

public sealed partial class Plugin
{
    private InventoryGate? gate;
    private bool readBird;
    private StorageBirdWindow? standaloneBird;
    private StorageBirdWindow? SpaceBird=>spaceRequest is {Active:true} task?task:standaloneBird;
    private unsafe bool WatchSpaceBird(StorageBirdWindow task)
    {
        if(!task.OpenedBird)return true;
        var window=Ready("InventoryBuddy");
        return task.ObserveBird(window==null?0u:window->Id);
    }

    private void SwitchWindow(WindowTarget target)
    {
        StopBell();bellFault=false;nextTour=0;
        gate=new(target,character,run?.Zone ?? tour?.Territory ?? client.TerritoryType,Environment.TickCount64);
        log.Information("CrossSort "+gate.Status);
    }

    private unsafe void PollWindow(long now,InventoryGate transition)
    {
        if(now<nextTour)return;
        nextTour=now+250;
        if(transition.Owner!=player.ContentId || transition.Zone!=client.TerritoryType ||
            gui.GameUiHidden || client.IsGPosing || UnsafeWindow() ||
            condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut,
                ConditionFlag.InCombat,ConditionFlag.TradeOpen,ConditionFlag.Unconscious))
        {EndTour("切换仓库时角色、场景或操作窗口改变。");return;}
        var module=AgentModule.Instance();
        var agent=module==null?null:module->GetAgentByInternalId(AgentId.InventoryBuddy);
        if(agent==null){EndTour("无法取得陆行鸟鞍囊界面。");return;}
        bool visible=Visible("InventoryBuddy"), active=agent->IsAgentActive();
        bool canPrepare=tourWalkToBell && AutoBellWalk && !BellOpen() && !visible && !active &&
            !Visible("Request") && !Visible("JournalResult") && !sortDialog && objects.LocalPlayer!=null;
        bool blocked=BlockingReason(canPrepare)!="" || transition.Bell && bellSession.CoolingDown(now);
        if(!blocked && canPrepare && transition.CanPrepare(now) && WaitForBellMount(now))return;
        Stack?[]? slots=null;
        if(!transition.ClosingBird && !blocked && !BellOpen() && active && Ready("InventoryBuddy")!=null && !SorterBusy("bird"))
        {
            slots=ReadSaddle();
        }
        WindowAction action;
        try { action=transition.Step(now,BellOpen(),visible,active,blocked,slots); }
        catch(InvalidOperationException ex)
        {
            log.Warning($"CrossSort {ex.Message} visible={visible} active={active} blocked={blocked} bird={birdSlotsRead}/{birdCapacity} ordered={Ordered("bird")}");
            EndTour(ex.Message+(!transition.Bell && visible && slots==null?
                " "+BirdWaiting+"未覆盖原缓存，请在窗口加载完成后刷新库存。":""));return;
        }
        switch(action)
        {
            case WindowAction.CloseBird:
                if(SpaceBird is {} closing)
                {
                    var window=Ready("InventoryBuddy");
                    if(window==null || window->Id!=agent->GetAddonId() ||
                        !closing.ClaimBirdClose(window->Id,!blocked && window->NumBlockingAddons==0,
                            run?.Pending!=null || SorterBusy("bird") || CofferInventoryBusy()))
                    {EndTour("鸟包已变化或仍在使用，已停止腾空。");return;}
                }
                agent->Hide();return;
            case WindowAction.OpenBird:
                SpaceBird?.BeginBird();
                agent->Show();
                if(SpaceBird is {} shown)WatchSpaceBird(shown);
                if(CurrentMetrics is {} metrics)metrics.Birds++;
                return;
            case WindowAction.Wait:return;
        }
        gate=null;
        if(transition.ClosingBird)SpaceBird?.BirdClosed();
        if(transition.Bell){BeginBellTour();return;}
        if(transition.Target==WindowTarget.CloseStorageBird)
        {
            if(standaloneBird!=null)
            {
                standaloneBird=null;
                // Preview still owns the staged read. A completed transfer has already
                // verified its final inventory and cleared that read in EndTour.
                if(readBird && staged.ContainsKey("bird"))PublishTour();
                return;
            }
            if(spaceRequest is not {Active:true} task || Read(Bag,140) is not {} verified || !Ordered("bag"))
            {EndTour("关闭鸟包后无法复查背包。");return;}
            FinishSpace(task,verified);
            return;
        }
        if(slots==null){EndTour("未能核对鞍囊库存。");return;}
        if(transition.Target==WindowTarget.CheckBirdFirst)
        {
            if(run is not {Executing:false,Recovering:false} check || !readBird ||
               !check.Path.Before.TryGetValue("bird",out var expected) || !expected.SequenceEqual(slots))
            {EndTour("鸟包与预览不符，请重新读取。");return;}
            staged["bird"]=new("bird",Label("bird"),slots,DateTime.Now);
            readBird=false;
            SwitchWindow(WindowTarget.Retainers);
            return;
        }
        if(transition.Target==WindowTarget.ReadBird)
        {
            staged["bird"]=new("bird",Label("bird"),slots,DateTime.Now);
            if(run==null && standaloneBird is {OpenedBird:true})SwitchWindow(WindowTarget.CloseStorageBird);
            else PublishTour();
            return;
        }
        if(run is not {Executing:true,Done:false} job || job.Current.Key!="bird")
        {EndTour("鞍囊库存与本批计划不符。");return;}
        if(!job.Expected["bird"].SequenceEqual(slots))
        {RecoverOrStop(job,"鞍囊实际库存与计划不符。",job.VisitDrift);return;}
        job.Description="正在整理陆行鸟鞍囊";
    }

    private RetainerTour NoteTour(HashSet<string> checks,long now)
    {
        var targets=checks.Where(k=>k!="bird").ToHashSet();
        return new(now,character,client.TerritoryType,new(settings.Exclude),targets,
            finishAt:readBird?null:targets.FirstOrDefault());
    }

    private void BeginBellTour()
    {
        bellFault=false;nextTour=nextBellPoll=0;
        if(listing is {} sale)
        {
            var route=sale.Legs.Select(l=>l.Seller).ToList();
            tour=new(Environment.TickCount64,sale.Owner,client.TerritoryType,[],route.ToHashSet(),
                route.Count==0?null:route);
        }
        else if(run is {Executing:true} job)
        {
            var visits=job.NextRetainers();
            tour=new(Environment.TickCount64,job.Owner,job.Zone,[],visits.ToHashSet(),visits);
        }
        else if(run is {} preflight)
            tour=new(Environment.TickCount64,preflight.Owner,preflight.Zone,new(settings.Exclude),
                preflight.Path.Before.Keys.Where(k=>k is not ("bag" or "bird")).ToHashSet(),
                finishAt:readBird || preflight.Recovering?null:preflight.Path.FirstRetainer);
        else if(pendingNote?.Check is {} checks)tour=NoteTour(checks,Environment.TickCount64);
        // A normal refresh discovers newly hired and reactivated retainers.
        // Transfers and pickups above are still bound to the confirmed IDs.
        else tour=new(Environment.TickCount64,character,client.TerritoryType,new(settings.Exclude));
        if(!BellOpen() || Visible("RetainerList"))tour.WaitForInitialList(!BellOpen());
        StartBell(tourWalkToBell);
    }

    private void AdvanceVisit(TransferRun job)
    {
        tour=null;stableInventory.Clear();nextTour=0;
        if(job.Pending!=null){EndTour("上一批尚未确认，无法切换仓库。");return;}
        if(job.Done){CompleteTransfers(job,Read(Bag,140));return;}
        job.Description="准备整理"+Label(job.Current.Key);
        if(job.Current.Key is "bag" or ArmoryLayout.Key)return;
        if(job.UsingPreview && job.Visit==0 && job.Path.FirstRetainer!=null && Visible("RetainerList"))
        {BeginBellTour();return;}
        SwitchWindow(job.Current.Key=="bird"?WindowTarget.MoveBird:WindowTarget.Retainers);
    }
}
