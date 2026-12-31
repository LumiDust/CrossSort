using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace CrossSort;

public sealed partial class Plugin
{
    private enum CompanyStep { Open,Choose,SetAmount,SubmitAmount,Confirm,Verify,Close }
    private (ulong Owner,byte Company,int Rank) companyOffersKey;
    private CompanyOffer[] companyOffers=[];
    private string companyOffersPayload="";
    private sealed class CompanyPurchase(ulong owner,byte company,CompanyOffer offer,int keep,int limit,CompanyBalance before,int quantity)
    {
        internal readonly ulong Owner=owner;
        internal readonly byte Company=company;
        internal readonly CompanyOffer Offer=offer;
        internal readonly int Keep=keep,Limit=limit,Quantity=quantity;
        internal CompanyBalance Before=before,Expected;
        internal int Bought,Batch,Row;
        internal ushort ShopId,DialogId;
        internal nint Shop,Dialog;
        internal CompanyStep Step;
        internal long Next,Deadline;
        internal void Enter(CompanyStep step,long now)
        {
            Step=step;Next=now+180;Deadline=now+10000;
        }
    }
    private CompanyPurchase? companyPurchase;
    private string? companyResult;

    private void ResetCompanyExchange()
    {
        // 取消时不接管任何已弹出的确认框，也不发送补偿性购买。
        companyPurchase=null;companyResult=null;
    }

    private static (uint Shop,uint City) CompanyDesk(uint gc)=>gc switch
    {
        1=>(1002387,128),2=>(1002393,132),3=>(1002390,130),_=>(0,0)
    };

    private unsafe string InteractCompanyNpc(uint npcId)
    {
        var (shop,city)=CompanyDesk(player.GrandCompany.RowId);
        if(shop==0 || (npcId!=shop && npcId!=shop+1) || client.TerritoryType!=city)return "角色阵营、军部或负责人不匹配。";
        var reason=BlockingReason();
        if(reason!="")return reason;
        if(demo || !client.IsLoggedIn || UnsafeWindow() || BellOpen() || !ActionIdle() || Visible("Request") ||
           Visible("GrandCompanyExchange") || Visible("GrandCompanySupplyList") || Visible("ShopExchangeCurrencyDialog"))
            return "请先结束当前交互。";
        var events=EventFramework.Instance();
        var target=TargetSystem.Instance();
        if(target==null || events==null || objects.LocalPlayer is not {} self || self.Address==0)return "角色交互接口未就绪。";
        var actor=objects.Where(o=>o.BaseId==npcId && o.ObjectKind==ObjectKind.EventNpc && o.IsTargetable && o.Address!=0)
            .MinBy(o=>Vector3.DistanceSquared(o.Position,self.Position));
        if(actor==null)return "附近没有找到军部负责人。";
        var npc=(NativeObject*)actor.Address;
        if(!events->CheckInteractRange((NativeObject*)self.Address,npc,1,false))return $"请靠近{actor.Name.TextValue}。";
        if(target->GetTargetObject()!=npc)target->SetHardTarget(npc);
        if(target->GetTargetObject()!=npc)return "未选中军部负责人。";
        target->InteractWithObject(npc,true);
        return "";
    }

    private CompanyOffer[] ReadCompanyOffers(byte gc,int rank,uint? requested=null)=>
        CompanyOfferCatalog.Read(data.GetExcelSheet<GCScripShopCategory>(),data.GetSubrowExcelSheet<GCScripShopItem>(),
            gc,rank,requested);

    private CompanyOffer FindCompanyOffer(uint itemId,byte gc,int rank)=>
        ReadCompanyOffers(gc,rank,itemId).SingleOrDefault()??
            throw new InvalidOperationException("当前阵营军票商店未找到指定物品。");

    private IReadOnlyList<CompanyOffer> CurrentCompanyOffers()
    {
        try
        {
            if(!IpcReady || player.GrandCompany.ValueNullable is not {} company || company.RowId is <1 or >3)return [];
            int rank=player.GetGrandCompanyRank(company);
            if(rank is <1 or >18)return [];
            var key=(character,(byte)company.RowId,rank);
            if(companyOffersKey!=key)
            {
                var offers=ReadCompanyOffers((byte)company.RowId,rank);
                companyOffersPayload=CompanyOfferCatalog.Encode(offers);
                companyOffers=offers;
                companyOffersKey=key;
            }
            return companyOffers;
        }
        catch(Exception e){log.Warning(e,"无法读取军票商品目录。");return [];}
    }

    private unsafe CompanyBalance ReadCompanyBalance(byte company,CompanyOffer offer,out int room)
    {
        var manager=InventoryManager.Instance();
        if(manager==null)throw new InvalidOperationException("无法读取军票。");
        int seals=checked((int)manager->GetCompanySeals(company));
        if(seals>manager->GetMaxCompanySeals(company))throw new InvalidOperationException("军票余额异常。");
        if(offer.Id==CompanyExchangeRules.Venture)
        {
            int count=manager->GetInventoryItemCount(offer.Id);
            room=offer.StackSize-count;
            if(count<0 || room<0)throw new InvalidOperationException("无法核实探险币余额。");
            return new(seals,count);
        }
        int owned=0;
        room=0;
        foreach(var page in Bag)
        {
            var bag=manager->GetInventoryContainer((InventoryType)page);
            var items=inventory.GetInventoryItems(page);
            if(bag==null || !bag->IsLoaded || bag->Size!=35 || items.Length!=35)
                throw new InvalidOperationException("背包尚未加载。");
            foreach(ref readonly var slot in items)
            {
                if(slot.IsEmpty)room+=offer.StackSize;
                else if(slot.BaseItemId==offer.Id && !slot.IsHq && !slot.IsCollectable)
                {
                    if(slot.Quantity is 0 || slot.Quantity>offer.StackSize)throw new InvalidOperationException("背包数量异常。");
                    owned+=(int)slot.Quantity;
                    room+=offer.StackSize-(int)slot.Quantity;
                }
            }
        }
        if(offer.Unique)room=owned>0?0:Math.Min(1,room);
        return new(seals,owned);
    }

    private unsafe string TickCompanyExchange(uint itemId,int keepSeals,int maxQuantity,int threshold)
    {
        if(companyResult!=null)return companyResult;
        try
        {
            var now=Environment.TickCount64;
            if(companyPurchase is {} waiting && now<waiting.Next)return "running";
            if(typeof(IDataManager).Assembly.GetName().Version?.Major!=15 ||
               typeof(InventoryManager).Assembly.GetName().Version is not {Major:7,Minor:58})
                return companyResult="failed:军票商店尚未核验此版本的 Dalamud 或客户端结构。";
            var state=PlayerState.Instance();
            if(state==null || !client.IsLoggedIn || demo || player.ContentId==0 || state->GrandCompany is <1 or >3 ||
               player.GrandCompany.RowId!=state->GrandCompany || client.TerritoryType!=CompanyDesk(state->GrandCompany).City ||
               gui.GameUiHidden || condition.Any(ConditionFlag.InCombat,ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))
                return companyResult="failed:角色、阵营或军部状态不可用。";
            byte gc=state->GrandCompany;
            int rank=state->GetGrandCompanyRank();
            if(companyPurchase==null)
            {
                if(itemId==0 || keepSeals<0 || maxQuantity is <1 or >99)return companyResult="failed:物品、保留军票或兑换上限无效。";
                var offer=FindCompanyOffer(itemId,gc,rank);
                var before=ReadCompanyBalance(gc,offer,out int room);
                if(before.Seals<threshold)return companyResult="failed:当前军票已低于兑换触发值。";
                if(room<=0)return companyResult="failed:背包或探险币没有剩余容量。";
                int quantity=CompanyExchangeRules.Quantity(before,keepSeals,maxQuantity,offer.Price,room);
                if(quantity==0)return companyResult="succeeded";
                var reason=InteractCompanyNpc(CompanyDesk(gc).Shop);
                if(reason!="")return companyResult="failed:"+reason;
                companyPurchase=new(player.ContentId,gc,offer,keepSeals,maxQuantity,before,quantity);
                companyPurchase.Enter(CompanyStep.Open,now);
                return "running";
            }
            var run=companyPurchase;
            if(run.Owner!=player.ContentId || run.Company!=gc || rank<run.Offer.Rank ||
               run.Keep!=keepSeals || run.Limit!=maxQuantity || run.Offer.Id!=itemId)
                return companyResult="failed:角色或兑换参数发生变化，已停止。";
            if(now>=run.Deadline)return companyResult=$"failed:军票兑换等待超时（{run.Step}），请核实军票和到账数量。";
            run.Next=now+100;
            var result=AdvanceCompanyExchange(run,now);
            if(result!="running")companyResult=result;
            return result;
        }
        catch(InvalidOperationException ex){return companyResult="failed:"+ex.Message;}
        catch(Exception ex)
        {
            log.Warning(ex,"CrossSort 军票兑换校验失败");
            return companyResult="failed:无法核实国服商店数据，已停止兑换。";
        }
    }
}
