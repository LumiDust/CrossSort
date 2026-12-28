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
    private void TripReturn(SupplyKit kit)
    {
        Flow("归还余量…");
        bool enabled=settings.Enabled(kit);
        ImGui.BeginDisabled(enabled || kit.Items.Count==0 || settings.TransitOnly || demo);
        if(Button("归还余量…"))ImGui.OpenPopup("##tripReturn");
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("先停用该清单和引用它的组合，并勾选背包。仍保留常用、备料和其他清单所需数量。");
        ImGui.SetNextWindowSizeConstraints(default,ImGui.GetIO().DisplaySize*0.85f);
        if(!ImGui.BeginPopup("##tripReturn"))return;
        try
        {
            if(enabled || settings.TransitOnly || demo)return;
            var bag=Read(Bag,140);
            if(bag==null || !Ordered("bag")){Text("等待背包就绪");return;}
            var recent=journal?.ReturnGoal(kit,bag);
            ImGui.BeginDisabled(recent==null);
            bool limited=Primary("只归还本次取回剩余");
            ImGui.EndDisabled();
            if(recent==null)ImGui.TextDisabled("没有可核实的剩余量，或同品质库存已混入。");
            else
            {
                ImGui.TextDisabled("以下为取回余量上限，预览时还会扣除常用和备料等保留量。");
                if(ImGui.BeginChild("##receiptItems",new System.Numerics.Vector2(380*Scale,
                    Math.Min(8,recent.Limits!.Count)*ImGui.GetTextLineHeightWithSpacing()),false))
                    foreach(var (pair,limit) in recent.Limits)
                        Text($"{Name(pair.Item1)} {(pair.Item2?"HQ":"NQ")} · 最多 {limit.Ceiling-limit.Keep}");
                ImGui.EndChild();
            }
            ImGui.Separator();
            bool all=Button("全部可归还余量…");
            ImGui.TextDisabled("包括出发前已有的物品。两种范围都会先预览。");
            if(!limited && !all)return;
            ImGui.CloseCurrentPopup();
            sortChoice.SelectGoal(all?new(Returns:new Dictionary<uint,KitAmount>(kit.Items)):recent!);
            StartReview();
        }
        finally{ImGui.EndPopup();}
    }
}
