using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private Distribution? distribution;
    private int boardTab,boardDetail;
    private string boardQuery="",boardStore="";
    private Task<RouteTrial>? routeTrial;
    private string trialTarget="";
    private int trialGroup;
    private void ResetDistribution()
    {
        distribution=null;autoImpact=null;boardQuery=boardStore="";boardDetail=boardTab=trialGroup=0;
        shelfReport=previousAnalysis=null;shelfSaved=moreOffers=shelfRequested=false;showOffers=true;
        shelfQuery=shelfMessage=analysisResult="";analysisSerial=0;shelfEdits.Clear();
        shelfProposal=null;proposalSource=null;openGroupDelete=false;deleteGroup=0;
        specialDraft=null;routeTrial=null;classicView=advancedRoutes=false;placementId=0;showEmptyPins=false;
    }
    private Distribution BoardData()
    {
        if(distribution==null || !ReferenceEquals(distribution.Source,plan))
        {
            distribution=new(settings,plan,!MissingScope && !requiresRead,previewStores.Values);
            routeTrial=null;trialGroup=0;
        }
        return distribution;
    }
    private void ChangeBoardTab(int tab)
    {
        boardTab=tab;boardQuery=boardStore="";boardDetail=0;
        ClearDepotSelection();
    }
    private string DistributionText(Distribution d,int id)
    {
        var places=d.Counts(id).OrderByDescending(x=>x.Value).ToArray();
        if(places.Length==0)return d.Ready?"暂无物品":"暂无记录";
        return (places.Length>1?$"共 {d.Total(id)} 格 / {places.Length} 仓    ":"")+
            string.Join("    ",places.Select(p=>SpaceLabel(p.Key)+" "+p.Value+" 格"));
    }
    private void Board()
    {
        var data=BoardData();
        if(cacheIssue!="")ImGui.TextColored(Amber,cacheIssue);
        if(movingGroup!=0)
        {
            if(!ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseReleased(ImGuiMouseButton.Left))movingGroup=0;
            else if(ImGui.GetMouseDragDelta(ImGuiMouseButton.Left,0).Length()>4*Scale)draggingGroup=true;
        }
        var keys=LookupKeys().ToArray();
        if(boardStore!="" && !keys.Contains(boardStore) && boardStore is not ("bag" or "bird"))boardStore="";
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold,$"整理范围    {keys.Count(Included)} / {keys.Length} 名雇员");
        if(keys.Length==0 && !demo){Flow("读取名单");if(Button("读取名单"))StartBell();}
        else if(keys.Length>0)
        {
            bool all=keys.All(Included);
            Flow("不选雇员");
            if(ImGui.SmallButton(all?"不选雇员":"全选雇员"))
            {
                settings.NoRetainers=all;
                if(!all)settings.Exclude.RemoveWhere(k=>k!="bird");
                Change();
            }
        }
        if(boardTab==1 && data.Roots.Any(i=>InitialGroups.Known(i) && settings.PrimaryOf(i)!="auto"))
        {
            Flow("大类改为自动…");
            if(ImGui.SmallButton("大类改为自动…")){PresetAction(ReviewAutomatic);return;}
        }
        dropHint="";
        var stores=keys.Prepend("bag").Append("bird").ToArray();
        float available=ImGui.GetContentRegionAvail().X;
        int cols=WorkspaceLayout.Columns(available/Scale,stores.Length,146,6);
        int rows=(stores.Length+cols-1)/cols;
        cols=(stores.Length+rows-1)/rows;
        float width=(available-(cols-1)*ImGui.GetStyle().ItemSpacing.X-1)/cols;
        for(int n=0;n<stores.Length;n++)
        {
            if(n%cols!=0)Same();
            BoardStore(stores[n],width,data);
        }
        if(dirty || !InRoutes)return;
        ImGui.Spacing();
        if(boardTab==0)
        {
            if(Primary("＋ 按用途选物品")){EditSpecial(0,boardStore);return;}
            Flow("其余物品自动分配");ImGui.TextDisabled("其余物品自动分配");
            RightButtons("全部分类");
            if(Button("全部分类")){ChangeBoardTab(1);return;}
        }
        else
        {
            if(Button("查看已指定")){ChangeBoardTab(0);return;}
            Same();ImGui.TextColored(Gold,boardTab==1?"全部分类":"整理建议");
            if(boardTab==1){Flow("按用途选物品");if(Button("按用途选物品")){EditSpecial(0,boardStore);return;}}
        }
        if(!data.Ready)
        {
            if(plan.Warnings.FirstOrDefault() is {} warning)ImGui.TextWrapped(warning);
            else Hint("库存待更新，暂不提供试算。");
        }
        else if(quickMode)Hint("仅存背包余量 · 不重新分配仓内物品");
        if(boardTab==2){BoardAdvice(data);return;}
        if(boardTab==0)PlacementView(data,stores);
        else
        {
            ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X,214*Scale));
            if(ImGui.InputTextWithHint("##boardSearch","搜物品、ID 或细分类",ref boardQuery,70))
            {ClearDepotSelection();boardDetail=0;}
            if(boardStore!="" || boardQuery!="")
            {
                string clear=boardStore==""?"清除筛选":SpaceLabel(boardStore)+" ×";
                Flow(clear);if(ImGui.SmallButton(clear))ChangeBoardTab(boardTab);
            }
            DepotSelectionBar();
            BoardTable(data);
        }
        if(depotBatch is {} batch)
        {
            depotBatch=null;
            if(batch.Changes>0)
            {
                batch.Apply(settings);Change();
                if(boardTab==0){boardStore="";ClearDepotSelection();}
            }
        }
        if(movingGroup!=0 && draggingGroup)
            ImGui.SetTooltip(dropHint==""?"松开到上方仓库以指定首选":dropHint);
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left)){movingGroup=0;draggingGroup=false;}
    }
    private void BoardStore(string key,float width,Distribution d,bool preview=false)
    {
        bool use=SortsStore(key);
        var origin=previewStores.GetValueOrDefault(key);
        var slots=d.Ready && use?plan.Result.GetValueOrDefault(key):null;
        ImGui.PushID("scope-"+key);
        var start=ImGui.GetCursorScreenPos();
        float height=ImGui.GetFrameHeight()+ImGui.GetTextLineHeight()+ImGui.GetStyle().ItemSpacing.Y+14*Scale;
        var end=start+new Vector2(width,height);
        var pen=ImGui.GetWindowDrawList();
        bool chosen=preview?view==key:boardStore==key;
        pen.AddRectFilled(start,end,ImGui.GetColorU32(Rgb(chosen?colors.Field:colors.Panel)),5*Scale);
        ImGui.BeginGroup();
        ImGui.SetCursorScreenPos(start+new Vector2(4,3)*Scale);
        if(ImGui.Checkbox("##scope",ref use))SetParticipation(key,use);
        if(ImGui.IsItemHovered())ImGui.SetTooltip(key=="bag"?"取消后只借用空格，不整理背包已有物品":"只整理勾选的仓库，取消后保留配置");
        Same();
        float more=ImGui.CalcTextSize("…").X+ImGui.GetStyle().FramePadding.X*2;
        float room=Math.Max(16*Scale,end.X-ImGui.GetCursorScreenPos().X-more-ImGui.GetStyle().ItemSpacing.X-5*Scale);
        if(ImGui.Selectable(FitDepotLabel(SpaceLabel(key),room)+"###name",chosen,ImGuiSelectableFlags.None,new Vector2(room,ImGui.GetFrameHeight())))
        {
            if(preview)
            {
                if(origin!=null)
                {view=key;page=0;focusSlot=-1;dragging=focus=0;selected.Clear();bagSelection.Clear();}
                else ImGui.OpenPopup("store");
            }
            else {bool reset=boardStore==key;ChangeBoardTab(boardTab==1?1:0);if(!reset)boardStore=key;}
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip(SpaceLabel(key)+(preview?" · 点击查看物品，右键管理仓库":" · 点击筛出相关分组，右键管理仓库"));
        if(ImGui.IsItemClicked(ImGuiMouseButton.Right))ImGui.OpenPopup("store");
        Same();if(ImGui.SmallButton("…"))ImGui.OpenPopup("store");
        if(ImGui.BeginPopup("store"))
        {
            ImGui.TextColored(Gold,SpaceLabel(key));
            if(preview && origin==null && use && !demo && ImGui.MenuItem("读取所选库存"))StartTour();
            if(key=="bag")
            {
                if(ImGui.MenuItem("背包规则"))Navigate(2);
                if(use && deposits.Count>0 && ImGui.MenuItem("本次入库"))OpenDepositList();
                if(!preview && ImGui.MenuItem("仅排背包"))Navigate(4);
            }
            else
            {
                bool strict=settings.Strict.Contains(key);
                if(!preview && ImGui.Checkbox("只收指定组",ref strict))
                {if(strict)settings.Strict.Add(key);else settings.Strict.Remove(key);Change();}
                if(!preview && key!="bird" && roster.ContainsKey(key) && use && origin?.Cached==false && ImGui.MenuItem("仅排此仓"))
                    ShowRetainerPreview(key);
                if(preview && ImGui.MenuItem("高级分类去向…")){OpenAdvancedRoutes();boardStore=key;}
            }
            if(origin!=null)ImGui.TextDisabled($"{(origin.Cached?"缓存":"读取")}  {origin.Time:MM-dd HH:mm}");
            ImGui.EndPopup();
        }
        int old=origin?.Slots.Count(i=>i!=null)??0,after=slots?.Count(i=>i!=null)??old;
        string text=!use?key=="bag"?"仅中转"+(origin==null?"":$" · 空 {origin.Slots.Length-old} 格"):"未参与":
            origin==null?"待读取":(origin.Cached?"缓存 ":"")+(old!=after?$"{old}→":"")+$"{after}/{origin.Slots.Length}";
        if(use && settings.Strict.Contains(key))text+=" · 专用";
        ImGui.SetCursorScreenPos(start+new Vector2(7*Scale,ImGui.GetFrameHeight()+5*Scale));
        ImGui.TextColored(use?Rgb(colors.Ink):Rgb(colors.Muted),FitDepotLabel(text,width-11*Scale));
        if(ImGui.IsItemHovered())ImGui.SetTooltip(text+(settings.Strict.Contains(key)?"\n专用仓只收指定组":""));
        ImGui.SetCursorScreenPos(start);ImGui.Dummy(end-start);
        ImGui.EndGroup();
        if(preview && view=="bag" && !settings.TransitOnly)DropTarget(key);
        if(origin!=null && use)
        {
            var a=new Vector2(start.X+6*Scale,end.Y-5*Scale);
            float length=width-12*Scale;
            pen.AddRectFilled(a,a+new Vector2(length,2*Scale),ImGui.GetColorU32(Rgb(colors.Field)));
            pen.AddRectFilled(a,a+new Vector2(length*after/Math.Max(1,origin.Slots.Length),2*Scale),ImGui.GetColorU32(Aqua));
        }
        if(draggingGroup && movingGroup!=0 && ImGui.IsMouseHoveringRect(start,end))
        {
            var batch=depotSelection.Plan(settings,key,true);
            dropHint=(batch.Changes==0?"去向不变":DescribeBatch(batch))+(use?"":" · 待勾选后生效");
            pen.AddRect(start,end,ImGui.GetColorU32(Aqua),5*Scale,ImDrawFlags.None,2*Scale);
            if(ImGui.IsMouseReleased(ImGuiMouseButton.Left))depotBatch=batch;
        }
        ImGui.PopID();
    }
    private void BoardTable(Distribution d)
    {
        bool search=!string.IsNullOrWhiteSpace(boardQuery);
        var ids=search?d.Find(boardQuery,Name):
            d.Roots.OrderBy(i=>InitialGroups.Known(i)).Where(i=>!d.Ready || d.Total(i)>0 ||
                !InitialGroups.Known(i) || settings.PrimaryOf(i)!="auto" || d.Exceptions(i).Count!=0);
        var rows=new List<DepotRow>();
        foreach(int i in ids)
        {
            if(boardStore!="" && !d.Counts(i).ContainsKey(boardStore) && !settings.Assigned(i,boardStore) &&
               !d.Exceptions(i).Any(c=>settings.Assigned(c,boardStore)))continue;
            bool expand=!search && d.Exceptions(i).Count!=0;
            rows.Add(new(i,0,expand,expand && boardDetail==i,false));
            if(expand && boardDetail==i)foreach(int child in d.Exceptions(i))rows.Add(new(child,1,false,false,false));
        }
        if(rows.Count==0)
        {
            ImGui.Spacing();
            Hint(search || boardStore!=""?"没有匹配的分组。":"其余物品已按同类自动分配。只需添加想单独存放的物品或用途。");
            return;
        }
        var flags=ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerH|ImGuiTableFlags.NoSavedSettings;
        bool compact=ImGui.GetContentRegionAvail().X<755*Scale;
        float height=Math.Max(184*Scale,ImGui.GetContentRegionAvail().Y-3*Scale);
        if(!ImGui.BeginTable("##routes",3,flags,new Vector2(0,height)))return;
        try
        {
            ImGui.TableSetupColumn("分组",ImGuiTableColumnFlags.WidthStretch,1.05f);
            ImGui.TableSetupColumn("首选仓库",ImGuiTableColumnFlags.WidthFixed,(compact?135:164)*Scale);
            ImGui.TableSetupColumn(d.Ready?"预计分布 · 大类含子组":"当前已读分布",ImGuiTableColumnFlags.WidthStretch,1.55f);
            ImGui.TableSetupScrollFreeze(0,1);ImGui.TableHeadersRow();
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];int id=row.Id;
                ImGui.TableNextRow();ImGui.TableNextColumn();
                ImGui.PushID(id);
                if(row.Depth!=0){ImGui.TextDisabled("└");Same();}
                string shortName=settings.GroupName(id);
                bool active=settings.Active(id);
                string suffix=active?row.Branch?$"  · 另设 {d.Exceptions(id).Count}":settings.Reserves(id)?"  · 留位":"":"  · 已停用";
                float room=ImGui.GetContentRegionAvail().X;
                string text=FitDepotLabel(shortName,Math.Max(12*Scale,room-ImGui.CalcTextSize(suffix).X-5*Scale))+suffix;
                if(ImGui.Selectable(text+"###row",depotSelection.Contains(id),ImGuiSelectableFlags.None,
                    new Vector2(0,ImGui.GetFrameHeight())) && !modifiedDepotPress && !draggingGroup)
                {
                    depotSelection.Single("list",id);
                    if(row.Branch)boardDetail=boardDetail==id?0:id;
                }
                if(ImGui.IsItemClicked())
                {
                    var io=ImGui.GetIO();modifiedDepotPress=io.KeyCtrl || io.KeyShift;
                    movingGroup=depotSelection.Press("list",rows,i,io.KeyCtrl,io.KeyShift)?id:0;draggingGroup=false;
                    if(!modifiedDepotPress && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {movingGroup=0;OpenClass(id);largePreview=true;}
                }
                if(ImGui.IsItemHovered() && !draggingGroup)ImGui.SetTooltip(settings.GroupPath(id)+"\n"+
                    (row.Branch?"单击查看单独去向，":"")+"双击查看物品，右键管理规则");
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right))depotSelection.Context("list",id);
                if(ImGui.BeginPopupContextItem("rowMenu"))
                {
                    if(depotSelection.Count>1)DepotBatchMenu();
                    else
                    {
                        ImGui.TextColored(Gold,settings.GroupPath(id));
                        if(id>=1000 && settings.ParentOf(id)==0 && ImGui.MenuItem("编辑物品"))EditSpecial(id);
                        if(ImGui.MenuItem("查看物品和高级规则")){OpenClass(id);largePreview=true;}
                        ImGui.Separator();DestinationMenu(id);
                    }
                    ImGui.EndPopup();
                }
                ImGui.TableNextColumn();
                string primary=settings.PrimaryOf(id);
                bool disabled=primary!="auto" && !SortsStore(primary);
                ImGui.SetNextItemWidth(-1);
                if(ImGui.BeginCombo("##destination",primary=="auto"?"自动分配":DestinationLabel(id)))
                {
                    if(settings.ParentOf(id)!=0 && ImGui.Selectable("跟随上级",settings.Classes[id].FollowParent))
                    {settings.FollowRoute(id);Change();}
                    foreach(var key in LookupKeys().Prepend("bag").Append("bird").Append("auto"))
                    {
                        string label=key=="auto"?"自动分配":SpaceLabel(key)+(SortsStore(key)?"":"（未参与）");
                        if(ImGui.Selectable(label+"###pick"+key,primary==key && !settings.Classes[id].FollowParent))
                        {settings.AssignDepot(id,key);Change();}
                    }
                    if(ImGui.BeginMenu("备用仓与留位")){DestinationMenu(id);ImGui.EndMenu();}
                    ImGui.EndCombo();
                }
                if(ImGui.IsItemHovered())ImGui.SetTooltip(settings.Classes[id].FollowParent?"目前跟随上级，选择仓库可独立分配":"更换首选，右键分组管理备用仓");
                ImGui.TableNextColumn();ImGui.AlignTextToFramePadding();
                if(disabled)ImGui.TextColored(Amber,"首选未参与");
                ImGui.TextWrapped(DistributionText(d,id));
                ImGui.PopID();
                if(dirty || !InRoutes)break;
            }
        }
        finally{ImGui.EndTable();}
    }
}
