using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private KitProfile? tripEditor;
    private string tripTitle="";
    private void ProfileChanges(KitProfile? next)
    {
        if(!ImGui.IsItemHovered())return;
        List<string> added=[],removed=[];
        void Compare(string title,bool before,bool after)
        {
            if(before!=after)(after?added:removed).Add(title);
        }
        Compare("常用食药",settings.UseFood,settings.FoodKitActive || next?.Food==true);
        foreach(var k in settings.Kits)
            Compare(k.Name,settings.Enabled(k),k.Active || next?.Lists.Contains(k.Id)==true);
        static string Names(List<string> list)=>string.Join("、",list.Take(4))+(list.Count>4?$" 等 {list.Count} 份":"");
        var lines=new List<string>();
        if(added.Count>0)lines.Add("启用 · "+Names(added));
        if(removed.Count>0)lines.Add("停用 · "+Names(removed));
        if(lines.Count==0)lines.Add("启用的清单不变");
        lines.Add(next is {Space:>0}?$"背包整理预留 {next.Space} 格":"沿用整理留空设置");
        lines.Add("保留手动勾选，切换时不会移动物品。");
        ImGui.SetTooltip(string.Join("\n",lines));
    }
    private void DrawTripSelector()
    {
        var current=settings.Trip;
        ImGui.SetNextItemWidth(195*Scale);
        if(ImGui.BeginCombo("##trip",current==null?"手动勾选":"组合 · "+current.Name))
        {
            if(ImGui.Selectable("仅手动勾选",current==null)){settings.ActiveProfile=Guid.Empty;KitChanged();}
            ProfileChanges(null);
            foreach(var p in settings.Profiles)
            {
                bool valid=settings.Complete(p);
                ImGui.BeginDisabled(!valid);
                if(ImGui.Selectable(p.Name+(valid?"":" · 清单已删除")+"###"+p.Id,p==current))
                {settings.ActiveProfile=p.Id;KitChanged();}
                if(valid)ProfileChanges(p);
                ImGui.EndDisabled();
            }
            ImGui.EndCombo();
        }
        Flow("管理组合");
        if(Button("管理组合")){tripEditor=null;ImGui.OpenPopup("##profiles");}
        if(current!=null)
        {
            Flow("叠加手动勾选");
            Hint("叠加手动勾选"+(current.Space>0?$" · 背包整理留 {current.Space} 格":""));
        }
        ImGui.SetNextWindowSizeConstraints(default,ImGui.GetIO().DisplaySize*0.85f);
        if(ImGui.BeginPopup("##profiles"))
        {
            try{DrawProfiles();}
            finally{ImGui.EndPopup();}
        }
        ImGui.Separator();
    }
    private void DrawProfiles()
    {
        if(tripEditor==null)
        {
            if(Button("用当前选择新建组合"))
            {
                tripEditor=new(){Food=settings.UseFood,Lists=settings.Kits.Where(settings.Enabled).Select(k=>k.Id).ToHashSet()};
                tripTitle="组合 "+(settings.Profiles.Count+1);
            }
            ImGui.TextDisabled("组合额外启用清单，手动勾选始终保留。");
            foreach(var p in settings.Profiles)
            {
                if(!ImGui.Selectable(p.Name+(settings.Complete(p)?"":" · 缺少清单，请编辑")+"###edit"+p.Id))continue;
                tripEditor=new(){Id=p.Id,Name=p.Name,Food=p.Food,Space=p.Space,
                    Lists=settings.Kits.Where(k=>p.Lists.Contains(k.Id)).Select(k=>k.Id).ToHashSet()};
                tripTitle=p.Name;
            }
            return;
        }
        var edit=tripEditor;
        int index=settings.Profiles.FindIndex(p=>p.Id==edit.Id);
        ImGui.SetNextItemWidth(240*Scale);
        ImGui.InputText("组合名",ref tripTitle,48);
        int space=edit.Space;
        ImGui.SetNextItemWidth(112*Scale);
        if(ImGui.InputInt("预留空格 · 0 沿用整理设置",ref space))edit.Space=Math.Clamp(space,0,140);
        if(ImGui.BeginChild("##selectLists",new System.Numerics.Vector2(348*Scale,Math.Min(9,settings.Kits.Count+2)*ImGui.GetFrameHeightWithSpacing()),false))
        {
            bool food=edit.Food;
            if(ImGui.Checkbox("常用食药",ref food))edit.Food=food;
            foreach(var k in settings.Kits)
            {
                bool selected=edit.Lists.Contains(k.Id);
                if(ImGui.Checkbox(k.Name+"###"+k.Id,ref selected))
                {if(selected)edit.Lists.Add(k.Id);else edit.Lists.Remove(k.Id);}
            }
        }
        ImGui.EndChild();
        if(Button("返回"))tripEditor=null;
        Same();ImGui.BeginDisabled(!settings.Complete(edit) || string.IsNullOrWhiteSpace(tripTitle) ||
            settings.Profiles.Any(p=>p.Id!=edit.Id && p.Name==tripTitle.Trim()));
        if(Primary("保存并选用"))
        {
            edit.Name=tripTitle.Trim();
            if(index<0)settings.Profiles.Add(edit);else settings.Profiles[index]=edit;
            settings.ActiveProfile=edit.Id;tripEditor=null;KitChanged();ImGui.CloseCurrentPopup();
        }
        ImGui.EndDisabled();
        if(index<0)return;
        Same();if(Button("删除组合…"))ImGui.OpenPopup("##deleteProfile");
        if(ImGui.BeginPopup("##deleteProfile"))
        {
            Text("原清单和手动勾选会保留。");
            if(Button("确认删除组合"))
            {
                settings.Profiles.RemoveAt(index);
                if(settings.ActiveProfile==edit.Id)settings.ActiveProfile=Guid.Empty;
                tripEditor=null;KitChanged();ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
    }
    private TripReturnDraft? returnDraft;
    private bool returnTogether,returnWhole;
    private void DrawReturnRows(TripReturnDraft draft)
    {
        var when=draft.Rows.Max(x=>x.Receipt.At).ToLocalTime();
        Text($"取货时间 {when:MM-dd HH:mm}  ·  已选 {draft.Selected.Count} / {draft.Rows.Count} 项");
        Flow("全选可还");
        if(ImGui.SmallButton("全选可还"))draft.Selected.UnionWith(draft.Rows.Where(r=>r.Amount>0).Select(r=>r.Key));
        Same();if(ImGui.SmallButton("清空"))draft.Selected.Clear();
        var height=(Math.Min(8,draft.Rows.Count)+1.4f)*ImGui.GetFrameHeightWithSpacing();
        if(!ImGui.BeginTable("##tripItems",7,ImGuiTableFlags.ScrollY|ImGuiTableFlags.ScrollX|ImGuiTableFlags.RowBg|
            ImGuiTableFlags.BordersInnerH,new System.Numerics.Vector2(0,height)))return;
        try
        {
            ImGui.TableSetupScrollFreeze(1,1);
            ImGui.TableSetupColumn("选",ImGuiTableColumnFlags.WidthFixed,32*Scale);
            ImGui.TableSetupColumn("物品及品质",ImGuiTableColumnFlags.WidthFixed,200*Scale);
            foreach(var label in new[]{"出发前","实取","现有","可还"})
                ImGui.TableSetupColumn(label,ImGuiTableColumnFlags.WidthFixed,65*Scale);
            ImGui.TableSetupColumn("说明",ImGuiTableColumnFlags.WidthFixed,100*Scale);
            ImGui.TableHeadersRow();
            foreach(var row in draft.Rows)
            {
                var r=row.Receipt;
                ImGui.TableNextRow();ImGui.TableNextColumn();
                bool selected=draft.Selected.Contains(row.Key);
                ImGui.BeginDisabled(row.Amount==0);
                if(ImGui.Checkbox($"##return{r.Id}-{r.Hq}",ref selected))
                {
                    if(selected)draft.Selected.Add(row.Key);else draft.Selected.Remove(row.Key);
                }
                ImGui.EndDisabled();
                ImGui.TableNextColumn();StockIcon(r.Id);Text($"{(r.Hq?"HQ":"NQ")}  {Name(r.Id)}");
                ImGui.TableNextColumn();NumericCell($"{r.Before:N0}");
                ImGui.TableNextColumn();NumericCell(r.Taken>0?$"{r.Taken:N0}":"—");
                ImGui.TableNextColumn();NumericCell($"{row.Current:N0}");
                ImGui.TableNextColumn();NumericCell($"{row.Amount:N0}",row.Amount>0?Aqua:Amber);
                ImGui.TableNextColumn();ImGui.TextDisabled(row.Reason);
            }
        }
        finally{ImGui.EndTable();}
    }

    private void TripReturn(SupplyKit kit)
    {
        Flow("归还余量…");
        bool enabled=settings.Enabled(kit);
        ImGui.BeginDisabled(enabled || kit.Items.Count==0 || settings.TransitOnly || demo);
        if(Button("归还余量…")){returnDraft=null;returnTogether=returnWhole=false;ImGui.OpenPopup("##tripReturn");}
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("先停用该清单和引用它的组合，并勾选背包。仍保留常用、备料和其他清单所需数量。");
        ImGui.SetNextWindowSizeConstraints(default,ImGui.GetIO().DisplaySize*0.85f);
        ImGui.SetNextWindowSize(new System.Numerics.Vector2(Math.Min(690*Scale,ImGui.GetIO().DisplaySize.X*0.85f),0),ImGuiCond.Always);
        if(!ImGui.BeginPopup("##tripReturn"))return;
        try
        {
            if(enabled || settings.TransitOnly || demo)return;
            var bag=Read(Bag,140);
            if(bag==null || !Ordered("bag")){Text("等待背包就绪");return;}
            if(ImGui.RadioButton("本次取回剩余",!returnWhole))returnWhole=false;
            Same();
            if(ImGui.RadioButton("本单全部余量",returnWhole))returnWhole=true;
            ImGui.Separator();
            if(returnWhole)
            {
                ImGui.TextWrapped("包括出发前已有的物品。只处理当前清单，仍保留常用、备料和其他已启用清单所需的数量。");
                if(Primary("预览整单归还"))
                {
                    ImGui.CloseCurrentPopup();
                    sortChoice.SelectGoal(new(Returns:new Dictionary<uint,KitAmount>(kit.Items)));
                    StartReview();
                }
                return;
            }
            if(journal!=null && journal.Owner==character && character==player.ContentId)
            {
                if(returnDraft==null || returnDraft.Revision!=journal.Revision || !returnDraft.Bag.SequenceEqual(bag))
                {
                    var previous=returnDraft;
                    returnDraft=new(journal,kit,settings,bag,supplyTree,returnTogether);
                    if(previous!=null)
                    {
                        if(previous.Run==returnDraft.Run)returnDraft.Selected.IntersectWith(previous.Selected);
                        else returnDraft.Selected.Clear();
                    }
                }
                if(returnDraft.HasOthers && ImGui.Checkbox("包含同次取货的其他已停用清单",ref returnTogether))
                {
                    var previous=returnDraft;
                    returnDraft=new(journal,kit,settings,bag,supplyTree,returnTogether);
                    foreach(var row in previous.Rows)
                        if(!previous.Selected.Contains(row.Key))returnDraft.Selected.Remove(row.Key);
                }
            }
            else returnDraft=null;
            if(returnDraft is {Rows.Count:>0} draft)
            {
                DrawReturnRows(draft);
                ImGui.TextWrapped("可还数量已扣除原有库存、常用、备料和其他清单保留量。实际去向与仓位在下一步核对。");
            }
            else ImGui.TextDisabled("该清单没有匹配的近期取货记录。");
            if(supplyTree.Error!="")ImGui.TextWrapped(supplyTree.Error);
            ImGui.Separator();
            ImGui.BeginDisabled(returnDraft==null || returnDraft.Selected.Count==0);
            bool limited=Primary("预览归还所选");
            ImGui.EndDisabled();
            var recent=limited?returnDraft?.SelectedGoal():null;
            if(recent==null)return;
            ImGui.CloseCurrentPopup();
            sortChoice.SelectGoal(recent);
            StartReview();
        }
        finally{ImGui.EndPopup();}
    }
}
