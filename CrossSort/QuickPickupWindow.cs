using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool HasPickupSource(uint id)=>settings.CanRefill(id) && LookupStores().Any(s=>s.Key!="bag" && Included(s.Key) &&
        s.Slots.Any(x=>x is {Locked:false} && x.Id==id));

    private void OpenQuickPickup(uint id,bool? high,int? historyLimit=null)
    {
        void Warn(string reason)=>toasts.ShowNormal("快捷取货 · "+reason);
        if(!IpcReady || IpcConflict || ipcRequest?.Active==true){Warn("请先结束当前任务。");return;}
        if(!StockItemExists(id))return;
        if(!settings.CanRefill(id))
        {
            Warn(settings.NoBag.Contains(id)?"已设为不放背包，请先解除限制。":"常用规则已关闭从仓库补充。");
            return;
        }
        if(Read(Bag,140) is not {} slots || !Ordered("bag")){Warn("背包未就绪。");return;}
        var bag=new Store("bag","背包",slots,DateTime.Now);
        var scope=LookupStores().Where(s=>s.Key!="bag" && Included(s.Key)).ToArray();
        var nq=QuickQuote.Read(Make(id,false,1),bag,scope,settings);
        var hq=QuickQuote.Read(Make(id,true,1),bag,scope,settings);
        if(nq.Available+hq.Available==0){Warn("参与仓库中没有可取库存，请检查范围或刷新库存。");return;}
        var quality=settings.Rules.GetValueOrDefault(id)?.Quality??Quality.Any;
        if(nq.Maximum+hq.Maximum==0)
        {
            Warn(Info(id).Unique && slots.Any(x=>x?.Id==id)?"背包已有这件唯一物品。":
                quality==Quality.NqOnly && nq.Available==0 || quality==Quality.HqOnly && hq.Available==0?"背包规则限制了可取品质。":
                "物品受保护或背包没有可用位置。");
            return;
        }
        bool prefer=high??(quality is Quality.HqFirst or Quality.HqOnly);
        var quick=historyLimit is int count?QuickPickup.FromHistory(prefer?hq:nq,count,!opened):new QuickPickup(nq,hq,prefer,!opened);
        if(quick==null){Warn("该笔记录对应的品质暂无可取库存或背包空间不足。");return;}
        var report=StockIpc.Inspect([quick.Selected.Goal(quick.Quantity)],settings,scope.Prepend(bag).ToArray(),
            requiresRead || MissingStock(freshBag:true).Any());
        ipcRequest=new(report,character,client.TerritoryType,Environment.TickCount64){Local=true,Quick=quick};
    }

    private void DrawQuickPickup(RestockReview request,QuickPickup quick)
    {
        bool show=true;
        var screen=ImGui.GetIO().DisplaySize;
        ImGui.SetNextWindowSizeConstraints(new(340*Scale,0),Vector2.Max(new(340*Scale,140*Scale),screen-new Vector2(12)));
        ImGui.SetNextWindowSize(new(Math.Min(426*Scale,screen.X-12),0),ImGuiCond.Always);
        if(ImGui.Begin("快捷取货###CrossSortQuickPickup",ref show,ImGuiWindowFlags.NoCollapse|
            ImGuiWindowFlags.NoResize|ImGuiWindowFlags.AlwaysAutoResize))
        {
            try
            {
                uint id=quick.Selected.Id;
                if(quick.HistoryLimit is int amount)ImGui.TextDisabled($"流水取回 · 原记录 {amount} 件，最多取 {quick.Selected.Maximum} 件");
                StockIcon(id);ImGui.TextColored(Gold,Name(id));
                if(quick.Nq.Maximum>0 && quick.Hq.Maximum>0)
                {
                    Flow("NQ    HQ");
                    if(ViewTab("NQ",!quick.High))quick.High=false;
                    Same();if(ViewTab("HQ",quick.High))quick.High=true;
                }
                else {Same();ImGui.TextDisabled(quick.Selected.Grade);}
                var pick=quick.Selected;
                ImGui.TextWrapped((request.Report.Incomplete?"已读库存（未读全）　":pick.Cached?"已读库存（含缓存）　":"已读库存　")+pick.Sources);
                ImGui.Separator();
                ImGui.AlignTextToFramePadding();Text("本次取出");Same();
                ImGui.SetNextItemWidth(145*Scale);
                ImGui.InputInt("##takeCount",ref quick.Quantity,1,10);
                quick.Quantity=Math.Clamp(quick.Quantity,1,pick.Maximum);
                Same();if(Button(pick.Room<pick.Available?"最大":"全部"))quick.Quantity=pick.Maximum;
                Same();ImGui.TextDisabled($"可取 {pick.Maximum}");
                Hint($"背包 {pick.Grade}   {pick.Before} → {pick.Before+quick.Quantity}");
                if(!BellOpen() && settings.TravelToBell && settings.WalkToBell &&
                   settings.GearPath!=GearNavigation.Manual && settings.LeveTravel!=GearTravel.Manual)
                    ImGui.TextDisabled($"如需跨图找铃，传送费上限 {settings.TravelGilLimit:N0} 金币");
                string reason=BlockingReason();
                if(reason=="" && UnsafeWindow())reason="请先关闭其他物品操作窗口。";
                if(reason=="" && BellOpen() && !Visible("RetainerList"))reason="请先返回雇员名单。";
                if(reason=="")reason=InventoryConflict(false);
                if(reason!="")ImGui.TextWrapped(reason);
                if(Button("取消"))show=false;
                if(reason=="")
                {
                    Same();
                    if(Primary("取到背包") && show)StartStockRequest(request);
                    if(ImGui.IsItemHovered())ImGui.SetTooltip("只取所选品质，先核对实际库存。雇员取货需要雇员铃。");
                }
            }
            finally{ImGui.End();}
        }
        else ImGui.End();
        if(!show)request.Stop();
    }
}
