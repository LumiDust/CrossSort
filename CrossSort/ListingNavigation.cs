using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace CrossSort;

public sealed partial class Plugin
{
    // A count-only read relinquishes the list before selecting any retainer.
    private void ReadSaleSpace(Listing sale)
    {
        if(sale.Confirmed || sale.Checking || SaleBlock(sale)!="")return;
        sale.Checking=true;sale.Consent=false;sale.Message="等候雇员名单";
        Open();StopBell();tourWalkToBell=true;
        BeginBellTour();
    }

    private bool CheckSaleRoster(Listing sale,List<RetainerRow> rows)
    {
        var rosterNow=SaleRetainers().ToDictionary(x=>x.Key);
        if(!RetainerRoster.Valid(rows) || rows.Count!=rosterNow.Count ||
           rows.Any(r=>rosterNow.GetValueOrDefault(r.Key)?.Name!=r.Name))
        {EndTour("无法核对雇员名单。");return false;}
        if(sale.Checking)
        {
            sale.Checking=false;sale.Next=0;sale.Message="已读取出售栏，请核对分配。";
            tour=null;StopBell();nextTour=0;
            return false;
        }
        if(!sale.Confirmed){EndTour("缺少上架确认。");return false;}
        foreach(var s in sale.Sellers)
        {
            int n=sale.Left.GetValueOrDefault(s.Key);
            if(n<=0 && !sale.Queue.Any(r=>!r.Sold && !r.InBag && r.Store==s.Key))continue;
            if(!rosterNow.TryGetValue(s.Key,out var actual) || s.Name!=actual.Name ||
                actual.Occupied is <0 or >MarketListing.Capacity || n>MarketListing.Capacity-actual.Occupied)
            {EndTour($"{s.Name} 的状态或剩余出售栏发生变化，请重新核对。");return false;}
        }
        return true;
    }

    private void StartSaleWave(Listing sale,long now)
    {
        sale.Legs=[];
        if(sale.Plan.Waves[sale.Wave].Pickups.Length==0){ContinueSaleAfterBird(sale);return;}
        sale.BeforeBird=true;
        if(BellOpen())BeginBellTour(); // empty itinerary exits an already open list
        else WaitToOpenSaleBird(sale,now);
    }

    private void ContinueSaleWave(Listing sale,long now)
    {
        tour=null;StopBell();stableInventory.Clear();
        if(sale.BeforeBird){WaitToOpenSaleBird(sale,now);return;}
        if(++sale.Wave>=sale.Plan.Waves.Length){EndTour("上架路线提前结束，请核对剩余物品。");return;}
        StartSaleWave(sale,now);
    }

    private static void WaitToOpenSaleBird(Listing sale,long now)
    {
        sale.Next=now+900;sale.Deadline=now+15000;
        sale.Message="等待交互结束，准备从鸟包取件";
    }

    private void WaitSaleBird(Listing sale,long now)
    {
        if(!SaleOwnerValid(sale) || !IpcReady || now>=sale.Deadline || gui.GameUiHidden ||
            !ListingPricingReady(sale) || UnsafeWindow())
        {EndTour("无法安全切换到鸟包，已停止。");return;}
        if(now<sale.Next || BellOpen() || CofferInventoryBusy() || !ActionIdle())return;
        sale.BeforeBird=false;
        BeginSaleBird(sale,now);
    }

    private void ContinueSaleAfterBird(Listing sale)
    {
        var wave=sale.Plan.Waves[sale.Wave];
        sale.Legs=wave.Route(sale.Sources);
        sale.SelectLeg(0);
        sale.Message="等待雇员名单稳定";
        BeginBellTour();
    }

    private static void ClosingSaleLeg(Listing sale,long now)
    {
        sale.Closing=true;sale.Next=now+450;sale.Deadline=now+15000;
        sale.Message="等待返回雇员菜单";
    }

    private void WaitSaleClose(Listing sale,long now)
    {
        if(Visible("RetainerSell") || Visible("SelectYesno") || Visible("InputNumeric") ||
            Visible("Trade") || Visible("RetainerList") || !BellOpen())
        {EndTour("出售交互发生变化，已停止切换。");return;}
        if(Visible("RetainerSellList") || Visible("InventoryRetainer") || Visible("InventoryRetainerLarge"))return;
        if(tour==null || !tour.CompleteSaleVisit(now))
        {EndTour("未能核对上架步骤。");return;}
        stableInventory.Clear();
        if(sale.LegIndex+1<sale.Legs.Length)sale.SelectLeg(sale.LegIndex+1);
        else sale.Closing=false;
    }

    // Only the excess from a full seller enters the backpack. As with bird
    // pickups the source and destination must both acknowledge each move.
    private unsafe void PollSaleWithdrawal(Listing sale,RetainerManager* manager,bool bell,long now)
    {
        if(!bell || gui.GameUiHidden || UnsafeWindow() || Visible("RetainerList") ||
            Visible("InventoryBuddy"))
        {EndTour("雇员取件环境发生变化，已停止。");return;}
        sale.Message="等待原雇员库存稳定";
        var agent=AgentRetainer.Instance();
        var window=Ready("InventoryRetainer");
        if(window==null)window=Ready("InventoryRetainerLarge");
        if(window==null || agent==null || !agent->IsAgentActive() || window->NumBlockingAddons!=0 ||
            !RetainerInventoryOwner(manager,sale.Key,sale.Name) || CofferInventoryBusy() ||
            Visible("Talk") || Visible("SelectString") || SorterBusy(sale.Key) ||
            now-Interlocked.Read(ref lastInventoryChange)<450)return;
        var live=Read(RetainerPages,175);
        if(live==null || !Ordered(sale.Key) || live.Count(x=>x!=null)!=manager->GetActiveRetainer()->ItemCount ||
           !stableInventory.Accept(sale.Key,live,displayOrders[sale.Key]) ||
           Read(Bag,140) is not {} bag || !Ordered("bag"))return;
        var pickup=sale.Withdrawal??=new();
        if(TickSalePickup(sale,pickup,sale.Key,sale.Leg.Indices,live,bag,now,ref sale.Next,ref sale.Deadline))
        {
            ClosingSaleLeg(sale,now);
            agent->Hide();
        }
        sale.Position=pickup.Job!.Index;
    }
}
