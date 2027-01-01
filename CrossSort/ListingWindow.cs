using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly Dictionary<(uint Id,bool Hq),Offer[]> markedOffers=[];

    private Offer[] ValuationPicks(ValueLine row)
    {
        if(!row.Tradable)return [];
        var result=new List<Offer>();
        foreach(var (key,count) in row.Locations)
        {
            if(key==ArmoryLayout.Key)continue;
            if(InventoryView.Find(key) is not {} store)return [];
            int total=0;
            for(int i=0;i<store.Slots.Length;i++)
                if(store.Slots[i] is {} item && item.Id==row.Id && item.Hq==row.Hq)
                {
                    total+=item.Count;
                    result.Add(SnapshotOffer(key,i,item));
                }
            if(total!=count)return [];
        }
        return result.ToArray();
    }

    private void ValuationListingBar(string key)
    {
        if(demo || key==ArmoryLayout.Key)return;
        if(markedOffers.Count==0)
        {
            Flow(220*Scale);ImGui.TextDisabled("Ctrl 多选物品，右键批量上架");
            return;
        }
        Flow(150*Scale);
        if(Button($"上架市场 · {markedOffers.Values.Sum(x=>x.Length)} 格…"))
            OpenListing(markedOffers.Values.SelectMany(x=>x));
        Same();
        if(ImGui.SmallButton("清除选择"))markedOffers.Clear();
    }

    private void ValuationName(ValueLine row,string name,string source,string place)
    {
        var key=(row.Id,row.Hq);
        bool eligible=!demo && row.Tradable && row.Locations.Any(p=>p.Key!=ArmoryLayout.Key);
        bool marked=eligible && markedOffers.ContainsKey(key);
        if(ImGui.Selectable(name+"###priceItem",marked))
        {
            if(eligible && ImGui.GetIO().KeyCtrl)
            {
                if(!markedOffers.Remove(key))
                {
                    var picks=ValuationPicks(row);
                    if(picks.Length>0)markedOffers[key]=picks;
                    else toasts.ShowNormal("库存变化，请刷新后重新选择。");
                }
            }
            else LookUp(row.Id);
        }
        if(ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGui.SetTooltip($"{name}    #{row.Id}\n{place}\n{source}    点击查看库存、配方与定价"+
                (eligible?"\nCtrl 多选 · 右键上架，包含当前范围内此品质的所有堆叠":""));
        }
        if(demo || !row.Tradable || !ImGui.BeginPopupContextItem("##listItem"))return;
        if(eligible && ImGui.MenuItem(marked?"批量上架所选物品…":"上架此品质的物品…"))
            OpenListing(marked?markedOffers.Values.SelectMany(x=>x):ValuationPicks(row));
        if(!eligible)ImGui.TextDisabled("兵装库不参与上架");
        if(HasPickupSource(row.Id) && ImGui.MenuItem("快捷取货…"))OpenQuickPickup(row.Id,row.Hq);
        ImGui.EndPopup();
    }

    private void DrawListing(Listing sale)
    {
        bool open=true;
        var screen=ImGui.GetIO().DisplaySize;
        float width=(sale.Confirmed?410:875)*Scale;
        ImGui.SetNextWindowSize(new Vector2(Math.Min(width,screen.X-30),0),ImGuiCond.Always);
        if(!sale.Confirmed)
            ImGui.SetNextWindowPos(screen*0.5f,ImGuiCond.Appearing,new Vector2(0.5f));
        else
            ImGui.SetNextWindowPos(new Vector2(32,90)*Scale,ImGuiCond.Appearing);
        string title=sale.Confirmed?"跨仓整理 · 市场上架###CrossSortSaleRun":"核对市场上架###CrossSortSale";
        bool draw=ImGui.Begin(title,ref open,ImGuiWindowFlags.AlwaysAutoResize|ImGuiWindowFlags.NoCollapse);
        try
        {
            if(draw && open)
            {
                if(sale.Confirmed || sale.Checking)
                {
                    if(sale.Checking)Hint("读取出售栏 · 不移动物品");
                    else
                    {
                        Hint($"第 {sale.Wave+1}/{sale.Plan.Waves.Length} 批    已核对 {sale.Index} / {sale.Queue.Length} 笔");
                        if(sale.Legs.Length>0 && sale.Position<sale.Leg.Indices.Length)
                        {
                            var row=sale.Queue[sale.Leg.Indices[sale.Position]];
                            var x=row.Pick.Item;
                            StockIcon(x.Id);Text($"{Name(x.Id)}  {x.Grade} ×{x.Count}");
                            Text(sale.Leg.Withdraw?$"{sale.Name} → 背包中转":$"委托 {sale.Name} 出售");
                        }
                    }
                    ImGui.TextWrapped(tour is {Phase:TourPhase.Inventory}?sale.Message:
                        bellSession.Pending?bellSession.Message:tour?.Status??sale.Message);
                    if(Button(sale.Checking?"停止读取":"停止后续上架"))open=false;
                    if(ImGui.IsItemHovered())ImGui.SetTooltip("不会撤回已有挂单，已打开的出售窗口请自行处理。");
                }
                else DrawListingReview(sale,ref open);
            }
        }
        finally{ImGui.End();}
        if(!open)
        {
            if(sale.Confirmed || sale.Checking)EndTour("已停止。");
            else FinishListing("");
        }
    }

    private void DrawListingReview(Listing sale,ref bool open)
    {
        void Changed(){sale.Consent=false;sale.Message="";}
        long now=Environment.TickCount64;
        if(now>=sale.Next)
        {
            sale.Next=now+750;
            var names=SaleRetainers();
            var module=DrPricing();
            int room=!CofferInventoryBusy() && Read(Bag,140) is {} bag && Ordered("bag")?SaleBagRoom(bag):sale.Room;
            if(!names.SequenceEqual(sale.Sellers) || module!=sale.Dr || room!=sale.Room)
            {
                if(sale.Consent)sale.Message="仓位或改价状态有变，请重新核对。";
                sale.Consent=false;sale.Dr=module;sale.Sellers=names;sale.Room=room;
                if(!names.Any(s=>s.Key==sale.Preferred))sale.Preferred="";
            }
        }
        var sellers=sale.Sellers;
        Text("分配");Same();ImGui.SetNextItemWidth(206*Scale);
        var preferred=sellers.FirstOrDefault(s=>s.Key==sale.Preferred);
        if(ImGui.BeginCombo("##seller",preferred==null?"自动 · 优先原雇员":"优先 "+preferred.Name))
        {
            if(ImGui.Selectable("自动 · 优先原雇员",preferred==null)){sale.Preferred="";Changed();}
            foreach(var s in sellers)
                if(ImGui.Selectable($"{s.Name}    余 {20-s.Occupied} 栏",s==preferred))
                {sale.Preferred=s.Key;Changed();}
            ImGui.EndCombo();
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("先为原雇员所持物品预留出售栏。首选雇员负责背包、鸟包和其他雇员放不下的物品。");
        Flow(245*Scale);
        ImGui.TextColored(sale.Dr==true?Gold:Amber,sale.Dr switch
        {
            true=>"DR 定价  ·  自动管理雇员已启用",
            false=>"DR 定价  ·  自动管理雇员未启用",
            _=>"DR 定价  ·  模块状态不可用"
        });
        if(!BellOpen())
        {
            Flow("读取出售栏");
            string blocked=SaleBlock(sale);
            ImGui.BeginDisabled(blocked!="");
            if(Button("读取出售栏"))ReadSaleSpace(sale);
            ImGui.EndDisabled();
            if(sale.Checking)return;
        }

        sale.Queue=sale.Rows.Where(x=>x.Include && x.Issue=="").ToArray();
        sale.Sources=sale.Queue.Select(x=>new SaleSource(x.Store,x.OriginalSlot)).ToArray();
        sale.Plan=ListingPlan.Build(sale.Sources,sellers,sale.Room,sale.Preferred);
        var targets=new Dictionary<Offer,string>();
        int transfer=0;
        var counts=new Dictionary<string,int>();
        int batch=0;
        foreach(var wave in sale.Plan.Waves)
        {
            batch++;
            foreach(var v in wave.Visits)
            {
                var name=sellers.Single(s=>s.Key==v.Seller).Name;
                counts[v.Seller]=counts.GetValueOrDefault(v.Seller)+v.Indices.Length;
                foreach(int i in v.Indices)
                {
                    var row=sale.Queue[i];
                    bool transit=!v.Own && row.Store!="bag";
                    if(transit)transfer++;
                    string prefix=sale.Plan.Waves.Length>1?$"第{batch}批 · ":"";
                    targets[row]=prefix+(v.Own?"原仓直接出售":transit?$"经背包 → {name}":name);
                }
            }
        }
        if(sellers.Length>0)
        {
            ImGui.TextWrapped("分配 / 剩余出售栏     "+string.Join("      ",sellers.Select(s=>$"{s.Name}  {counts.GetValueOrDefault(s.Key)}/{20-s.Occupied}")));
            ImGui.TextDisabled("栏位按最近一次雇员名单估算，开铃后复核。每格占一栏。");
        }
        else ImGui.TextColored(Amber,"暂无出售栏数据，请读取雇员名单。");
        if(sale.Dr==true)
            ImGui.TextWrapped("售价由 DR 决定，估值仅供参考。请在「自动雇员改价」中开启「自动指定出售价格」和「自动确认上架」。");

        bool changed=false;
        float space=Math.Clamp(ImGui.GetIO().DisplaySize.Y*0.43f,100*Scale,420*Scale);
        if(ImGui.BeginTable("##offers",6,ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|ImGuiTableFlags.NoSavedSettings|
            ImGuiTableFlags.Resizable,new Vector2(0,Math.Min(space,(sale.Rows.Length+1)*(ImGui.GetFrameHeightWithSpacing()+6*Scale)))))
        {
            ImGui.TableSetupScrollFreeze(0,1);
            ImGui.TableSetupColumn("选",ImGuiTableColumnFlags.WidthFixed,32*Scale);
            ImGui.TableSetupColumn("物品及品质",ImGuiTableColumnFlags.WidthStretch,1.3f);
            ImGui.TableSetupColumn("数量",ImGuiTableColumnFlags.WidthFixed,54*Scale);
            ImGui.TableSetupColumn("来源",ImGuiTableColumnFlags.WidthStretch,0.75f);
            ImGui.TableSetupColumn("出售方式 / 跳过原因",ImGuiTableColumnFlags.WidthStretch,1.35f);
            ImGui.TableSetupColumn("参考估值 / 件",ImGuiTableColumnFlags.WidthFixed,112*Scale);
            ImGui.TableHeadersRow();
            int index=0;
            foreach(var row in sale.Rows)
            {
                var p=row.Pick;var x=p.Item;
                ImGui.PushID(index++);ImGui.TableNextRow();ImGui.TableNextColumn();
                ImGui.BeginDisabled(row.Issue!="");
                if(ImGui.Checkbox("##sell",ref row.Include)){Changed();changed=true;}
                ImGui.EndDisabled();
                ImGui.TableNextColumn();StockIcon(x.Id);
                ImGui.AlignTextToFramePadding();Text($"{x.Grade}  {Name(x.Id)}");
                if(ImGui.IsItemHovered())ImGui.SetTooltip($"{Name(x.Id)} · {Label(row.Store)} · {DepositPick.Position(p.Slot)}");
                ImGui.TableNextColumn();NumericCell(x.Count.ToString("N0"));
                ImGui.TableNextColumn();Text(row.Store=="bird"?"鸟包":Label(row.Store));
                ImGui.TableNextColumn();
                if(row.Issue!="")ImGui.TextColored(Amber,row.Issue);
                else if(targets.TryGetValue(row,out var target))Hint(target);
                else ImGui.TextDisabled(row.Include?"待分配":"未选择");
                if(ImGui.IsItemHovered())ImGui.SetTooltip(row.Issue!=""?row.Issue:targets.GetValueOrDefault(row,"未分配"));
                ImGui.TableNextColumn();
                NumericCell(Coins(Estimate(x.Id,x.Hq)));
                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        int count=sale.Queue.Length;
        if(ImGui.SmallButton(count==0?"全选可售":"全部取消"))
        {
            foreach(var row in sale.Rows)row.Include=count==0 && row.Issue=="";
            Changed();changed=true;
        }
        Same();Hint($"选中 {count} 格    跳过 {sale.Rows.Count(o=>o.Issue!="")} 格    中转 {transfer} 格    背包可用 {sale.Room} 格");
        if(sale.Plan.Waves.Length>1){Same();Hint($"分 {sale.Plan.Waves.Length} 批");}
        Flow(90*Scale);QueryButton(sale.Rows.Select(o=>o.Pick.Item.Id),"更新估值");
        ImGui.Separator();
        ImGui.TextColored(Amber,"确认后可直接整组上架。停止不会撤单，中转物品可能留在背包。");
        if(!BellOpen() && settings.WalkToBell && settings.TravelToBell && settings.GearPath!=GearNavigation.Manual &&
           settings.LeveTravel!=GearTravel.Manual)
            ImGui.TextDisabled($"按设置寻路找铃，跨图传送费上限 {settings.TravelGilLimit:N0} 金币。");
        string reason=ListingBlock(sale);
        if(reason!="" || sale.Message!="")ImGui.TextColored(Amber,reason!=""?reason:sale.Message);
        ImGui.BeginDisabled(sale.Dr!=true);
        ImGui.Checkbox("已核对本批物品和雇员，已开启 DR 自动定价和自动确认，同意上架",ref sale.Consent);
        ImGui.EndDisabled();
        Same();if(Button("取消"))open=false;
        Same();ImGui.BeginDisabled(changed || !open || reason!="" || !sale.Consent);
        if(Primary($"确认批量上架  ·  {count} 笔"))BeginListing(sale);
        ImGui.EndDisabled();
    }
}
