using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private string SpaceLabel(string key)=>key=="bird"?"鸟包":Label(key);

    private void DrawSpaceReport(List<Store> scope)
    {
        ImGui.SetNextItemWidth(174*Scale);
        ImGui.InputTextWithHint("##filterSpace","物品名或 ID",ref spaceFilter,70);
        if(compareSpacePlan)
        {
            Same();ImGui.Checkbox("只看理论可省格",ref onlySaving);
        }
        var visible=analysis.Where(r=>(compareSpacePlan && !onlySaving || r.Potential>0) &&
            (spaceFilter=="" || Name(r.Id).Contains(spaceFilter,StringComparison.OrdinalIgnoreCase) ||
            r.Id.ToString().Contains(spaceFilter))).ToArray();
        if(!compareSpacePlan)MergeToolbar(scope,visible);

        // The trial is display-only. The footer submits explicitly checked keys only.
        var projection=plan;
        if(!compareSpacePlan)
        {
            projection=mergeEstimate??(mergeTrial??=MergePlanner.Build(scope,
                analysis.Where(r=>r.Potential>0).ToDictionary(r=>new MergeKey(r.Id,r.Hq),_=>mergeDefault),
                settings,supplyTree,deposits.Keys,Name));
        }
        if(spaceBreakdown==null || !ReferenceEquals(spaceBreakdown.Source,projection))
            spaceBreakdown=new(scope,projection);
        var report=spaceBreakdown;
        var displayed=scope.Where(s=>SortsStore(s.Key)).ToList();
        if(displayed.Count==0){Hint("请先在整理预览勾选雇员或鸟包。");return;}
        int free=displayed.Sum(s=>s.Slots.Count(x=>x==null));
        int saved=displayed.Sum(s=>report.FreeChange(s.Key));
        string mode=compareSpacePlan?"当前方案":mergePicks.Count==0?"全部候选":"已选合堆";
        ImGui.TextColored(saved<0?Amber:Aqua,$"{mode}    空位 {free} → {free+saved}    "+
            (saved>=0?$"省 {saved} 格":$"多占 {-saved} 格"));
        Flow(265*Scale);ImGui.TextDisabled("各仓数量  当前 → 预计    — 表示没有库存");
        if(scope.Any(s=>s.Cached)){Flow(150*Scale);ImGui.TextColored(Gold,"含缓存，执行时核对");}
        if(projection.Warnings.FirstOrDefault()?.StartsWith("预览未应用")==true)
            ImGui.TextWrapped(projection.Warnings[0]);
        ImGui.Separator();
        if(visible.Length==0)
        {
            ImGui.TextDisabled(spaceFilter!=""?"没有符合搜索条件的物品":compareSpacePlan?"没有符合条件的物品":"没有可节省格位的同品质物品");
            return;
        }
        DrawSpaceTable(displayed,visible,report);
    }

    private void DrawSpaceHeaders(List<Store> scope,int leading,SpaceRow[] visible)
    {
        ImGui.PushStyleColor(ImGuiCol.TableHeaderBg,Rgb(colors.Field));
        ImGui.TableNextRow(ImGuiTableRowFlags.Headers);
        for(int column=0;column<leading+scope.Count;column++)
        {
            if(!ImGui.TableNextColumn())continue;
            ImGui.TableHeader(ImGui.TableGetColumnName());
            if(compareSpacePlan || column<leading)continue;
            string target=scope[column-leading].Key;
            if(target=="bag")continue;
            if(ImGui.IsItemClicked(ImGuiMouseButton.Right))SetMergeTarget(target);
            if(!ImGui.IsItemHovered())continue;
            if(mergePicks.Count==0)ImGui.SetTooltip("先勾选物品，再右键此表头批量指定去向。");
            else
            {
                int hidden=mergePicks.Count-visible.Count(r=>mergePicks.ContainsKey(new(r.Id,r.Hq)));
                var suffix=hidden>0?$"（含筛选隐藏的 {hidden} 项）":"";
                ImGui.SetTooltip($"右键将已选 {mergePicks.Count} 项{suffix}的合堆目标设为「{SpaceLabel(target)}」。\n仅更新预览，确认后才移动。");
            }
        }
        ImGui.PopStyleColor();
    }

    private void DrawSpaceQuantity(MergeKey key,string warehouse,SpaceQuantity q,MergePlan? merge)
    {
        float width=ImGui.GetContentRegionAvail().X;
        string label=q.Display;
        bool wrap=q.Before!=q.After && ImGui.CalcTextSize(label).X>width;
        if(wrap)label=$"{q.Before}\n→ {q.After}";
        var color=q.After>q.Before?Aqua:q.After<q.Before?Amber:Rgb(q.Before==0?colors.Muted:colors.Ink);
        if(compareSpacePlan || warehouse=="bag")
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(color,label);
            return;
        }

        // Use a stable, quality-specific ID even if a target is empty or its count changes.
        bool assigned=mergePicks.GetValueOrDefault(key)==warehouse;
        bool blocked=assigned && merge?.Targets.GetValueOrDefault(key)!=warehouse;
        var size=new Vector2(Math.Max(1,width),wrap?2*ImGui.GetTextLineHeight():ImGui.GetFrameHeight());
        ImGui.PushStyleColor(ImGuiCol.Text,color);
        ImGui.PushStyleVar(ImGuiStyleVar.SelectableTextAlign,new Vector2(0.5f,0.5f));
        bool clicked=ImGui.Selectable($"{label}###amount{key.Id}{key.Grade}_{warehouse}",assigned,
            ImGuiSelectableFlags.DontClosePopups,size);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        if(clicked)SetMergeTarget(warehouse,key);
        if(assigned)
        {
            var padding=new Vector2(2*Scale);
            ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin()+padding,ImGui.GetItemRectMax()-padding,
                ImGui.GetColorU32(blocked?Amber:Aqua),4,ImDrawFlags.None,1.5f*Scale);
        }
        if(ImGui.IsItemHovered())ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
    }

    private void DrawSpaceTable(List<Store> scope,SpaceRow[] visible,SpaceBreakdown report)
    {
        var merge=report.Source.Merge;
        float width=ImGui.GetContentRegionAvail().X;
        bool compact=width<(550+scope.Count*100)*Scale;
        float targetWidth=Math.Max((compact?116:144)*Scale,scope.Max(s=>ImGui.CalcTextSize("自动 · "+SpaceLabel(s.Key)).X)
            +ImGui.GetFrameHeight()+2*ImGui.GetStyle().FramePadding.X);
        float nameWidth=(compact?149:205)*Scale;
        float changeWidth=(compact?86:126)*Scale;
        float pickWidth=compareSpacePlan?0:(compact?32:38)*Scale;
        int leading=compareSpacePlan?3:4;
        float padding=2*ImGui.GetStyle().CellPadding.X*(leading+scope.Count)+ImGui.GetStyle().ScrollbarSize+6*Scale;
        float StoreWidth(Store s)=>Math.Max((compact?57:88)*Scale,ImGui.CalcTextSize(SpaceLabel(s.Key)).X+6*Scale);
        float spare=Math.Max(0,width-padding-nameWidth-changeWidth-targetWidth-pickWidth-scope.Sum(StoreWidth));
        nameWidth+=spare*0.25f;
        float extra=spare*0.75f/scope.Count;
        const ImGuiTableColumnFlags fixedWidth=ImGuiTableColumnFlags.WidthFixed;
        var options=ImGuiTableFlags.ScrollX|ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|
            ImGuiTableFlags.BordersInnerV|ImGuiTableFlags.SizingFixedFit|ImGuiTableFlags.NoSavedSettings;
        if(!ImGui.BeginTable(compareSpacePlan?"##planRows":"##mergeRows",leading+scope.Count,options))return;
        try
        {
            if(!compareSpacePlan)ImGui.TableSetupColumn("选择",fixedWidth,pickWidth);
            ImGui.TableSetupColumn("物品及品质",fixedWidth,nameWidth);
            ImGui.TableSetupColumn(compareSpacePlan?"去向":"合并到",fixedWidth,targetWidth);
            ImGui.TableSetupColumn(compact?"占格 / 净省":"占格变化 / 净省",fixedWidth,changeWidth);
            foreach(var store in scope)
            {
                var title=SpaceLabel(store.Key);
                float cellWidth=StoreWidth(store)+extra;
                ImGui.TableSetupColumn(title+"###store"+store.Key,fixedWidth,cellWidth);
            }
            ImGui.TableSetupScrollFreeze(width>targetWidth+555*Scale?leading:leading-2,2);
            DrawSpaceHeaders(scope,leading,visible);
            ImGui.TableNextRow();
            if(!compareSpacePlan)ImGui.TableNextColumn();
            ImGui.TableNextColumn();ImGui.TextDisabled("各仓空位变化");
            ImGui.TableNextColumn();ImGui.TableNextColumn();
            foreach(var store in scope)
            {
                ImGui.TableNextColumn();
                int delta=report.FreeChange(store.Key);
                if(delta==0)ImGui.TextDisabled("不变");
                else ImGui.TextColored(delta>0?Aqua:Amber,$"{delta:+0;-0} 格");
            }
            foreach(var row in visible)
            {
                var key=new MergeKey(row.Id,row.Hq);
                string id=$"{key.Id}{key.Grade}";
                bool picked=mergePicks.ContainsKey(key);
                ImGui.TableNextRow();
                if(!compareSpacePlan)
                {
                    ImGui.TableNextColumn();
                    if(ImGui.Checkbox("##pick"+id,ref picked))
                    {
                        if(picked)mergePicks[key]=mergeDefault;else mergePicks.Remove(key);
                        mergeEstimate=null;
                    }
                }
                ImGui.TableNextColumn();StockIcon(row.Id,key.Grade);
                if(ImGui.Selectable($"{key.Grade}  {Name(row.Id)}###spot{id}"))
                {
                    Navigate(0);view=row.Locations[0];search=row.Id.ToString();
                    int i=Array.FindIndex(previewStores[view].Slots,s=>s?.Id==row.Id && s.Hq==row.Hq);
                    Select(row.Id,i);page=i/35;changesOnly=false;return;
                }
                if(ImGui.IsItemHovered())ImGui.SetTooltip($"{Name(row.Id)}  {key.Grade}  ·  点击定位到整理预览，右键加入自定义分组");
                ItemGroupPopup(row.Id,key.Grade);
                ImGui.TableNextColumn();
                if(compareSpacePlan)
                {
                    var receiving=scope.Where(s=>{var q=report.Quantity(key,s.Key);return q.After>q.Before;})
                        .Select(s=>SpaceLabel(s.Key)).ToArray();
                    ImGui.TextWrapped(receiving.Length==0?"仓内调整":string.Join("、",receiving));
                }
                else
                {
                    if(MergeDestination(id,mergePicks.GetValueOrDefault(key,mergeDefault),scope,
                        out var next,merge?.Targets.GetValueOrDefault(key),targetWidth))
                        SetMergeTarget(next,key);
                    if(merge?.Skipped.GetValueOrDefault(key) is {} reason)
                    {
                        ImGui.PushStyleColor(ImGuiCol.Text,Amber);
                        ImGui.TextWrapped("跳过 · "+reason);
                        ImGui.PopStyleColor();
                    }
                }
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                int saved=report.Saved(key);
                Text($"{row.Before} → {row.Before-saved}");
                if(!compact)Same();
                if(saved==0)ImGui.TextDisabled("0 格");
                else ImGui.TextColored(saved>0?Aqua:Amber,saved>0?$"省 {saved} 格":$"多占 {-saved} 格");
                foreach(var store in scope)
                {
                    if(!ImGui.TableNextColumn())continue;
                    DrawSpaceQuantity(key,store.Key,report.Quantity(key,store.Key),merge);
                }
            }
        }
        finally {ImGui.EndTable();}
    }
}
