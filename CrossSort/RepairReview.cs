using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private static readonly string[] RepairMethods=["自身修理","寻路找修理工","手动修理"];
    private sealed record RepairReview(ulong Owner,RepairLine[] Lines,string[] Skipped,GearDestination? Vendor,
        GearJourney Trip,GearNavigation Path,long Started,RepairMethod Method,uint[] Requested,bool StoreAfter,InnVisit? Inn);
    private RepairReview? repairReview;
    private bool repairConsent;

    private bool RepairVendor(uint id)=>data.GetExcelSheet<ENpcBase>().GetRowOrDefault(id) is {} row &&
        row.ENpcData.Any(x=>x.RowId==RepairLine.Service);

    private GearDestination ChooseRepairVendor(bool storeAfter)
    {
        bool Allowed(uint city)=>!storeAfter || InnStop.All.Any(i=>i.City==city);
        uint zone=client.TerritoryType;
        var pos=objects.LocalPlayer!.Position;
        var local=objects.Where(o=>o.ObjectKind==ObjectKind.EventNpc && o.IsTargetable && o.Address!=0 &&
            Allowed(zone) && RepairVendor(o.BaseId)).MinBy(o=>Vector3.DistanceSquared(o.Position,pos));
        if(local!=null)return new(local.BaseId,local.Name.TextValue,zone,local.Position);
        var shops=RepairLine.Shops.Where(s=>Allowed(s.Zone) && RepairVendor(s.Actor)).ToArray();
        var target=shops.Where(s=>s.Zone==zone).MinBy(s=>Vector3.DistanceSquared(s.At,pos));
        if(target.Actor==0)
        {
            var fares=TravelFares();
            var prices=data.GetExcelSheet<Aetheryte>().Where(x=>x.IsAetheryte && !x.Invisible && fares.ContainsKey(x.RowId))
                .GroupBy(x=>x.Territory.RowId).ToDictionary(g=>g.Key,g=>g.Min(x=>fares[x.RowId]));
            var city=InnStop.All.FirstOrDefault(s=>s.Room==zone)?.City;
            target=shops.Where(s=>prices.ContainsKey(s.Zone)).OrderBy(s=>prices[s.Zone]>settings.TravelGilLimit)
                .ThenByDescending(s=>s.Zone==city).ThenBy(s=>prices[s.Zone]).FirstOrDefault();
        }
        if(target.Actor==0)throw new InvalidOperationException("未找到可用的修理工或传送点，请在修理工附近重新规划。");
        return new(target.Actor,data.GetExcelSheet<ENpcResident>().GetRow(target.Actor).Singular.ToString(),target.Zone,target.At);
    }

    private unsafe int[] DarkMatter()
    {
        var inv=InventoryManager.Instance();
        if(inv==null)throw new InvalidOperationException("库存未就绪。");
        var resources=data.GetExcelSheet<ItemRepairResource>();
        int[] stock=new int[resources.Max(r=>(int)r.RowId)+1];
        foreach(var row in resources)
            if(row.Item.RowId!=0)stock[row.RowId]=inv->GetInventoryItemCount(row.Item.RowId,false,false,false);
        return stock;
    }

    private unsafe GearPiece RepairPiece(GearOrder order)
    {
        CheckGearProtection(order);
        var p=SingleGear(order.Item.Id,true);
        if(p==null || !Bag.Any(x=>(InventoryType)x==p->Container) || p->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality)!=order.Item.Hq)
            throw new InvalidOperationException("请先移到背包并核对品质");
        return new(order.Item.Id,(int)p->Container,p->Slot,order.Item.Hq,p->CrafterContentId,p->GetCondition(),p->SpiritbondOrCollectability);
    }

    private unsafe string SelfRequirement(Item item)
    {
        var state=PlayerState.Instance();
        int level=Math.Max(1,(int)item.LevelEquip-10);
        if(state==null || item.ClassJobRepair.RowId==0 || item.ItemRepair.RowId==0)
            throw new InvalidOperationException("无法确认修理职业或暗物质");
        string need=item.ClassJobRepair.Value.Name.ToString()+" "+level+" 级";
        if(state->GetClassJobLevel((int)item.ClassJobRepair.RowId,false)<level)
            throw new InvalidOperationException("自身修理需要"+need);
        return need;
    }

    private void ReviewRepairs(RepairMethod method,uint[] requested,bool storeAfter)
    {
        repairConsent=false;cabinetConsent=false;
        try
        {
            if(Running || demo || objects.LocalPlayer==null || character==0 || player.ContentId!=character)
                throw new InvalidOperationException("请先结束当前任务。");
            bool npc=method==RepairMethod.Vendor;
            var scope=PreviewScope();
            List<RepairLine> lines=[];
            List<string> skip=[];
            var stock=npc?[]:DarkMatter();
            foreach(uint id in requested)
            {
                try
                {
                    var a=gearRows.FirstOrDefault(r=>r.Advice.Id==id)?.Advice;
                    if(a==null || a.Box || !CabinetEligible(a))throw new InvalidOperationException("不在清单或已收录");
                    var order=GearOrder.Create(a,a.Uses.First(u=>u.Cabinet!=null),null,null,scope);
                    if(order.From.Key!="bag")throw new InvalidOperationException("请先移到背包");
                    var piece=RepairPiece(order);
                    if(storeAfter && (piece.Hq || BatchPiece(id,true)!=piece))
                        throw new InvalidOperationException("修理后收纳仅支持可核实的普通品质装备");
                    cabinetRepairs[id]=piece.Condition;
                    if(!CabinetDurability.NeedsRepair(piece.Condition))
                        throw new InvalidOperationException("已修好，可直接规划收纳");
                    var item=data.GetExcelSheet<Item>().GetRow(id);
                    string need=npc?"":SelfRequirement(item);
                    int grade=npc?0:RepairLine.Reserve((int)item.ItemRepair.RowId,stock);
                    if(!npc && grade==0)throw new InvalidOperationException($"缺少 {item.ItemRepair.RowId} 级或以上暗物质");
                    int quote=npc?data.GetExcelSheet<ItemRepairPrice>().GetRow(item.LevelEquip).Unknown0:0;
                    lines.Add(new(order,piece,grade,quote,need));
                }
                catch(InvalidOperationException e){skip.Add(Name(id)+" · "+e.Message);}
            }
            var vendor=npc && lines.Count!=0?ChooseRepairVendor(storeAfter):null;
            // For NPC repairs the inn is in the same city as the shop. Self repair travels only afterwards.
            var inn=storeAfter && lines.Count!=0?ChooseInn(vendor?.Territory):null;
            var trip=PlanTrip((vendor??inn?.Clerk) is {} stop?[(1,stop)]:[]);
            repairReview=new(character,lines.ToArray(),skip.ToArray(),vendor,trip,settings.GearPath,Environment.TickCount64,
                method,requested,storeAfter,inn);
            repairNotice="";
        }
        catch(Exception e){repairNotice="无法规划修理。"+e.Message;}
    }

    private void DrawRepairReview(RepairReview review)
    {
        if(Button("返回修改")){repairReview=null;repairConsent=false;repairNotice="";return;}
        Same();if(Button("重新核对")){ReviewRepairs(review.Method,review.Requested,review.StoreAfter);return;}
        bool npc=review.Method==RepairMethod.Vendor;
        string mode=RepairMethods[(int)review.Method]+(review.StoreAfter?"并收纳":"（仅修理）");
        Same();ImGui.TextColored(Gold,$"{mode}    {review.Lines.Length} 件    跳过 {review.Skipped.Length} 件");
        if(ImGui.BeginChild("##repairPlan",new Vector2(0,Math.Max(90*Scale,ImGui.GetContentRegionAvail().Y-118*Scale)),true))
        {
            if(review.Vendor is {} v)
            {
                ImGui.TextWrapped($"前往{ZoneLabel(v.Territory)} · {v.Name}    {GearNavNames[(int)review.Path]}");
                ShowTravelPlan(review.Trip);
                ImGui.TextWrapped($"全损修理参考合计 {review.Lines.Sum(l=>l.ReferenceCost)} 金币，按实际耐久由游戏扣费。传送费另计。");
            }
            else if(review.Lines.Length>0)Hint("自身修理每件消耗 1 个暗物质，按可用等级预估，实际等级由游戏选取。");
            if(review.StoreAfter && review.Lines.Length>0)
            {
                if(!npc)ShowTravelPlan(review.Trip);
                ShowInn(review.Inn);
                ImGui.TextWrapped("修好后仅收纳下列装备，到柜实读并跳过已收录项。收纳会重置精炼度并移除队徽，操作不可撤回。");
                ImGui.Separator();
            }
            foreach(var line in review.Lines)
            {
                StockIcon(line.Piece.Id);
                ImGui.Text($"{Name(line.Piece.Id)}   {CabinetDurability.Percent(line.Piece.Condition)}%");
                Flow(280*Scale);
                Hint(npc?$"全损参考 {line.ReferenceCost} 金币":$"{line.Requirement} · {line.Grade} 级暗物质 ×1");
            }
            foreach(var skip in review.Skipped)ImGui.TextColored(Amber,skip);
        }
        ImGui.EndChild();
        if(repairNotice!="")ImGui.TextWrapped(repairNotice);
        if(review.Lines.Length==0)
        {
            if(!npc && review.Skipped.Length>0 && Button("改为找修理工…"))
            {ReviewRepairs(RepairMethod.Vendor,review.Requested,review.StoreAfter);return;}
            Hint("没有可自动修理的装备，可返回更换修理方式。");return;
        }
        bool valid=review.Trip.Current(client.TerritoryType,settings) && Environment.TickCount64-review.Started<60000;
        if(!valid){Hint("确认已过期，请重新核对。");return;}
        string consent=npc?"同意前往修理工并支付修理费":"同意消耗暗物质修理";
        if(review.Trip.Hops.Any(h=>h.Paid))consent+=$"，传送上限 {review.Trip.Limit} 金币";
        if(review.StoreAfter)consent+=$"，修好后自动收纳清单内 {review.Lines.Length} 件装备";
        ImGui.Checkbox(consent,ref repairConsent);
        ImGui.BeginDisabled(!repairConsent || !Affordable(review.Trip) || Environment.TickCount64-review.Started<1000);
        if(Primary(review.StoreAfter?"确认修理并收纳":"确认并修理"))
        {
            try{StartRepairs(review);}
            catch(Exception e){repairConsent=false;repairNotice=e.Message;}
        }
        ImGui.EndDisabled();Same();Hint(review.StoreAfter?"逐件核实修理后再统一开柜。":"修好后自动勾选，收纳需另行确认。");
    }
}
