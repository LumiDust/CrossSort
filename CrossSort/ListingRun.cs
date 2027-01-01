using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed class Offer(string store,DepositPick pick)
    {
        internal readonly string Store=store;
        internal readonly int OriginalSlot=pick.Slot;
        internal DepositPick Pick=pick;
        internal bool InBag=store=="bag";
        internal bool Include,Sold;
        internal string Issue="";
        internal (ulong Crafter,ushort Condition)? Identity;
    }

    private sealed class Listing(ulong owner,uint world,Offer[] rows,bool returnClosed)
    {
        internal readonly ulong Owner=owner;
        internal readonly uint World=world;
        internal readonly Offer[] Rows=rows;
        internal readonly bool ReturnClosed=returnClosed;
        internal string Key="",Name="",Message="";
        internal bool Confirmed,Consent;
        internal bool? Dr;
        internal long Next,Deadline,DialogClosed;
        internal int Index,Wave,LegIndex,Position,Room;
        internal bool Checking,BeforeBird,Closing;
        internal string Preferred="";
        internal SaleSeller[] Sellers=[];
        internal ListingPlan Plan=new([],"");
        internal SaleSource[] Sources=[];
        internal readonly Dictionary<string,int> Left=[];
        internal SaleLeg[] Legs=[];
        internal SaleLeg Leg=>Legs[LegIndex];
        internal SalePickup? Withdrawal;
        internal InventoryType ActiveType;
        internal ushort ActiveSlot;
        internal void SelectLeg(int index)
        {
            LegIndex=index;Position=0;ListId=0;Withdrawal=null;Closing=false;
            Key=Leg.Seller;Name=Sellers.Single(s=>s.Key==Key).Name;
        }
        internal Offer[] Queue=[];
        internal ListingReceipt? Receipt;
        internal Offer Current=>Queue[Leg.Indices[Position]];
        internal SaleStack[]? Observed;
        internal bool SawDialog;
        internal uint ListId;
        internal void EnterList(long now)
        {
            Next=now+700;Deadline=now+15000;SawDialog=false;DialogClosed=0;
            Receipt=null;Observed=null;Message="等待雇员出售清单";
        }
    }

    private Listing? listing;
    private bool SaleOwnerValid(Listing sale)=>!demo && character!=0 && sale.Owner==character &&
        client.IsLoggedIn && player.ContentId==character && sale.World!=0 &&
        player.CurrentWorld.RowId==sale.World && player.HomeWorld.RowId==sale.World;

    private Offer SnapshotOffer(string key,int slot,Stack item)
    {
        var live=InventoryView.Find(key,true);
        var physical=live!=null && (uint)slot<live.Slots.Length && displayOrders.TryGetValue(key,out var order)
            && !live.Cached && live.Slots[slot]==item ? order.PhysicalAt(slot) : new SourceSlot(-1,-1);
        return new(key,new(slot,physical,item));
    }

    private void ListNativeSlot(string key,SourceSlot source,uint id,bool high,int count)
    {
        var slots=key switch {"bag"=>Read(Bag,140),"bird"=>ReadSaddle(),_=>Read(RetainerPages,175)};
        if(slots!=null && displayOrders.TryGetValue(key,out var map) &&
            map.DisplayAt(source) is int slot && (uint)slot<slots.Length && slots[slot] is {} x &&
            x.Id==id && x.Hq==high && x.Count==count)
        {
            // Only this stack has been checked. PollManual owns publication
            // of a complete, stable snapshot while the native UI is open.
            OpenListing([new(key,new(slot,source,x))],slots);
        }
        else toasts.ShowNormal("市场上架 · 库存已变化，请重新选择。");
    }

    private void OpenListing(IEnumerable<Offer> selection,Stack?[]? nativeSlots=null)
    {
        void Warn(string reason)=>toasts.ShowNormal("市场上架 · "+reason);
        if(!IpcReady || NewTaskBlocked || error!="" || editRequested || editingDeposits.Length>0)
        {Warn("请先结束当前任务。");return;}
        if(player.CurrentWorld.RowId!=player.HomeWorld.RowId){Warn("请先返回原始服务器。");return;}
        var rows=selection.Select(r=>new Offer(r.Store,r.Pick)).ToArray();
        if(rows.Length==0 || rows.DistinctBy(x=>(x.Store,x.OriginalSlot)).Count()!=rows.Length)
        {Warn("请选择不同的物品格位。");return;}
        if(CofferInventoryBusy() || Read(Bag,140) is not {} bag || !Ordered("bag"))
        {Warn("背包正在变化，请稍后重试。");return;}
        var supplies=SaleReservations(bag);
        foreach(var row in rows)
        {
            row.Issue=nativeSlots!=null && row.Store!="bag"
                ?ValidateListingSource(row,row.Store,nativeSlots,bag,supplies)
                :ReviewSource(row,bag,supplies);
            row.Include=row.Issue=="";
        }
        listing=new(character,player.CurrentWorld.RowId,rows,!opened)
            {Dr=DrPricing(),Room=SaleBagRoom(bag)};
        collapseSlot=-1;dragging=0;dropItems=[];
    }

    private string ReviewSource(Offer row,Stack?[] bag,SupplyTree supplies)
    {
        if(row.Store=="bag")return ValidateListingSource(row,"bag",bag,bag,supplies);
        if(row.Store==ArmoryLayout.Key)return "兵装库不参与上架";
        // Native selections already have a physical slot and identity.
        // Recheck both at dispatch, never replace them with a disk snapshot.
        if(row.Identity!=null)return CheckSaleRules(row,supplies);
        var live=InventoryView.Find(row.Store)?.Slots;
        if(live==null || (uint)row.Pick.Slot>=live.Length || !row.Pick.Matches(live[row.Pick.Slot]))
            return "库存变化或已锁定，请刷新";
        return CheckSaleRules(row,supplies);
    }

    private SupplyTree SaleReservations(Stack?[] bag,Store? source=null)=>settings.Targets.Count==0?new():
        MarketListing.Reservations(settings,bag,source,Included,Recipes);

    private string CheckSaleRules(Offer row,SupplyTree supplies)
    {
        var pick=row.Pick;
        uint id=pick.Item.Id;
        if(id<=19 || !Marketable(id))
            return "不可交易";
        if(supplies.Error!="")return "无法核对备料 · "+supplies.Error;
        if(pick.Item.Locked || MarketListing.Reserved(settings,id,supplies,sessionLocks))return "保护、常用、清单或备料";
        if(row.InBag && deposits.ContainsKey(pick.Slot))return "已标记本次存入";
        return "";
    }

    private unsafe string ValidateListingSource(Offer row,string key,Stack?[] live,Stack?[] bag,SupplyTree? supplies=null)
    {
        string reason=CheckSaleRules(row,supplies??SaleReservations(bag,key=="bag"?null:new Store(key,Label(key),live,DateTime.Now)));
        if(reason!="")return reason;
        var pick=row.Pick;
        uint id=pick.Item.Id;
        if(data.GetExcelSheet<Item>().GetRowOrDefault(id) is not {} item)return "无法识别物品";
        if(key!=(row.InBag?"bag":row.Store) || !displayOrders.TryGetValue(key,out var order) ||
           (uint)pick.Slot>=live.Length || !pick.Matches(live[pick.Slot]))return "格位、品质或数量已变化";
        // Cached remote snapshots have no durable physical mapping. Bind only
        // after reading this exact displayed stack in the verified inventory.
        if(pick.Physical==new SourceSlot(-1,-1) && key!="bag")
            row.Pick=pick=pick with{Physical=order.PhysicalAt(pick.Slot)};
        if(!MarketListing.Matches(pick,order,live))return "实际格位已变化";
        var (type,slot)=Resolve(new(key,pick.Slot),pick.Item);
        var manager=InventoryManager.Instance();
        var page=manager==null?null:manager->GetInventoryContainer(type);
        if(page==null || !page->IsLoaded || slot>=page->Size)return "源仓库尚未就绪";
        var p=page->GetInventorySlot(slot);
        if(p==null || p->IsSymbolic || p->GetBaseItemId()!=id || p->Quantity!=pick.Item.Count ||
           p->IsHighQuality()!=pick.Item.Hq || (p->Flags & ~InventoryItem.ItemFlags.HighQuality)!=0 ||
           p->SpiritbondOrCollectability!=0)return "已绑定、收藏品或特殊标记";
        if(item.EquipSlotCategory.RowId!=0)
        {
            var sets=RaptureGearsetModule.Instance();
            try
            {
                if(ArmoryLayout.Registered(id,RegisteredGear()))return "已登记套装";
            }
            catch(InvalidOperationException){return "无法核对当前角色套装";}
            if(sets==null || sets->IsItemRegisteredToGearset(p) || p->GetMateriaCount()!=0 ||
               p->GetGlamourId()!=0 || p->GetStain(0)!=0 || p->GetStain(1)!=0 || p->Condition<30000)
                return "套装、镶嵌、投影、染色或耐久不足";
        }
        if(row.Identity is {} old && old!=(p->CrafterContentId,p->Condition))return "原物品已变化";
        row.Identity=(p->CrafterContentId,p->Condition);
        return "";
    }

    private static unsafe SaleSeller[] SaleRetainers()
    {
        var manager=RetainerManager.Instance();
        if(ReadRoster(manager) is not {} live)return [];
        var result=new List<SaleSeller>();
        foreach(var (id,name) in live)
            foreach(ref readonly var r in manager->Retainers)
                if(r.Available && r.RetainerId.ToString()==id)
                {result.Add(new(id,name,r.MarketItemCount));break;}
        return result.Count==live.Count?result.ToArray():[];
    }

    private string SaleBlock(Listing sale)
    {
        if(!SaleOwnerValid(sale) || !IpcReady || client.IsGPosing || client.IsPvP || gui.GameUiHidden)
            return "当前角色或地图无法操作。";
        if(BellOpen() && !Visible("RetainerList"))return "请先返回雇员名单。";
        if(!BellOpen() && bellSession.CoolingDown(Environment.TickCount64))return "等待雇员铃交互冷却。";
        if(UnsafeWindow() || Visible("InventoryBuddy") || Visible("Talk") || Visible("SelectString"))
            return "请先关闭鸟包或其他操作窗口。";
        if(CofferInventoryBusy())return "正在等待背包稳定。";
        if(condition.Any(ConditionFlag.InCombat,ConditionFlag.Unconscious,ConditionFlag.TradeOpen))return "当前角色忙碌。";
        return InventoryConflict(false);
    }

    private string ListingBlock(Listing sale)
    {
        if(sale.Dr!=true)return PricingBlock(sale.Dr);
        if(sale.Plan.Error!="")return sale.Plan.Error;
        return SaleBlock(sale);
    }

    private void BeginListing(Listing sale)
    {
        if(!sale.Consent || sale.Confirmed || listing!=sale || sale.Checking)return;
        sale.Message=ListingBlock(sale);
        if(sale.Message!="")return;
        sale.Consent=false;
        if(!ListingPricingReady(sale) || !sale.Sellers.SequenceEqual(SaleRetainers()) ||
            !sale.Queue.SequenceEqual(sale.Rows.Where(x=>x.Include && x.Issue=="")))
        {sale.Message="DR 状态、所选物品或雇员信息有变，请重新核对。";return;}
        if(Read(Bag,140) is not {} bag || !Ordered("bag")){sale.Message="无法读取背包。";return;}
        if(sale.Room!=SaleBagRoom(bag))
        {sale.Room=SaleBagRoom(bag);sale.Message="背包空位变化，已重新分批。";return;}
        var supplies=SaleReservations(bag);
        foreach(var row in sale.Queue)
        {
            string issue=ReviewSource(row,bag,supplies);
            if(issue=="")continue;
            row.Issue=issue;row.Include=false;
            sale.Message="物品或保护状态有变，请重新核对。";return;
        }
        foreach(var v in sale.Plan.Waves.SelectMany(w=>w.Visits))
            sale.Left[v.Seller]=sale.Left.GetValueOrDefault(v.Seller)+v.Indices.Length;
        sale.Confirmed=true;sale.Message="等待雇员名单稳定";
        Open();StopBell();ClearSuggestion();manual.Clear();previewRead=null;
        tourWalkToBell=true;
        StartSaleWave(sale,Environment.TickCount64);
    }

    private void FinishListing(string reason)
    {
        if(listing is not {} sale)return;
        bool inTransit=saleBird?.Pickup.Job?.Pending!=null || sale.Withdrawal?.Job?.Pending!=null;
        listing=null;saleBird=null;
        if(!sale.Confirmed)
        {
            if(sale.ReturnClosed)opened=false;
            if(reason!="")toasts.ShowNormal("市场上架 · "+reason);
            return;
        }
        bool uncertain=sale.Receipt!=null;
        string result=$"市场上架 · 已核对 {sale.Index}/{sale.Queue.Length} 笔";
        if(reason!="")result+=" · "+reason;
        if(uncertain)result+=" 请检查游戏出售窗口和挂单，未核实项不会重试。";
        if(reason!="" && (inTransit || sale.Queue.Any(x=>x.Store!="bag" && x.InBag && !x.Sold)))
            result+=" 中转物品请核对背包，不会自动撤回。";
        log.Information("CrossSort "+result);
        toasts.ShowNormal(result);
        if(sale.ReturnClosed)opened=false;
        // PollManual pauses during a tour. Schedule a fresh, stable read even
        // when the native dialog closed before the last inventory event.
        journalBag.Clear();trackBag=true;bagStorageChange|=sale.Index>0 || uncertain;bagDue=Environment.TickCount64+800;
        nextRead=0;dirty=true;previewRead=null;
        bagSelection.Clear();selected.Clear();focus=0;focusSlot=-1;markedOffers.Clear();saleCells.Clear();
    }

    private static unsafe SaleStack[]? ReadOffers(InventoryManager* inventory)
    {
        var market=inventory==null?null:inventory->GetInventoryContainer(InventoryType.RetainerMarket);
        if(market==null || !market->IsLoaded || market->Size!=MarketListing.Capacity)return null;
        var offers=new List<SaleStack>();
        for(int i=0;i<market->Size;i++)
        {
            var item=market->GetInventorySlot(i);
            if(item==null || item->IsSymbolic)return null;
            if(item->ItemId==0)continue;
            if(item->Quantity<=0)return null;
            offers.Add(new(item->GetBaseItemId(),item->IsHighQuality(),item->Quantity));
        }
        return offers.ToArray();
    }

    // PollTour owns the bell, greeting, exact menu match and timeouts up to
    // this point. Observe DR's submission only. Never retry an opened offer.
    private unsafe void PollListing(Listing sale,RetainerManager* manager,bool bell,long now)
    {
        if(now>=sale.Deadline){EndTour(sale.Message+"超时。");return;}
        if(now<sale.Next)return;
        if(sale.Closing){WaitSaleClose(sale,now);return;}
        if(sale.Leg.Withdraw){PollSaleWithdrawal(sale,manager,bell,now);return;}
        if(!bell || gui.GameUiHidden || Visible("RetainerList") ||
           !sale.Leg.Own && (Visible("InventoryRetainer") || Visible("InventoryRetainerLarge")) || Visible("Trade") || Visible("Shop") || Visible("InventoryBuddy"))
        {EndTour("已退出出售界面或出现其他操作。");return;}
        var agent=AgentRetainer.Instance();
        var type=sale.ActiveType;
        ushort slot=sale.ActiveSlot;
        // DR may hide the list during comparison. Never interact with its
        // dialog, including when automated pricing does not respond.
        if(Visible("RetainerSell"))
        {
            if(sale.Receipt==null || sale.DialogClosed!=0){EndTour("已有其他出售窗口。");return;}
            if(sale.Dr!=true){EndTour("DR 改价模块不可用，已停止后续上架。");return;}
            var dialog=Ready("RetainerSell");
            if(dialog==null){sale.Message="等待出售窗口就绪";return;}
            if(agent==null || agent->RetainerSellAddonId!=dialog->Id || agent->SellItemInventoryType!=type ||
               agent->SellItemInventorySlot!=slot || !RetainerInventoryOwner(manager,sale.Key,sale.Name))
            {EndTour("原生出售窗口的物品与选中格位不符。");return;}
            if(!sale.SawDialog)sale.Deadline=now+30000;
            sale.SawDialog=true;
            sale.Message="等待 DR 改价并确认上架。若停留在此，请检查「自动指定出售价格」和「自动确认上架」。";
            return;
        }
        bool comparing=Visible("ItemSearchResult") || Visible("ItemHistory") || Visible("InputNumeric") || Visible("SelectYesno");
        if(!comparing && sale.Receipt!=null && sale.SawDialog && sale.DialogClosed==0)
        {
            sale.Message="正在核对来源与挂单";
            sale.DialogClosed=now;sale.Deadline=now+12000;
        }
        var list=Ready("RetainerSellList");
        string wait=list==null?"等待雇员出售清单":
            agent==null || !agent->IsAgentActive()?"等待雇员出售功能就绪":
            agent->RetainerSellListAddonId!=list->Id?"等待出售窗口编号同步":
            !RetainerInventoryOwner(manager,sale.Key,sale.Name)?"等待雇员身份与库存排序同步":"";
        if(wait!="")
        {
            sale.Message=wait;
            if(sale.ListId!=0 && (list!=null || sale.Receipt==null))EndTour("雇员或出售窗口发生变化。");
            return;
        }
        if(sale.ListId!=0 && sale.ListId!=list->Id){EndTour("雇员出售窗口已更换。");return;}
        sale.ListId=list->Id;
        if(sale.Receipt is {} receipt)
        {
            PollSaleReceipt(sale,receipt,agent,now);
            return;
        }
        // Only opening the next offer or closing this visit needs an idle UI.
        // The previous sale has already been recorded and cannot be retried.
        if(comparing || Visible("ContextMenu") || Visible("SelectIconString") || Visible("RetainerItemTransferList") ||
           Visible("SalvageDialog") || Visible("Talk") || Visible("SelectString") ||
           CofferInventoryBusy() || now-Interlocked.Read(ref lastInventoryChange)<750)
        {sale.Message="等待出售窗口和库存空闲";return;}
        if(sale.Position==sale.Leg.Indices.Length)
        {
            if(list->NumBlockingAddons!=0){sale.Message="本次挂单已核对，等待关闭出售清单";return;}
            ClosingSaleLeg(sale,now);
            list->FireCloseCallback();
            return;
        }
        var row=sale.Current;
        var source=row.Pick.Item;
        var offers=ReadOffers(InventoryManager.Instance());
        if(offers==null){sale.Message="等待市场库存加载 20 栏";return;}
        if(!MarketListing.CanStart(sale.Left[sale.Key],offers.Length))
        {EndTour("出售栏不足。");return;}
        if(offers.Length!=agent->SellListEntryCount)
        {sale.Message=$"等待出售栏数量同步（库存 {offers.Length}、清单 {agent->SellListEntryCount}）";return;}
        if(offers.Any(x=>!x.Valid)){EndTour("已有挂单数据异常，未打开下一笔。");return;}
        if(sale.Observed==null || !sale.Observed.SequenceEqual(offers))
        {sale.Observed=offers;sale.Message="等待出售清单稳定";sale.Next=now+400;return;}
        if(Read(Bag,140) is not {} bag || !Ordered("bag") || list->NumBlockingAddons!=0)return;
        string from=sale.Leg.Own?sale.Key:"bag";
        var stock=sale.Leg.Own?Read(RetainerPages,175):bag;
        if(stock==null || !Ordered(from) || sale.Leg.Own &&
           (SorterBusy(from) || stock.Count(x=>x!=null)!=manager->GetActiveRetainer()->ItemCount))
        {stableInventory.Clear();sale.Message="等待雇员原仓库存同步";return;}
        if(sale.Leg.Own && !stableInventory.Accept(from,stock,displayOrders[from]))
        {sale.Message="复核雇员原仓库存";return;}
        var issue=ValidateListingSource(row,from,stock,bag);
        if(issue!=""){EndTour(Name(source.Id)+" · "+issue);return;}
        if(!ListingPricingReady(sale)){EndTour("DR 改价模块不可用，未打开出售窗口。");return;}
        (sale.ActiveType,sale.ActiveSlot)=Resolve(new(from,row.Pick.Slot),source);
        sale.Receipt=new(row.Pick,offers,now,stock.Count(x=>x!=null));sale.Message="等待上架提交或库存回执";
        sale.Deadline=now+15000;
        log.Information($"CrossSort 请求上架 · DR 定价 · #{source.Id} {source.Grade} ×{source.Count} · 来源 {sale.ActiveType}/{sale.ActiveSlot} · 原挂单 {offers.Length}");
        agent->OpenRetainerSell(sale.ActiveType,sale.ActiveSlot);
    }

    private unsafe void PollSaleReceipt(Listing sale,ListingReceipt receipt,AgentRetainer* agent,long now)
    {
        var row=sale.Current;
        var source=row.Pick.Item;
        var inventoryManager=InventoryManager.Instance();
        var offers=ReadOffers(inventoryManager);
        if(offers==null){sale.Message="等待市场库存加载 20 栏";return;}
        var page=inventoryManager->GetInventoryContainer(sale.ActiveType);
        var item=page==null || !page->IsLoaded || sale.ActiveSlot>=page->Size?null:page->GetInventorySlot(sale.ActiveSlot);
        if(item==null || item->IsSymbolic){sale.Message="等待原物品格加载";return;}
        SaleStack? left=item->ItemId==0?null:new(item->GetBaseItemId(),item->IsHighQuality(),item->Quantity);
        var result=receipt.Observe(now,left,offers);
        sale.Message=receipt.Status;
        if(result==ListingResult.Waiting && receipt.ReportDelay(now,sale.DialogClosed))
        {
            log.Information($"CrossSort 上架核对中 · #{source.Id} · 原格 {source.Count} → {left?.Count??0} · 挂单 {receipt.Before.Length} → {offers.Length} · 界面 {agent->SellListEntryCount} · {sale.Message}");
        }
        if(result==ListingResult.Mismatch){EndTour(sale.Message+"。");return;}
        string key=sale.Leg.Own?sale.Key:"bag";
        // Start checking the whole retainer on the first matched tick so the
        // two observations overlap with normal receipt verification.
        if(!receipt.Matched){stableInventory.Clear();return;}
        if(!sale.Leg.Own && result!=ListingResult.Listed)return;
        var actual=sale.Leg.Own?Read(RetainerPages,175):Read(Bag,140);
        if(actual==null || !Ordered(key) || sale.Leg.Own && SorterBusy(key) ||
           !MarketListing.ConfirmRemainder(row.Pick,left,displayOrders[key],actual))
        {stableInventory.Clear();sale.Message="挂单已匹配，等待来源格位同步";return;}
        if(sale.Leg.Own && !receipt.StableRetainer(stableInventory,key,actual,displayOrders[key],left))
        {sale.Message="挂单已匹配，等待雇员物品格同步";return;}
        if(result!=ListingResult.Listed)return;
        Remember(key,sale.Leg.Own?sale.Name:"背包",actual);
        sale.Index++;sale.Position++;sale.Receipt=null;row.Sold=true;sale.Left[sale.Key]--;
        log.Information($"CrossSort 已核对市场挂单 · #{source.Id} {source.Grade} ×{source.Count-(left?.Count??0)} · 挂单 {offers.Length} / 界面 {agent->SellListEntryCount} · 观察到窗口 {sale.SawDialog} · 耗时 {now-receipt.OpenedAt} ms");
        if(sale.Index==sale.Queue.Length){EndTour(completed:true);return;}
        if(sale.Dr!=true){EndTour("本笔已核对，DR 改价模块不可用，已停止后续上架。");return;}
        sale.EnterList(now);
        bool done=sale.Position==sale.Leg.Indices.Length;
        sale.Message=done?"本次挂单已核对，准备切换雇员":"本笔已上架，准备下一笔";
        if(!done)sale.Next=now+1200;
    }
}
