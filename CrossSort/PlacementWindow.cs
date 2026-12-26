using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;

namespace CrossSort;

public sealed partial class Plugin
{
    private int placementId;
    private bool showEmptyPins;
    private void PlacementView(Distribution d,string[] stores)
    {
        var available=d.Pinned.Where(p=>boardStore=="" || p.Target==boardStore)
            .OrderBy(p=>Array.IndexOf(stores,p.Target)).ToArray();
        int empty=available.Count(p=>p.Slots==0);
        var visible=available.Where(p=>p.Slots!=0 || !d.Ready || showEmptyPins).ToArray();
        var split=Panes(237,360,350,0.32f);
        if(Panel("##pinned",split.Stacked?0:split.Width,split.Height))
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Gold,"指定存放  "+visible.Length);
            if(boardStore!="")
            {
                Flow(SpaceLabel(boardStore)+" ×");
                if(ImGui.SmallButton(SpaceLabel(boardStore)+" ×"))ChangeBoardTab(0);
            }
            ImGui.Separator();
            if(!visible.Any(p=>p.Id==placementId))placementId=visible.FirstOrDefault()?.Id??0;
            var rows=visible.Select(p=>new DepotRow(p.Id,0,false,false,false)).ToList();
            for(int i=0;i<visible.Length;i++)
            {
                var pin=visible[i];
                if(i==0 || pin.Target!=visible[i-1].Target)
                {
                    if(i>0)ImGui.Spacing();
                    bool active=SortsStore(pin.Target);
                    ImGui.TextColored(active?Aqua:Amber,SpaceLabel(pin.Target)+(active?"":"  ·  未参与"));
                }
                PlacementRow(pin,rows,i,d.Ready);
            }
            if(visible.Length==0)ImGui.TextWrapped(boardStore==""?"尚未指定存放物品。":"没有优先放在这里的物品。");
            if(empty>0 && d.Ready)
            {
                ImGui.Spacing();
                if(ImGui.SmallButton(showEmptyPins?"收起暂无物品的指定":$"查看暂无物品的指定  {empty}"))
                {showEmptyPins=!showEmptyPins;ClearDepotSelection();}
            }
            if(visible.Length!=0)
            {
                ImGui.Spacing();
                if(depotSelection.Count>1){ImGui.TextColored(Aqua,"多选");DepotSelectionBar();}
                else ImGui.TextDisabled("Ctrl 多选 · 拖到上方仓库改去向");
            }
        }
        EndPanel();
        if(!InRoutes || dirty)return;
        if(!split.Stacked)Same();
        var selectedPin=visible.FirstOrDefault(p=>p.Id==placementId)??visible.FirstOrDefault();
        if(Panel("##placedItems",0,split.Detail))
        {
            if(selectedPin==null)
            {
                ImGui.TextColored(Aqua,boardStore==""?"按同类和空位自动安排":"优先放入"+SpaceLabel(boardStore));
                ImGui.TextWrapped(boardStore==""?"只需指定想放在一起的物品。比如选中成品染剂和绝武，再选鸟包。":"选择一个用途，或点上方「按用途选物品」搜索物品。");
                ImGui.Spacing();
                PurposeShortcuts(null);
            }
            else
            {
                placementId=selectedPin.Id;
                PlacementDetail(selectedPin,d.Ready);
            }
        }
        EndPanel();
    }

    private void PlacementIcon(uint id,Vector2 at,float size)
    {
        if(id==0 || Info(id).Icon==0)return;
        var image=textures.GetFromGameIcon(new GameIconLookup(Info(id).Icon,false,true)).GetWrapOrEmpty();
        ImGui.GetWindowDrawList().AddImage(image.Handle,at,at+new Vector2(size));
    }
    private void PlacementRow(Distribution.Placement pin,List<DepotRow> rows,int index,bool ready)
    {
        int id=pin.Id;
        ImGui.PushID(id);
        var at=ImGui.GetCursorScreenPos();
        float width=ImGui.GetContentRegionAvail().X,line=ImGui.GetTextLineHeight(),size=line*2+4*Scale;
        var box=new Vector2(width,size+12*Scale);
        bool press=ImGui.InvisibleButton("##pin",box);
        bool hover=ImGui.IsItemHovered();
        if(ImGui.IsItemClicked())
        {
            var io=ImGui.GetIO();
            modifiedDepotPress=io.KeyCtrl || io.KeyShift;
            movingGroup=depotSelection.Press("pins",rows,index,io.KeyCtrl,io.KeyShift)?id:0;
            draggingGroup=false;
        }
        if(press && !draggingGroup && !modifiedDepotPress)
        {depotSelection.Single("pins",id);placementId=id;}
        if(modifiedDepotPress && depotSelection.Count==1)placementId=depotSelection.Ids.First();
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {depotSelection.Context("pins",id);placementId=id;}
        if(ImGui.BeginPopupContextItem("pinMenu"))
        {
            if(depotSelection.Count>1)DepotBatchMenu();
            else
            {
                if(id>=1000 && settings.ParentOf(id)==0 && ImGui.MenuItem("编辑物品"))EditSpecial(id);
                if(ImGui.MenuItem("高级分类"))OpenClass(id);
                ImGui.Separator();DestinationMenu(id);
            }
            ImGui.EndPopup();
        }
        var pen=ImGui.GetWindowDrawList();
        bool active=depotSelection.Count>1?depotSelection.Contains(id):placementId==id;
        if(active || hover)pen.AddRectFilled(at,at+box,ImGui.GetColorU32(Rgb(colors.Field)),5*Scale);
        if(active)pen.AddRectFilled(at,at+new Vector2(3*Scale,box.Y),ImGui.GetColorU32(Aqua),2*Scale);
        float indent=9*Scale;
        if(pin.Items.Length>0)
        {
            PlacementIcon(pin.Items[0].Id,at+new Vector2(indent,6*Scale),size);
            indent+=size+8*Scale;
        }
        var nameAt=at+new Vector2(indent,6*Scale);
        float room=width-indent-4*Scale;
        pen.AddText(nameAt,ImGui.GetColorU32(Rgb(colors.Ink)),FitDepotLabel(settings.GroupName(id),room));
        int away=pin.Slots-pin.AtTarget;
        string status=!ready?$"已读 {pin.Slots} 格":pin.Slots==0?"暂无物品":away>0?
            $"放入 {pin.AtTarget} 格 · 另放 {away} 格":$"{pin.Items.Length} 种  ·  {pin.Slots} 格";
        pen.AddText(nameAt+new Vector2(0,line+4*Scale),ImGui.GetColorU32(ready && away>0?Amber:Rgb(colors.Muted)),FitDepotLabel(status,room));
        if(hover && !draggingGroup)ImGui.SetTooltip(settings.GroupPath(id)+"\n右键设置备用仓 · Ctrl 多选 · Shift 连选");
        ImGui.PopID();
    }

    private void PlacementDetail(Distribution.Placement pin,bool ready)
    {
        int id=pin.Id;
        ImGui.PushID(id);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold,settings.GroupName(id));
        Flow("优先放入");Text("优先放入");Same();ImGui.SetNextItemWidth(139*Scale);
        if(ImGui.BeginCombo("##place",SpaceLabel(pin.Target)))
        {
            foreach(string key in LookupKeys().Prepend("bag").Append("bird"))
                if(ImGui.Selectable(SpaceLabel(key)+(SortsStore(key)?"":"（未参与）")+"###pick"+key,key==pin.Target) && key!=pin.Target)
                {Route(id,key);boardStore="";ClearDepotSelection();}
            ImGui.Separator();
            if(ImGui.Selectable("恢复自动分配")){Route(id,"auto");ClearDepotSelection();}
            ImGui.EndCombo();
        }
        if(id>=1000 && settings.ParentOf(id)==0)
        {Flow("编辑物品");if(Button("编辑物品"))EditSpecial(id);}
        Flow("更多");if(Button("更多"))ImGui.OpenPopup("route");
        if(ImGui.BeginPopup("route"))
        {
            if(ImGui.MenuItem("高级分类"))OpenClass(id);
            ImGui.Separator();DestinationMenu(id);ImGui.EndPopup();
        }
        if(settings.HasOverflow(id))ImGui.TextWrapped("备用仓   "+string.Join(" → ",settings.Destinations(id).Skip(1).Select(SpaceLabel)));
        if(!SortsStore(pin.Target))ImGui.TextColored(Amber,"首选仓库未参与，按当前范围预览。");
        if(pin.Items.Length==0)ImGui.TextDisabled("已读库存中暂时没有匹配的物品。");
        else
        {
            ImGui.TextDisabled(ready?"当前位置 → 预计位置    ·    点击物品查库存":"仅显示已读位置");
            ImGui.Separator();
            var room=ImGui.GetContentRegionAvail();
            if(ImGui.BeginChild("##products",new Vector2(0,Math.Max(116*Scale,room.Y-2*Scale)),false))
            {
                float w=ImGui.GetContentRegionAvail().X;
                int n=Math.Max(1,(int)(w/(235*Scale)));
                float cell=(w-(n-1)*ImGui.GetStyle().ItemSpacing.X-1)/n;
                for(int i=0;i<pin.Items.Length;i++)
                {
                    if(i%n!=0)Same();
                    PlacementProduct(pin.Items[i],cell,ready);
                }
            }
            ImGui.EndChild();
        }
        ImGui.PopID();
    }

    private void PlacementProduct(Distribution.Product entry,float width,bool ready)
    {
        float line=ImGui.GetTextLineHeight(),size=line*2+4*Scale;
        var at=ImGui.GetCursorScreenPos();
        var box=new Vector2(width,size+8*Scale);
        if(ImGui.InvisibleButton("##stock"+entry.Id+(entry.Hq?"hq":""),box))LookUp(entry.Id);
        if(!ImGui.IsItemVisible())return;
        var pen=ImGui.GetWindowDrawList();
        bool hover=ImGui.IsItemHovered();
        if(hover)pen.AddRectFilled(at,at+box,ImGui.GetColorU32(Rgb(colors.Field)),4*Scale);
        PlacementIcon(entry.Id,at+new Vector2(4*Scale),size);
        var start=at+new Vector2(size+11*Scale,4*Scale);
        float room=width-size-15*Scale;
        string title=Name(entry.Id)+(entry.Hq?" HQ":"")+" ×"+entry.Count;
        pen.AddText(start,ImGui.GetColorU32(Rgb(colors.Ink)),FitDepotLabel(title,room));
        string Locations(Dictionary<string,long> loc)=>string.Join("、",loc.Select(x=>SpaceLabel(x.Key)+(loc.Count==1?"":" ×"+x.Value)));
        bool changed=ready && entry.Before.Count>0 && (entry.Before.Count!=entry.After.Count ||
            entry.Before.Any(p=>entry.After.GetValueOrDefault(p.Key)!=p.Value));
        var text=changed?Locations(entry.Before)+" → "+Locations(entry.After):Locations(entry.After);
        pen.AddText(start+new Vector2(0,line+4*Scale),ImGui.GetColorU32(changed?Aqua:Rgb(colors.Muted)),FitDepotLabel(text,room));
        if(hover)ImGui.SetTooltip(title+"\n"+text+"\n点击查找库存和配方，右键加入自定义分组");
        ItemGroupPopup(entry.Id,entry.Hq?"placementHQ":"placementNQ");
    }
}
