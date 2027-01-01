using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace CrossSort;

public sealed partial class Plugin
{
    private StorageRequest? spaceRequest;
    private bool spaceWasOpen;

    private bool SpaceSafe(StorageRequest task,bool renew=false)=>
        IpcReady && task.Check(character,client.TerritoryType,Environment.TickCount64,renew) &&
        !demo && !settings.TransitOnly && deposits.Count==0 && delivered.Count==0 &&
        companyTask==null && loopTask==null && ipcRequest?.Active!=true &&
        !client.IsGPosing && !client.IsPvP && !gui.GameUiHidden &&
        !condition.Any(ConditionFlag.InCombat,ConditionFlag.BoundByDuty,ConditionFlag.BoundByDuty56,
            ConditionFlag.BoundByDuty95,ConditionFlag.Unconscious,ConditionFlag.TradeOpen);

    // Preview never changes the plugin's selected page, inventory mappings or
    // pending operation. Physical order is not sufficient for pinned stacks.
    private Stack?[]? ReadSpacePreview()
    {
        Span<int> lengths=stackalloc int[Bag.Length];
        var bag=ReadContents(Bag,140,lengths,out int loaded,out _);
        return bag==null?null:GameOrder(Bag[0],lengths[..loaded],140,out _)?.Apply(bag);
    }

    private Stack?[]? ReadSpaceBag(bool preview)=>StorageRequest.ReadStableBag(CofferInventoryBusy,
        ()=>Interlocked.Read(ref lastInventoryChange),()=>preview?ReadSpacePreview():Read(Bag,140));

    private string RequestSpace(string raw,bool preview)
    {
        if(!framework.IsInFrameworkUpdateThread || !IpcReady)return StorageRequest.Failed("角色未就绪。");
        var task=StorageRequest.Parse(raw,character);
        if(task==null || !preview && companyRequests.Contains(task.Id))
            return StorageRequest.Failed("腾空请求无效或已处理。");
        if(NewTaskBlocked || sortChoice.ReviewPending || error!="")
            return StorageRequest.Failed("请先完成其他库存操作。");
        if(settings.TransitOnly || deposits.Count!=0 || delivered.Count!=0)
            return StorageRequest.Failed("请先勾选背包并清除「本次入库」。");
        try
        {
            var bag=ReadSpaceBag(preview);
            if(bag==null || !preview && !Ordered("bag"))
                return StorageRequest.Failed("背包仍在变动或无法核实格位，请稍后重试。");
            task.Start(client.TerritoryType,Environment.TickCount64,bag.Count(x=>x==null));
            if(preview)
            {
                SpacePath(task,new("bag","背包",bag,DateTime.Now));
                return task.Preview();
            }
            if(!SpaceSafe(task))return StorageRequest.Failed("请在副本外、非战斗状态下腾空背包。");
            if(BellOpen() || Visible("InventoryBuddy") || UnsafeWindow() || BlockingReason()!="" || InventoryConflict()!="")
                return StorageRequest.Failed("请先结束其他交互，存入雇员时需靠近雇员铃。");
            companyRequests.Add(task.Id);
            spaceWasOpen=opened;
            spaceRequest=task;
            ContinueSpace(task,bag,false);
            return task.Status;
        }
        catch(Exception ex)
        {
            log.Warning(ex,"CrossSort 无法核对腾空计划。");
            if(spaceRequest==task && task.Active)EndTour("无法核实背包或仓库，已停止腾空。");
            return StorageRequest.Failed("无法核实背包或仓库，已停止腾空。");
        }
    }

    // A complete local merge needs no warehouse. Otherwise only a recent,
    // full read of the selected scope may be used. Disk caches are excluded.
    private Schedule? SpacePath(StorageRequest task,Store bag)
    {
        if(QuickStorage.LocalGoal(bag,settings,task.Goal) is {} local)return task.Validate([bag],local);
        List<Store> scope=[bag];
        var keys=roster.Keys.Where(Included).ToList();
        if(!settings.NoRetainers && !rosterVerified)return null;
        if(Included("bird"))keys.Add("bird");
        if(keys.Count>0)
        {
            if(requiresRead || previewRead is not {} read || read.Owner!=task.Owner ||
                read.Zone!=client.TerritoryType || !read.Keys.SetEquals(keys.Append("bag")) ||
                Environment.TickCount64-read.At>=PreviewRead.Minutes*60000)return null;
            foreach(var key in keys)
            {
                if(!stores.TryGetValue(key,out var store) || store.Cached || !Ordered(key))return null;
                scope.Add(store);
            }
        }
        return task.Validate(scope,CrossPlan(scope,quick:true,goal:task.Goal));
    }

    private void ContinueSpace(StorageRequest task,Stack?[] bag,bool scanned)
    {
        if(!SpaceSafe(task)){EndTour("角色、区域或腾空请求已失效。");return;}
        var path=SpacePath(task,new("bag","背包",bag,DateTime.Now));
        if(path==null)
        {
            if(scanned){EndTour("未能实读所选仓库，请核对整理范围。");return;}
            StartTour(false);
        }
        else if(path.Count==0)
        {
            FinishSpace(task,bag);
            return;
        }
        else
        {
            if(path.Before.Count>1)
            {
                Remember("bag","背包",bag);
                if(!CanUsePreview(path)){EndTour("仓库实读记录失效，请重新读取。");return;}
            }
            // No player-selected pickup, automatic recovery, travel or batch
            // optimization can widen a confirmed list of whole-stack moves.
            failedStep=null;
            run=new(path,task.Owner,client.TerritoryType)
            {
                Fast=false,AutoRecover=false,LocatePhysical=LocatePhysical,Metrics=RunMetrics.Tracking(JournalConfirmed)
            };
            StartTour(false);
        }
        if(!Running && task.Active)EndTour("腾空任务未能启动。");
    }

    private void FinishSpace(StorageRequest task,Stack?[] bag)
    {
        if(!SpaceSafe(task))task.Stop(false,"角色或请求已变化，请重新核对背包。");
        else if(task.OpenedBird)
        {
            // Do not release the caller to queue or replenish while the
            // saddlebag we opened for a read or deposit is still visible.
            SwitchWindow(WindowTarget.CloseStorageBird);
            return;
        }
        else if(ReadSpaceBag(true) is not {} verified || !verified.SequenceEqual(bag))
            task.Stop(false,"背包仍在变动或格位已变化，请重新核对。");
        else task.Finish(verified.Count(x=>x==null));
        RestoreSpaceWindow(task);
    }

    private void RestoreSpaceWindow(StorageRequest task)
    {
        if(!spaceWasOpen && task.Owner==character)opened=false;
    }

    // Cancellation can be the caller's last IPC call. Never queue a later
    // Hide, wait for a pending move, or resume execution to do cleanup.
    private unsafe void CancelSpaceBird(StorageRequest task)
    {
        if(!task.OpenedBird || !SpaceSafe(task) || run?.Pending!=null || InventoryConflict()!="")return;
        if(spaceRequest!=task || !Running || !SpaceSafe(task) || BellOpen() || UnsafeWindow() ||
            Visible("Request") || Visible("JournalResult") || BlockingReason()!="" || !ActionIdle())return;
        var module=AgentModule.Instance();
        var agent=module==null?null:module->GetAgentByInternalId(AgentId.InventoryBuddy);
        var window=Ready("InventoryBuddy");
        if(agent==null || window==null || !agent->IsAgentActive() || agent->GetAddonId()!=window->Id ||
            !task.ClaimBirdClose(window->Id,window->NumBlockingAddons==0,
                CofferInventoryBusy() || SorterBusy("bird")))return;
        agent->Hide();
        if(!Visible("InventoryBuddy") && !agent->IsAgentActive())task.BirdClosed();
    }

    private string PollSpace(string id,bool cancel)
    {
        if(!framework.IsInFrameworkUpdateThread || spaceRequest is not {} task || task.Id!=id)
            return StorageRequest.Failed("腾空请求编号无效。");
        if(task.Active)
        {
            if(cancel)
            {
                try { CancelSpaceBird(task); }
                catch(Exception ex){log.Warning(ex,"CrossSort 取消腾空时无法安全关闭鸟包。");}
                if(spaceRequest==task && task.Active)
                {
                    const string reason="腾空任务已取消。";
                    task.Stop(true,reason);
                    EndTour(reason+task.BirdHint);
                    RestoreSpaceWindow(task);
                    if(task.OpenedBird)log.Warning("CrossSort "+task.BirdHint);
                }
            }
            else if(!Running || !SpaceSafe(task,true))EndTour("腾空已停止，角色、区域或轮询状态发生变化。");
        }
        return IpcReady && task.Owner==character?task.Status:StorageRequest.Failed("角色已改变。"+task.BirdHint);
    }
}
