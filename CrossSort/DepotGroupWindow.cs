using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private static string FitDepotLabel(string value,float width)
    {
        if(ImGui.CalcTextSize(value).X<=width)return value;
        while(value.Length>0 && ImGui.CalcTextSize(value+"…").X>width)
            value=value[..(char.IsLowSurrogate(value[^1]) && value.Length>1?^2:^1)];
        return value==""?"":value+"…";
    }

    private bool DepotGroup(string key,List<DepotRow> rows,int index,string amount,DepotTree tree,ShelfAnalysis.Row? sample=null)
    {
        var row=rows[index];
        int id=row.Id,parent=settings.ParentOf(id);
        bool separate=parent!=0 && !settings.Classes[id].FollowParent;
        bool active=settings.Active(id);
        bool link=row.Summary || row.Depth>0 && (separate || !tree.Here(id,key));
        var targets=settings.Destinations(id).ToList();
        string target=settings.PrimaryOf(id);
        string? automatic=section==1 && !settings.ManualRoute(id) && !plan.PartialSort && plan.Inbound==null && !MissingScope
            ?plan.AutoHomes?.GetValueOrDefault(ShelfLayout.Section(settings,id)):null;
        bool relocated=automatic!=null && target!="auto" && automatic!=target;
        string label=settings.GroupName(id);
        string right=amount;
        if(link)
        {
            string name=target switch {"auto"=>"自动分配","bird"=>"鸟包",_=>Label(target)};
            if(automatic!=null)name="自动主仓 "+SpaceLabel(automatic);
            right="→ "+name+(targets.Count>1?" +"+(targets.Count-1):"");
            if(target=="auto" && settings.Avoids(id,key))right="本仓已排除";
            if(!active)right+=" · 暂停";
            else if(target!="auto" && !SortsStore(target))right+=" · 未参与";
        }
        else if(targets.Count>1 && row.Depth==0 && targets.Contains(key))
            label=(target==key?"首选  ":$"备{targets.IndexOf(key)}  ")+label;
        bool home=section==1 && key!="auto" && !link && tree.Here(id,key);
        if(home)label=(relocated?"腾位调整  ":settings.Recommended(id)?"推荐  ":"手动  ")+label;
        if(id>=1000)label=(settings.Classes[id].AfterPreset?"补位 · ":"自定义 · ")+label;

        float width=ImGui.GetContentRegionAvail().X;
        float indent=Math.Min(row.Depth*12*Scale,width*0.26f);
        float marker=indent+(row.Branch?26:14)*Scale;
        float icon=sample is {Sample:>0}?ImGui.GetTextLineHeight()+4*Scale:0;
        float left=marker+(icon>0?icon+5*Scale:0);
        float line=ImGui.GetTextLineHeight(),pad=(row.Summary?2:5)*Scale;
        float usable=width-left-6*Scale;
        bool wrap=link && ImGui.CalcTextSize(label).X+ImGui.CalcTextSize(right).X+8*Scale>usable;
        float height=line*(wrap?2:1)+pad*2;
        var p=ImGui.GetCursorScreenPos();
        var end=p+new Vector2(width,height);
        ImGui.PushID(id);
        bool pressed=ImGui.InvisibleButton("group",new Vector2(width,height));
        if(!row.Summary && revealGroup==(key,id)){ImGui.SetScrollHereY(0.42f);revealGroup=default;}
        bool over=ImGui.IsMouseHoveringRect(p,end);
        bool arrow=row.Branch && ImGui.GetMousePos().X<p.X+marker;
        var io=ImGui.GetIO();
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right))
            depotSelection.Context(key,id);
        if(ImGui.IsItemClicked())
        {
            modifiedDepotPress=io.KeyCtrl || io.KeyShift;
            if(arrow && !modifiedDepotPress)
            {
                if(!openDepotGroups.Add((key,id)))openDepotGroups.Remove((key,id));
                movingGroup=0;
            }
            // A quick press just after Ctrl/Shift selection can be reported
            // as a double click. Keep the selected set ready to drag.
            else if(section!=1 && !modifiedDepotPress && depotSelection.Count<=1 && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                movingGroup=0;OpenClass(id);largePreview=true;
            }
            else
            {
                movingGroup=depotSelection.Press(key,rows,index,io.KeyCtrl,io.KeyShift)?id:0;
                movingFrom=key;draggingGroup=false;
            }
        }
        if(pressed && !modifiedDepotPress && !draggingGroup && movingGroup==id && movingFrom==key)
        {
            depotSelection.Single(key,id);
            if(section==1 && !row.Summary)ImGui.OpenPopup("group-actions");
            if(row.Summary)
            {
                for(int ancestor=parent;ancestor!=0;ancestor=settings.ParentOf(ancestor))
                    openDepotGroups.Add((key,ancestor));
                revealGroup=(key,id);
            }
        }
        if(ImGui.IsItemVisible())
        {
            var pen=ImGui.GetWindowDrawList();
            uint accent=ImGui.GetColorU32(active?Aqua:Rgb(colors.Muted));
            uint text=ImGui.GetColorU32(active?ImGuiCol.Text:ImGuiCol.TextDisabled);
            uint muted=ImGui.GetColorU32(ImGuiCol.TextDisabled);
            if(depotSelection.Contains(id))
            {
                pen.AddRectFilled(p,end,ImGui.GetColorU32(Rgb(colors.Active) with {W=over?0.78f:0.53f}),4*Scale);
                pen.AddRect(p,end,ImGui.GetColorU32(Gold),4*Scale,ImDrawFlags.None,1.2f*Scale);
            }
            else if(over)pen.AddRectFilled(p,end,ImGui.GetColorU32(Rgb(colors.Field)),4*Scale);
            InsertTarget(key,rows,index,p,end);
            if(row.Depth>0)
            {
                float x=p.X+indent-6*Scale;
                pen.AddLine(new(x,p.Y),new(x,end.Y),ImGui.GetColorU32(Rgb(colors.Edge)),Scale);
            }
            float y=p.Y+pad+line/2;
            if(row.Branch)
            {
                var c=new Vector2(p.X+indent+11*Scale,y);
                var color=over && arrow?accent:text;
                if(row.Open)pen.AddTriangleFilled(c+new Vector2(-5,-3)*Scale,c+new Vector2(5,-3)*Scale,
                    c+new Vector2(0,3)*Scale,color);
                else pen.AddTriangleFilled(c+new Vector2(-3,-5)*Scale,c+new Vector2(-3,5)*Scale,
                    c+new Vector2(3,0)*Scale,color);
            }
            if(icon>0)PlacementIcon(sample!.Sample,new(p.X+marker,y-icon/2),icon);
            float mark=p.X+marker-7*Scale;
            if(separate)pen.AddCircleFilled(new(mark,y),3*Scale,accent);
            else pen.AddRectFilled(new(mark,y-line*0.44f),new(mark+3*Scale,y+line*0.44f),
                ImGui.GetColorU32(Rgb(Stripes[id%Stripes.Length])),2);
            right=FitDepotLabel(right,wrap?usable:Math.Max(0,usable-28*Scale));
            float tail=ImGui.CalcTextSize(right).X;
            label=FitDepotLabel(label,usable-(wrap || right==""?0:tail+6*Scale));
            pen.AddText(new(p.X+left,p.Y+pad),home?ImGui.GetColorU32(settings.Recommended(id)?Aqua:Gold):row.Summary?accent:text,label);
            if(right!="")pen.AddText(new(wrap?p.X+left:end.X-tail-6*Scale,p.Y+pad+(wrap?line:0)),
                link?accent:muted,right);
        }

        if(ImGui.IsItemHovered() && movingGroup==0)
        {
            ImGui.BeginTooltip();
            ImGui.TextColored(Gold,settings.GroupPath(id)+(active?"":"  ·  已停用"));
            string route=automatic!=null?"自动主仓 "+SpaceLabel(automatic):
                targets.Count==0?"自动分配":string.Join(" → ",targets.Select(k=>Label(k)+(SortsStore(k)?"":"（未参与）")));
            Text(automatic!=null?route:(separate?"单独指定   ":parent!=0?"跟随上级   ":"仓库顺序   ")+route);
            if(relocated)Hint("原推荐 "+SpaceLabel(target)+"，本次为集中同类调整，未改动保存的规则。");
            if(!MissingScope)
                foreach(var (dest,items) in plan.Result)
                {
                    int n=tree.Counts(items).GetValueOrDefault(id);
                    if(n>0)Text($"{Label(dest)}    {n} 格");
                }
            if(row.Summary)Hint("点击展开到此子组，也可直接拖动更换仓库");
            else if(row.Branch)Hint("点击箭头"+(row.Open?"收起":"展开")+"子组，拖动名称更换首选仓库");
            else Hint("拖动更换首选仓库");
            if(separate && targets.Count<=1)ImGui.TextDisabled("拖回上级首选仓可恢复跟随");
            ImGui.TextDisabled("Ctrl 多选   Shift 在本仓连选   右键设置去向");
            if(depotSelection.Count>1 && depotSelection.Contains(id))
                ImGui.TextColored(Aqua,$"拖动或右键将同时处理已选的 {depotSelection.Count} 组");
            else ImGui.TextDisabled(section==1?"单击编辑分类、调整去向或移出本仓":"双击查看物品");
            ImGui.EndTooltip();
        }
        if(ImGui.BeginPopupContextItem("group-actions"))
        {
            if(depotSelection.Count>1 && depotSelection.Contains(id))
            {
                DepotBatchMenu();
                ImGui.EndPopup();ImGui.PopID();return over;
            }
            ImGui.TextColored(Gold,settings.GroupPath(id));
            if(key!="auto" && !row.Summary)
            {
                if(!settings.Avoids(id,key))
                {
                    if(ImGui.MenuItem("移出本仓，今后不放入"))ToggleShelfExclusion(id,key,true);
                }
                else if(settings.RouteOwner(id)==id)
                {
                    if(ImGui.MenuItem("已排除 · 恢复本仓接收"))ToggleShelfExclusion(id,key,false);
                }
                else ImGui.TextDisabled("跟随上级排除本仓");
            }
            GroupMenu(id);
            if(ImGui.MenuItem("编辑分类组"))EditShelfGroup(id);
            if(sample is {Sample:>0} && ImGui.MenuItem("查看物品格位"))OpenShelf(key,sample.Sample);
            if(key!="auto" && !row.Summary)
            {
                if((settings.PrimaryOf(id)!=key || settings.Recommended(id)) && ImGui.MenuItem("设为本仓首选"))SaveGroupHome(id,key);
                if(settings.Assigned(id,key) && ImGui.MenuItem("取消本仓指定，允许自动分配"))
                {
                    settings.SetDestinations(id,settings.Destinations(id).Where(k=>k!=key));
                    Change();
                }
            }
            if(!row.Summary)
            {
                var peers=Peers(settings,rows,row).ToList();
                int at=peers.IndexOf(id);
                void Shift(int offset)
                {
                    peers.RemoveAt(at);peers.Insert(at+offset,id);
                    settings.SetLocalRows(key,peers);Change();
                }
                if(at>0 && ImGui.MenuItem("提高本仓优先级"))Shift(-1);
                if(at>=0 && at+1<peers.Count && ImGui.MenuItem("降低本仓优先级"))Shift(1);
            }
            ImGui.Separator();DestinationMenu(id);ImGui.EndPopup();
        }
        ImGui.PopID();
        return over;
    }
}
