using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool InKits=>section==2 && bagList==BagList.Kits;
    private int kitIndex;
    private bool tripIdsSaved;
    private string kitMessage="";
    private long kitMessageUntil;
    private string kitNotice
    {
        get=>Environment.TickCount64<kitMessageUntil?kitMessage:"";
        set {kitMessage=value;kitMessageUntil=Environment.TickCount64+6000;}
    }
    private static readonly string[] KitGrades=["不限","只要 HQ","只要 NQ","按原比例"];
    private void ShowKits()
    {
        Open();Navigate(2);
        if(section==2)bagList=BagList.Kits;
    }
    private void ReturnToKits(string message)
    {
        OpenFavorites();bagList=BagList.Kits;kitNotice=message;dirty=true;
    }
    private void KitChanged()
    {
        dirty=true;kitNotice="";SavePreferences();
    }
    private SupplyKit CreateKit(SupplyKit? contents=null)
    {
        int n=settings.Kits.Count+1;
        while(settings.Kits.Any(k=>k.Name=="清单 "+n))n++;
        string name="清单 "+n;
        var kit=contents??new SupplyKit();
        kit.Name=name;
        kitIndex=settings.Kits.Count;settings.Kits.Add(kit);KitChanged();
        return kit;
    }
    private bool HasKitRecipe(uint id)=>Recipes.TryGetValue(id,out var rows) && rows.Count>0;
    private KitCopyDraft? kitCopy;
    private SupplyKit? CaptureKitSource()
    {
        var slots=demo?stores.GetValueOrDefault("bag")?.Slots:Read(Bag,140);
        return slots==null?null:settings.CaptureBagKit(slots,null);
    }
    private void StartKitCopy()
    {
        if(CaptureKitSource() is not {} source){kitNotice="背包未就绪，请稍后重试。";return;}
        if(source.Items.Count==0){kitNotice="背包中没有允许复制的物品。";return;}
        kitCopy=new(source,HasKitRecipe);
        kitNotice="";
    }
    private void DrawKitCopy(KitCopyDraft copy)
    {
        ImGui.TextColored(Gold,"从背包复制");
        Flow("按当前数量和品质创建清单");
        ImGui.TextDisabled("保留数量和品质，跳过受保护和禁止入包的物品。");
        ImGui.SetNextItemWidth(178*Scale);
        ImGui.InputTextWithHint("##copySearch","物品名或 ID",ref copy.Query,80);
        string[] filters=["全部","有配方","无配方",$"已选 {copy.Selected.Count}"];
        for(int i=0;i<filters.Length;i++)
        {
            Flow(filters[i]);
            if(ViewTab(filters[i],copy.Filter==i))copy.Filter=i;
        }
        var visible=copy.Visible(Name).ToArray();
        Flow("全选结果");if(Button("全选结果"))copy.Selected.UnionWith(visible);
        Flow("取消结果选择");if(Button("取消结果选择"))copy.Selected.ExceptWith(visible);
        if(kitNotice!="")ImGui.TextColored(Amber,kitNotice);
        if(visible.Length==0){ImGui.TextDisabled(copy.Filter==3 && copy.Selected.Count==0?"还没有勾选物品。":"没有匹配的物品。");return;}
        if(!ImGui.BeginTable("##copyItems",5,ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerH))return;
        try
        {
            ImGui.TableSetupScrollFreeze(0,1);
            ImGui.TableSetupColumn("选择",ImGuiTableColumnFlags.WidthFixed,38*Scale);
            ImGui.TableSetupColumn("物品",ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("数量",ImGuiTableColumnFlags.WidthFixed,70*Scale);
            ImGui.TableSetupColumn("HQ / NQ",ImGuiTableColumnFlags.WidthFixed,115*Scale);
            ImGui.TableSetupColumn("制作",ImGuiTableColumnFlags.WidthFixed,65*Scale);
            ImGui.TableHeadersRow();
            foreach(uint id in visible)
            {
                ImGui.PushID((int)id);
                var qty=copy.Source.Items[id];
                bool chosen=copy.Selected.Contains(id);
                ImGui.TableNextRow();ImGui.TableNextColumn();
                bool toggle=ImGui.Checkbox("##pick",ref chosen);
                ImGui.TableNextColumn();StockIcon(id);
                if(ImGui.Selectable(Name(id)+"###name",chosen)){chosen=!chosen;toggle=true;}
                if(ImGui.IsItemHovered())ImGui.SetTooltip($"{Name(id)}  #{id}");
                if(toggle){if(chosen)copy.Selected.Add(id);else copy.Selected.Remove(id);}
                ImGui.TableNextColumn();NumericCell($"{qty.Total:N0}");
                ImGui.TableNextColumn();NumericCell($"{qty.Hq:N0} / {qty.Nq:N0}");
                ImGui.TableNextColumn();
                if(copy.Craftable.Contains(id))Hint("有配方");else ImGui.TextDisabled("无配方");
                ImGui.PopID();
            }
        }
        finally{ImGui.EndTable();}
    }
    private void KitCopyActions(KitCopyDraft copy)
    {
        ImGui.AlignTextToFramePadding();Text($"已选 {copy.Selected.Count} 种 · 新清单默认停用");
        RightButtons("取消","创建清单");
        if(Button("取消")){kitCopy=null;kitNotice="";return;}
        Same();ImGui.BeginDisabled(copy.Selected.Count==0);
        bool create=Primary("创建清单");
        ImGui.EndDisabled();
        if(!create)return;
        if(CaptureKitSource() is not {} live){kitNotice="背包未就绪，请稍后重试。";return;}
        if(copy.Build(live) is not {} kit)
        {
            kitCopy=new(live,HasKitRecipe);
            kitCopy.Selected.UnionWith(copy.Selected.Where(id=>live.Items.ContainsKey(id) &&
                copy.Source.Items.GetValueOrDefault(id)==live.Items[id]));
            kitNotice="背包有变化，已刷新并取消勾选变动项，请重新确认。";
            return;
        }
        kitCopy=null;CreateKit(kit);
        kitNotice=$"已复制 {kit.Items.Count} 种物品，勾选清单后启用。";
    }
    private void AddKitItems(SupplyKit? kit,IEnumerable<uint> ids)
    {
        if(!CanGroupItems() || kit!=null && !settings.Kits.Contains(kit))return;
        var items=ids.Distinct().Where(StockItemExists).ToArray();
        if(items.Length==0)return;
        if(kit==null){kit=CreateKit();ShowKits();}
        kitIndex=settings.Kits.IndexOf(kit);
        int added=0;
        foreach(uint id in items)
            if(kit.Items.TryAdd(id,new(1)))added++;
        KitChanged();
        toasts.ShowNormal(added>0?$"{kit.Name} · 已加入 {added} 种，默认各 1 个":$"{kit.Name} · 已在清单中");
    }
    private IMenuItem NativeKits(uint id,Func<bool> ready)
    {
        void Page(IMenuItemClickedArgs click,int page)
        {
            if(!ready())return;
            List<IMenuItem> options=[new MenuItem{Name="新建清单并编辑…",OnClicked=_=>{if(ready())AddKitItems(null,[id]);}}];
            foreach(var kit in settings.Kits.Skip(page*12).Take(12))
                options.Add(new MenuItem{Name=kit.Name,IsEnabled=!kit.Items.ContainsKey(id),
                    OnClicked=_=>{if(ready())AddKitItems(kit,[id]);}});
            if(page>0)options.Add(new MenuItem{Name="上一页",IsSubmenu=true,OnClicked=x=>Page(x,page-1)});
            if((page+1)*12<settings.Kits.Count)options.Add(new MenuItem{Name="下一页",IsSubmenu=true,OnClicked=x=>Page(x,page+1)});
            click.OpenSubmenu(Name(id)+" · 物资清单",options);
        }
        return new MenuItem{Name="加入物资清单",IsSubmenu=true,OnClicked=x=>Page(x,0)};
    }
    private void KitWindow()
    {
        if(kitPreview is {} preview){DrawKitPreview(preview);return;}
        var kits=settings.Kits;
        DrawTripSelector();
        if(Button("新建清单"))CreateKit();
        Same();if(Button("从背包复制…")){StartKitCopy();if(kitCopy!=null)return;}
        if(ImGui.IsItemHovered())ImGui.SetTooltip("可逐项选择，也可按有无配方筛选。");
        Flow("右键物品可加入清单");ImGui.TextDisabled(settings.Trip==null?"勾选启用 · 整理时保留已有数量":"带「组合」的清单已启用 · 勾选可在退出组合后继续保留");
        bool topUp=settings.KitTopUp;
        Flow(230*Scale);
        if(ImGui.Checkbox("同时补足同物品的更高目标",ref topUp)){settings.KitTopUp=topUp;SavePreferences();}
        if(ImGui.IsItemHovered())ImGui.SetTooltip("仅限启用清单中的物品。与常用数量、库存上限、当前备料需求取较高值，雇员铃快捷操作同步生效。");
        bool craft=settings.KitAutoCraft;
        Flow("不足时自动采集制作");
        if(ImGui.Checkbox(settings.GatherMissing?"不足时自动采集制作":"不足时自动制作",ref craft)){settings.KitAutoCraft=craft;SavePreferences();}
        if(ImGui.IsItemHovered())ImGui.SetTooltip($"先取成品，再取原料。制作 · {ExecutorLabel}，补采 · {(settings.GatherMissing?"GatherBuddy":"关闭")}。\n可在设置的「制作备料」修改。可能传送、切换职业并消耗材料和水晶，品质以实收为准。");
        kitIndex=Math.Clamp(kitIndex,-1,kits.Count-1);
        var panes=Panes(175,245,520,0.24f);
        if(Panel("##kits",panes.Width,panes.Height))
        {
            bool food=settings.FoodKitActive;
            if(ImGui.Checkbox("##food",ref food)){settings.FoodKitActive=food;kitIndex=-1;KitChanged();}
            Same();
            if(ImGui.Selectable($"常用食药{(settings.Trip?.Food==true?" · 组合":"")}  {settings.Rules.Keys.Count(id=>settings.FoodRule(id,Info))}###foodKit",kitIndex==-1))kitIndex=-1;
            ImGui.Separator();
            for(int i=0;i<kits.Count;i++)
            {
                var k=kits[i];
                bool active=k.Active;
                ImGui.PushID(i);
                if(ImGui.Checkbox("##active",ref active)){k.Active=active;kitIndex=i;KitChanged();}
                Same();if(ImGui.Selectable($"{k.Name}{(settings.Trip?.Lists.Contains(k.Id)==true?" · 组合":"")}  ·  {k.Items.Count}###kit",kitIndex==i))kitIndex=i;
                ImGui.PopID();
            }
        }
        EndPanel();if(!panes.Stacked)Same();
        if(Panel("##kitItems",0,panes.Detail))
        {
            ImGui.PushID(kitIndex);
            try{if(kitIndex<0)FoodKitDetail();else KitDetail(kits[kitIndex]);}
            finally{ImGui.PopID();}
        }
        EndPanel();
    }
    private void KitDemand(uint id,KitAmount own,RecipeBatch? combined)
    {
        int target=combined?.Pickup?.GetValueOrDefault(id,own.Total)??own.Total;
        var mix=combined?.Mix?.GetValueOrDefault(id)??new(own.Hq,own.Nq,0,0);
        var demand=Restock.Count(stockIndex,settings,id,target,mix);
        string label=combined==null?"本单试算":"合并补货目标";
        string line=$"{label} {target}    背包 {demand.Bag}    可取 {demand.Take}    仍缺 {demand.Short}";
        if(!settings.CanRefill(id))
            line=settings.NoBag.Contains(id)?"不放入背包 · 已忽略":"常用规则禁止补货";
        else if(target==0)line=$"背包 {demand.Bag} · 只保留现有量";
        Flow(line);
        ImGui.TextColored(!settings.CanRefill(id) || demand.Short>0?Amber:Aqua,line);
        if(ImGui.IsItemHovered())ImGui.SetTooltip(string.Join("\n",stockIndex.Find(id).Where(x=>x.Included)
            .GroupBy(x=>(x.Store.Name,x.Item.Grade)).Select(g=>$"{g.Key.Name} {g.Key.Grade} ×{g.Sum(x=>x.Item.Count)}")));
    }
    private void KitDetail(SupplyKit kit)
    {
        string title=kit.Name;
        ImGui.SetNextItemWidth(178*Scale);
        if(ImGui.InputText("##title",ref title,48)){kit.Name=title;KitChanged();}
        if(ImGui.IsItemDeactivatedAfterEdit() && string.IsNullOrWhiteSpace(kit.Name)){kit.Name="清单 "+(kitIndex+1);KitChanged();}
        int without=kit.Items.Keys.Count(id=>!HasKitRecipe(id));
        if(without>0)
        {
            Flow("筛除无配方项 999");
            if(Button($"筛除无配方项 {without}###kitFilter"))ImGui.OpenPopup("##filterKit");
            if(ImGui.BeginPopup("##filterKit"))
            {
                Text($"将从「{kit.Name}」移除 {without} 种无配方物品，保留 {kit.Items.Count-without} 种。");
                ImGui.TextDisabled("只修改这份清单，不移动物品。");
                if(ImGui.BeginChild("##noRecipe",new System.Numerics.Vector2(325*Scale,Math.Min(without,8)*ImGui.GetFrameHeightWithSpacing()),false))
                    foreach(var id in kit.Items.Keys.Where(id=>!HasKitRecipe(id)))
                    {StockIcon(id);Text(Name(id));}
                ImGui.EndChild();
                if(Button("取消"))ImGui.CloseCurrentPopup();
                Same();
                if(Button("确认移除"))
                {
                    foreach(uint id in kit.Items.Keys.Where(id=>!HasKitRecipe(id)).ToArray())kit.Items.Remove(id);
                    KitChanged();ImGui.CloseCurrentPopup();
                }
                ImGui.EndPopup();
            }
        }
        TripReturn(kit);
        Flow("删除…");if(Button("删除…"))ImGui.OpenPopup("##deleteKit");
        if(ImGui.BeginPopup("##deleteKit"))
        {
            Text("只删除这份清单，不移动物品。");
            if(Button("确认删除"))
            {
                settings.Kits.Remove(kit);settings.NormalizeProfiles();KitChanged();ImGui.CloseCurrentPopup();ImGui.EndPopup();return;
            }
            ImGui.EndPopup();
        }
        ImGui.TextDisabled(settings.Enabled(kit)?"已启用 · 多份清单共享数量，HQ 和 NQ 分别满足":"未启用 · 勾选左侧清单后参与保护和补货");
        if(kit.Items.Count==0)ImGui.TextWrapped("在背包常用、整理预览或查找与备料中，右键物品选择「加入物资清单」。");
        var combined=settings.Enabled(kit)?settings.KitBatch(supplyTree,Info):null;
        foreach(var (id,q) in kit.Items.ToArray())
        {
            ImGui.PushID((int)id);
            ImGui.Separator();
            StockIcon(id,"kit");Text(Name(id));
            ItemGroupPopup(id,"kit");
            Flow("背包设置");
            if(ImGui.SmallButton("背包设置")){EditBagPreference(id);ImGui.PopID();return;}
            if(ImGui.IsItemHovered())ImGui.SetTooltip("查看常用数量、固定位置和满仓偏好。打开不会自动添加常用。");
            if(settings.Rules.ContainsKey(id) || settings.Handy.Contains(id))
            {
                string label=BagSourceText(settings.Rules.GetValueOrDefault(id),null,settings.Handy.Contains(id));
                Flow(label);ImGui.TextDisabled(label);
            }
            KitDemand(id,q,combined);
            int total=q.Total,grade=q.Hq==total?1:q.Nq==total?2:q.Hq+q.Nq>0?3:0;
            ImGui.AlignTextToFramePadding();ImGui.TextDisabled("本单数量");Same();
            ImGui.SetNextItemWidth(134*Scale);
            bool edit=ImGui.InputInt("##amount",ref total);
            Same();ImGui.SetNextItemWidth(111*Scale);
            edit|=ImGui.Combo("##grade",ref grade,KitGrades,grade==3?4:3);
            if(edit)
            {
                total=Math.Clamp(total,1,999999);
                int h=grade==3?(int)Math.Round((double)q.Hq*total/q.Total):grade==1?total:0;
                kit.Items[id]=new(total,h,grade==3?total-h:grade==2?total:0);
                KitChanged();
            }
            if(grade==3){Same();Text($"HQ {q.Hq} / NQ {q.Nq}");}
            if(HasKitRecipe(id))
            {
                Flow("查看配方");if(ImGui.SmallButton("查看配方"))LookUp(id);
            }
            else {Flow("无配方");ImGui.TextDisabled("无配方");}
            Flow("移除");if(ImGui.SmallButton("移除")){kit.Items.Remove(id);KitChanged();}
            ImGui.PopID();
        }
    }
    private void FoodKitDetail()
    {
        Text("常用食药");
        ImGui.TextWrapped("与背包常用共用数量和品质。勾选后按保留数量补齐，设为 0 只保留现有数量。取消勾选不会删除常用规则。");
        var ids=settings.Rules.Keys.Where(id=>settings.FoodRule(id,Info)).ToArray();
        var combined=settings.UseFood?settings.KitBatch(supplyTree,Info):null;
        if(ids.Length==0)Hint("在库存中将食物或药品设为常用，即会出现在这里。");
        foreach(uint id in ids)
        {
            var rule=settings.Rules[id];
            ImGui.PushID((int)id);ImGui.Separator();StockIcon(id);
            if(Button(Name(id))){LookUp(id);ImGui.PopID();return;}
            Flow("背包设置");
            if(ImGui.SmallButton("背包设置")){EditBagPreference(id);ImGui.PopID();return;}
            Flow(200*Scale);
            int n=rule.Amount;
            ImGui.SetNextItemWidth(125*Scale);
            if(ImGui.InputInt("保留数量",ref n)){settings.Rules[id]=rule with{Amount=Math.Clamp(n,0,999999)};Change();}
            KitDemand(id,new(rule.Amount,rule.Quality==Quality.HqOnly?rule.Amount:0,
                rule.Quality==Quality.NqOnly?rule.Amount:0),combined);
            ImGui.PopID();
        }
    }
    private void KitActions()
    {
        if(kitPreview is {} preview){KitPreviewActions(preview);return;}
        var batch=settings.KitBatch(supplyTree,Info);
        var needs=batch.Pickup!;
        int shortCount=batch.ShortKinds(stockIndex,settings);
        ImGui.AlignTextToFramePadding();
        Text(kitNotice!=""?kitNotice:$"已启用 {settings.Kits.Count(settings.Enabled)+(settings.UseFood?1:0)} 份 · 合计 {needs.Count} 种 · 已读库存不足 {shortCount} 种");
        RightButtons("刷新库存","出发试算",KitButton);
        if(Button("刷新库存")){StartTour();return;}
        Same();ImGui.BeginDisabled(!needs.Keys.Any(settings.CanRefill));
        if(Button("出发试算"))RefillKits(batch,true);
        Same();if(Primary(KitButton))RefillKits(batch);
        ImGui.EndDisabled();
    }
    private string KitButton=>settings.KitAutoCraft?"一键补齐并制作":"补齐启用清单";
    private void RefillKits(RecipeBatch batch,bool review=false)
    {
        if(production!=null || Running || native!=null || ipcRequest?.Active==true || order!=null || demo || sortDialog)return;
        ShowKits();noteMessage="";kitNotice="";
        if(Read(Bag,140) is not {} slots || !Ordered("bag")){kitNotice="背包格位未就绪，请刷新库存。";return;}
        Remember("bag","背包",slots);
        var preview=PrepareDeparture(batch);
        if(preview==null)return;
        if(batch.FromAdvice || review || settings.KitAutoCraft || preview.Block!="" || preview.FinalShort>0 || preview.Uncertain)
        {kitPreview=preview;return;}
        LaunchDeparture(preview,false);
    }
    private void LaunchDeparture(KitPreview preview,bool craft)
    {
        var batch=preview.Batch with{Approval=preview.Limits};
        kitPreview=null;
        if(craft)
        {
            productionResult="";
            production=new(new(batch,new(),new()),false,character,client.TerritoryType){Kit=batch};
        }
        BeginKitPickup(batch);
        if(!Running && noteMessage!=""){kitNotice=noteMessage;toasts.ShowNormal(noteMessage);}
    }
}
