using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace CrossSort;

public sealed partial class Plugin
{
    // A sale owns its own window and receipts. It must never enter the sort
    // recovery path, which can change the destinations of remaining moves.
    private sealed class SaleBirdRun(uint zone,ulong owner,int[] picks,long now)
    {
        internal readonly uint Zone=zone;
        internal readonly int[] Picks=picks;
        internal readonly StorageBirdWindow Window=new();
        internal InventoryGate? Gate=new(WindowTarget.MoveBird,owner,zone,now);
        internal readonly SalePickup Pickup=new();
        internal long Next,Deadline=now+15000;
    }
    private SaleBirdRun? saleBird;

    private HashSet<int> ReservedSaleCells()=>settings.Rules.Values.Where(r=>r.Pin>=0)
        .Select(r=>r.Pin).Concat(deposits.Keys).ToHashSet();
    private int[] SaleFreeSlots(Stack?[] bag)
    {
        var pins=ReservedSaleCells();
        return Enumerable.Range(0,bag.Length).Where(i=>bag[i]==null && !pins.Contains(i)).ToArray();
    }
    private int SaleBagRoom(Stack?[] bag)=>SaleFreeSlots(bag).Length;

    private void BeginSaleBird(Listing sale,long now)
    {
        if(saleBird!=null || listing!=sale || !sale.Confirmed || !SaleOwnerValid(sale) ||
            BellOpen() || Visible("InventoryBuddy"))
            throw new InvalidOperationException("请先结束雇员铃或鸟包交互。");
        var picks=sale.Plan!.Waves[sale.Wave].Pickups;
        if(picks.Length==0){ContinueSaleAfterBird(sale);return;}
        saleBird=new(client.TerritoryType,sale.Owner,picks,now);
        sale.Message="等待打开鸟包，核对待上架物品";
    }

    private void CheckSalePickup(Offer row,string key,Stack?[] live,Stack?[] bag)
    {
        var pick=row.Pick;
        if((row.InBag?"bag":row.Store)!=key || pick.Partial || !pick.ValidAmount ||
            (uint)pick.Slot>=live.Length || !pick.Matches(live[pick.Slot]))
            throw new InvalidOperationException($"上架取件 · {Name(pick.Item.Id)} 格位、品质、数量或保护状态已变。");
        string issue=ValidateListingSource(row,key,live,bag);
        if(issue!="")throw new InvalidOperationException(Name(pick.Item.Id)+" · "+issue);
        if(row.Pick.Physical!=displayOrders[key].PhysicalAt(pick.Slot))
            throw new InvalidOperationException("待上架物品的实际位置已变。");
    }

    private TransferRun PlanSaleWithdrawal(Listing sale,string key,int[] indices,Stack?[] live,Stack?[] bag)
    {
        if(key=="bag" || indices.Length==0 || !SaleOwnerValid(sale) || !Ordered(key) || !Ordered("bag"))
            throw new InvalidOperationException("上架取件的来源或格位尚未就绪。");
        var free=SaleFreeSlots(bag);
        if(free.Length<indices.Length)
            throw new InvalidOperationException($"{Label(key)}取件需要 {indices.Length} 格，背包可用 {free.Length} 格。");
        Remember(key,Label(key),live);
        Remember("bag","背包",bag);
        var before=new Dictionary<string,Stack?[]>{{key,live},{"bag",bag}};
        var goal=Schedule.Copy(before);
        var moves=new List<Transfer>();
        foreach(int i in indices)
        {
            var row=sale.Queue[i];
            CheckSalePickup(row,key,live,bag);
            int slot=row.Pick.Slot;
            var step=new Transfer(new(key,slot),new("bag",free[moves.Count]),live[slot]!,null);
            step.Apply(goal);
            moves.Add(step);
        }
        var path=new Schedule(before,goal,[new(key,moves)],free.Length-moves.Count);
        return TransferRun.GearPickup(path,sale.Owner,client.TerritoryType,LocatePhysical,JournalConfirmed);
    }

    private unsafe void PollSaleBird(Listing sale,long now)
    {
        if(saleBird is not {} state || listing!=sale || !sale.Confirmed || !SaleOwnerValid(sale) ||
            state.Zone!=client.TerritoryType || gui.GameUiHidden || client.IsGPosing || client.IsPvP ||
            BellOpen() || UnsafeWindow() || Visible("Request") || Visible("JournalResult") ||
            condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut,
                ConditionFlag.InCombat,ConditionFlag.TradeOpen,ConditionFlag.Unconscious))
            throw new InvalidOperationException("鸟包取件时角色、场景或操作窗口改变。");
        if(now>=state.Deadline)
            throw new InvalidOperationException(sale.Message+"超时，请检查背包和鸟包，未核实的取件不会重试。");
        if(now<state.Next)return;
        state.Next=now+200;
        string conflict=InventoryConflict(false);
        if(conflict!="")throw new InvalidOperationException(conflict);
        if(!ListingPricingReady(sale))throw new InvalidOperationException("DR 改价模块不可用，已停止鸟包取件。");
        var module=AgentModule.Instance();
        var agent=module==null?null:module->GetAgentByInternalId(AgentId.InventoryBuddy);
        if(agent==null || !WatchSpaceBird(state.Window))
            throw new InvalidOperationException("鸟包窗口已关闭或被替换。");
        bool visible=Visible("InventoryBuddy"),active=agent->IsAgentActive();
        if(!state.Window.OpenedBird && (visible || active))
            throw new InvalidOperationException("鸟包正在由其他操作使用。");
        var window=Ready("InventoryBuddy");
        bool canPrepare=!visible && !active && !state.Window.OpenedBird && AutoBellWalk && objects.LocalPlayer!=null;
        if(BlockingReason(canPrepare)!="" || CofferInventoryBusy() || now-Interlocked.Read(ref lastInventoryChange)<400)
        {state.Pickup.Seen=false;return;}
        if(canPrepare && WaitForBellMount(now)){sale.Message=mountStatus;return;}
        if(!ActionIdle())return;
        bool ready=visible && active && window!=null && window->Id==agent->GetAddonId() &&
            window->NumBlockingAddons==0 && !SorterBusy("bird");
        var bird=ready && state.Gate?.ClosingBird!=true?ReadSaddle():null;
        if(state.Gate is {} transition)
        {
            if(transition.ClosingBird && (visible || active) && !ready)return;
            switch(transition.Step(now,false,visible,active,false,bird))
            {
                case WindowAction.Wait:return;
                case WindowAction.OpenBird:
                    state.Window.BeginBird();
                    sale.Message="等待鸟包库存加载";
                    agent->Show();
                    WatchSpaceBird(state.Window);
                    return;
                case WindowAction.CloseBird:
                    if(window==null || !state.Window.ClaimBirdClose(window->Id,ready,state.Pickup.Job?.Pending!=null))
                        throw new InvalidOperationException("鸟包仍有其他操作，未自动关闭。");
                    agent->Hide();
                    return;
            }
            if(transition.ClosingBird)
            {
                if(bellSession.CoolingDown(now))return;
                if(Read(Bag,140) is not {} final || !Ordered("bag"))return;
                if(!state.Pickup.Job!.Expected["bag"].SequenceEqual(final) ||
                    !MarketListing.SameOccupied(state.Pickup.BagOrder!,displayOrders["bag"],final))
                    throw new InvalidOperationException("关闭鸟包后背包位置或数量已变，已停止上架。");
                foreach(int i in state.Picks)CheckSalePickup(sale.Queue[i],"bag",final,final);
                state.Window.BirdClosed();
                saleBird=null;
                ContinueSaleAfterBird(sale);
                return;
            }
            state.Gate=null;
            state.Deadline=now+15000;
        }
        if(bird==null || Read(Bag,140) is not {} bag || !Ordered("bag")){state.Pickup.Seen=false;return;}
        if(TickSalePickup(sale,state.Pickup,"bird",state.Picks,bird,bag,now,ref state.Next,ref state.Deadline))
        {
            state.Gate=new(WindowTarget.CloseStorageBird,sale.Owner,state.Zone,now);
            sale.Message="关闭鸟包，复查待上架物品";
        }
    }

    private sealed class SalePickup
    {
        internal TransferRun? Job;
        internal DisplayOrder? BagOrder,SourceOrder;
        internal bool Seen;
    }

    private unsafe bool TickSalePickup(Listing sale,SalePickup state,string key,int[] indices,
        Stack?[] live,Stack?[] bag,long now,ref long next,ref long deadline)
    {
        var from=displayOrders[key];
        var into=displayOrders["bag"];
        if(state.Job==null)
        {
            state.SourceOrder=from;state.BagOrder=into;
            state.Job=PlanSaleWithdrawal(sale,key,indices,live,bag);
        }
        var job=state.Job;
        if(!MarketListing.SameOccupied(state.SourceOrder!,from,job.Expected[key]))
            throw new InvalidOperationException("来源物品的实际格位已改变。");
        var row=sale.Queue[indices[job.Index]];
        if(job.Pending!=null)
        {
            sale.Message=$"等待 {Label(key)} 取件回执 · {job.Index+1}/{indices.Length}";
            if(!MarketListing.BindLanding(job,state.BagOrder!,into,bag,live,ReservedSaleCells()))
            {state.Seen=false;return false;}
            state.BagOrder=into;
            if(!state.Seen){state.Seen=true;return false;}
            if(!job.Acknowledged(bag,live,now))return false;
            int at=job.Pending.To.Slot;
            job.Confirm(now);
            row.Pick=Snapshot(at,bag[at]!);
            row.InBag=true;
            Remember(key,Label(key),live);Remember("bag","背包",bag);
            CheckSalePickup(row,"bag",bag,bag);
            state.Seen=false;deadline=now+15000;next=now+500;
            sale.Message=$"{Label(key)}取件已核对 {job.Index}/{indices.Length}";
            return job.Index==indices.Length;
        }
        var move=job.Current.Moves[job.Index];
        if(!MarketListing.SameOccupied(state.BagOrder!,into,bag) || !job.Match(bag,live) ||
            !SaleFreeSlots(bag).Contains(move.To.Slot) || move.From.Slot!=row.Pick.Slot)
            throw new InvalidOperationException("来源或背包与本批取件计划不符。");
        if(!move.RowsReady(NativeRow))return false;
        CheckSalePickup(row,key,live,bag);
        var manager=InventoryManager.Instance();
        if(manager==null || NeedsUniqueCheck(move) && Owned(manager,move.Item.Id))
            throw new InvalidOperationException("无法核对库存，或已持有该唯一物品。");
        var pair=ResolvePair(move);
        state.BagOrder=into;state.SourceOrder=from;
        sale.Message=$"正在核对 {Label(key)} 取件 {job.Index+1}/{indices.Length} · {Name(move.Item.Id)}";
        job.Sent(move,now,IssueMove(pair),pair);
        next=now+400;deadline=now+9000;
        return false;
    }
}
