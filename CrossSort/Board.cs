using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private int movingGroup;
    private string movingFrom="",dropHint="";
    private bool draggingGroup;
    private readonly HashSet<(string Key,int Group)> openDepotGroups=[];
    private (string Key,int Group) revealGroup;
    private void ResetDepotTree()
    {
        openDepotGroups.Clear();
        ResetDistribution();
        ClearDepotSelection();revealGroup=default;
    }
    private static readonly int[] Stripes=[0xa98959,0x579dbb,0xd68b52,0xb28bca,0x6599bc,0xa078b4,0x4f9d84,
        0xd17789,0x6d96c2,0xb8a340,0x7389ca,0x998778,0xe29864,0x6eb4ad,0x9bab5e];
    private void InitializeLayout()
    {
        if(!settings.PendingLayout || character==0 || demo)return;
        if(!SortingPresets.Initialize(settings,LookupRoster.Keys.Where(Included).ToArray()))return;
        dirty=true;SavePreferences();
    }
    private void Route(int id,string key,int near=0)
    {
        if(near==0 || key!=settings.PrimaryOf(id))settings.SetPrimary(id,key);
        if(near!=0)settings.MoveNear(id,near);
        movingGroup=0;Change();
    }
    // The bag is always read for verification and is still available to
    // separate actions such as recipe restocking. Only sorting opts out.
    private bool SortsStore(string key)=>key=="bag"?!settings.TransitOnly:Included(key);
    private void SetParticipation(string key,bool enabled)
    {
        if(key=="bag")
        {
            settings.TransitOnly=!enabled;
            sortChoice.Reset();ResetMergeSelection();
            selected.Clear();bagSelection.Clear();focus=dragging=0;focusSlot=-1;dropItems=[];
            Change();return;
        }
        if(key!="bird" && settings.NoRetainers)
        {
            settings.Exclude.UnionWith(LookupKeys());settings.NoRetainers=false;
        }
        if(key=="bird")settings.UseBird=enabled;
        if(enabled) settings.Exclude.Remove(key); else settings.Exclude.Add(key);
        if(key!="bird" && !LookupKeys().Any(Included)) settings.NoRetainers=true;
        Change();
    }

    private void ClassicBoard(ShelfAnalysis? report=null)
    {
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold,$"参与雇员  {LookupKeys().Count(Included)} / {LookupKeys().Count()}");
        if(LookupKeys().Count()==0 && !demo)
        {
            Same();if(Button("读取雇员名单"))StartBell();
        }
        else
        {
            Same();if(Button("全选雇员")) {settings.NoRetainers=false;settings.Exclude.RemoveWhere(k=>k!="bird");Change();}
            Same();if(Button("不选雇员")) {settings.NoRetainers=true;Change();}
        }
        Flow("整理预设");if(Button("整理预设")){preferenceTab=4;Navigate(SettingsPage);return;}
        if(!InitialGroups.HasTree(settings))
        {
            Flow("升级分级预设…");
            if(Button("升级分级预设…")){preferenceTab=4;Navigate(SettingsPage);PresetAction(ReviewUpgrade);return;}
        }
        if(openDepotGroups.Count!=0)
        {
            Flow("收起全部");if(Button("收起全部"))openDepotGroups.Clear();
        }
        if(report==null)SupplyShortcut();
        else
        {
            Flow("拖到其他仓库改去向 · 同级拖动排序");
            ImGui.TextDisabled("拖到其他仓库改去向 · 同级拖动排序");
        }
        DepotSelectionBar();
        var tree=new DepotTree(settings,report?.Forecast==true?report.Source.AutoHomes:null);
        dropHint="";
        if(movingGroup!=0)
        {
            if(!ImGui.IsMouseDown(ImGuiMouseButton.Left) && !ImGui.IsMouseReleased(ImGuiMouseButton.Left))movingGroup=0;
            else if(ImGui.GetMouseDragDelta(ImGuiMouseButton.Left,0).Length()>4*Scale)draggingGroup=true;
            if(draggingGroup)ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }
        if(cacheIssue!="")ImGui.TextColored(Amber,cacheIssue);
        var boxes=LookupKeys().ToList();
        float w=ImGui.GetContentRegionAvail().X;
        int cols=WorkspaceLayout.Columns(w/Scale,boxes.Count,report==null?210:233,8);
        float width=(w-(cols-1)*7*Scale)/cols;
        float room=ImGui.GetContentRegionAvail().Y;
        float height=report==null?Math.Clamp((room-6*Scale)*0.563f,244*Scale,364*Scale):
            Math.Max(232*Scale,(room-8*Scale)*0.54f/Math.Max(1,MathF.Ceiling((float)boxes.Count/cols)));
        for(int i=0;i<boxes.Count;i++)
        {
            if(i%cols>0)Same();
            Depot(boxes[i],width,height,tree,report);
        }
        string[] rest=["bag","bird","auto"];
        cols=WorkspaceLayout.Columns(w/Scale,rest.Length,210,3);
        width=(w-(cols-1)*7*Scale)/cols;
        float lower=Math.Max((report==null?171:213)*Scale,(ImGui.GetContentRegionAvail().Y-2*Scale)/MathF.Ceiling((float)rest.Length/cols));
        for(int i=0;i<rest.Length;i++)
        {
            if(i%cols>0)Same();
            Depot(rest[i],width,lower,tree,report);
        }
        if(depotBatch is {} batch)
        {
            depotBatch=null;
            if(batch.Changes>0){batch.Apply(settings);Change();}
        }
        if(movingGroup!=0 && draggingGroup)
        {
            DragCard(settings);
        }
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left)){movingGroup=0;draggingGroup=false;}
    }

    private void Depot(string key,float width,float height,DepotTree tree,ShelfAnalysis? report)
    {
        bool auto=key=="auto", bag=key=="bag";
        bool included=!auto && SortsStore(key);
        var rows=tree.Rows(key,openDepotGroups);
        var shelf=report?.Shelves.FirstOrDefault(s=>s.Key==key);
        bool offerPanel=auto && report!=null;
        int near=0;
        var start=ImGui.GetCursorScreenPos();
        if(Panel("##warehouse"+key,width,height))
        {
            var slots=plan.Result.GetValueOrDefault(key);
            var original=previewStores.GetValueOrDefault(key);
            bool ready=included && slots!=null && original!=null;
            if(offerPanel)
            {
                if(ViewTab("自动分配",!showOffers))showOffers=false;
                Same();if(ViewTab("推荐 "+report!.Offers.Length,showOffers))showOffers=true;
            }
            else if(auto)ImGui.TextColored(Gold,"自动分配");
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Text,included?Gold:Rgb(colors.Muted));
                if(ImGui.Checkbox(Label(key)+"##scope",ref included))SetParticipation(key,included);
                ImGui.PopStyleColor();
                if(ImGui.IsItemHovered())ImGui.SetTooltip(bag?
                    "取消勾选后只借背包空格中转，原物品和位置不动。\n仍按分类分配并排好已勾选的雇员和鸟包。":
                    "勾选参与整理。取消勾选会保留分配规则。");
            }
            string tag=auto?$"{rows.Count(r=>r.Depth==0)} 组":bag && !included?
                (original==null?"仅中转":$"仅中转 · 空 {original.Slots.Count(x=>x==null)} 格"):!included?"未参与":!ready?"待读取":
                $"{original!.Slots.Count(x=>x!=null)} → {slots!.Count(x=>x!=null)} / {slots!.Length}";
            if(original?.Cached==true && ready)tag="缓存 "+tag;
            float right=ImGui.GetCursorPosX()+ImGui.GetContentRegionAvail().X-ImGui.CalcTextSize(tag).X;
            if(!offerPanel)
            {
                if(ImGui.GetItemRectMax().X-ImGui.GetWindowPos().X+5*Scale<right){Same();ImGui.SetCursorPosX(right);}
                ImGui.TextColored(ready && slots!.All(x=>x!=null)?Amber:Rgb(colors.Muted),tag);
                if(original?.Cached==true && ImGui.IsItemHovered())ImGui.SetTooltip($"本机缓存 {original.Time:yyyy-MM-dd HH:mm}，访问时核对");
            }
            if(ready)Capacity(slots!);
            else ImGui.Separator();
            if(!auto)
            {
                if(Button("选分类")){shelfQuery="";shelfExpanded.Clear();ImGui.OpenPopup("choose");}
                Same();if(Button("新建组"))EditSpecial(0,key);
            }
            else if(!offerPanel && Button("选分类"))ImGui.OpenPopup("choose");
            if(!bag && !auto)
            {
                bool strict=settings.Strict.Contains(key);
                Flow(ImGui.GetFrameHeight()+ImGui.CalcTextSize("只收指定组").X+ImGui.GetStyle().ItemInnerSpacing.X);
                if(ImGui.Checkbox("只收指定组",ref strict))
                {
                    if(strict)settings.Strict.Add(key);else settings.Strict.Remove(key);
                    Change();
                }
                if(ImGui.IsItemHovered())ImGui.SetTooltip(strict?"只接收指定组，余格不借给其他组":"优先收指定组，余格可接收其他组");
                if(roster.ContainsKey(key) && ready && !original!.Cached)
                {
                    Flow("仅排此仓");if(ImGui.SmallButton("仅排此仓"))ShowRetainerPreview(key);
                    if(ImGui.IsItemHovered())ImGui.SetTooltip("仅预览此雇员的仓内换位，其他仓库保持不变");
                }
            }
            else if(bag)
            {
                Flow("背包规则 99");if(Button($"背包规则 {settings.Rules.Count+settings.NoBag.Count}"))OpenFavorites();
                if(!included)Hint("原物品不动，入库与补充暂停");
                else if(deposits.Count>0){Flow(DepositPick.SelectionLabel(deposits.Count));if(Button(DepositPick.SelectionLabel(deposits.Count)))OpenDepositList();}
            }
            else if(!offerPanel){Same();ImGui.TextDisabled(settings.ExchangeAutomaticGroups?"优先集中，可自动腾位":
                settings.StorageMode==StorageMode.Smart?"一类一主仓，满后补位":ModeLabel(settings.StorageMode));}
            if(ImGui.BeginPopup("choose"))
            {
                if(!auto)ShelfPicker(key);
                else ClassMenu((group,label)=>
                {
                    if(ImGui.MenuItem(label,"",settings.PrimaryOf(group)=="auto"))Route(group,"auto");
                });
                ImGui.EndPopup();
            }
            bool visible=ImGui.BeginChild(offerPanel && showOffers?"##recommendations":"##groups",Vector2.Zero,false);
            if(visible && offerPanel && showOffers)DrawShelfOffers(report!);
            else if(visible)
            {
                DragScroll();
                if(!auto && report!=null)ShelfRestrictions(key,shelf);
                if(bag && included)
                    ImGui.TextDisabled(rows.Count==0?"未指定整组 · 临时持有不记偏好":"手动指定 · 整组入包");
                else if(rows.Count==0 && (shelf==null || shelf.Rows.Length==0))ImGui.TextDisabled("拖入分类组或点击「选分类」");
                else if(shelf!=null && rows.Count>0)ImGui.TextDisabled("首选分类 · 可拖动调整");
                var before=shelf?.BeforeGroups??tree.Counts(original?.Slots);
                var after=shelf?.AfterGroups??tree.Counts(slots);
                for(int i=0;i<rows.Count;i++)
                {
                    var row=rows[i];
                    string amount="";
                    if(ready && !row.Summary && tree.Here(row.Id,key))
                    {
                        int old=before.GetValueOrDefault(row.Id),used=after.GetValueOrDefault(row.Id);
                        amount=old==used?$"{used} 格":$"{old}→{used} 格";
                    }
                    if(DepotGroup(key,rows,i,amount,tree,shelf?.Rows.FirstOrDefault(x=>x.Group==row.Id)))near=row.Id;
                }
                if(shelf!=null)
                {
                    if(bag)DrawBagUsage(shelf,report!.Forecast);
                    else DrawAutomaticRows(shelf,rows,tree,report!.Forecast);
                }
            }
            ImGui.EndChild();
        }
        EndPanel();
        if(movingGroup==0 || !draggingGroup || !ImGui.IsMouseHoveringRect(start,start+new Vector2(width,height)))return;
        if(movingFrom==key)return;
        var batch=depotSelection.Count>1?depotSelection.Plan(settings,key,drag:true):null;
        var action=batch==null?tree.ActionFor(movingGroup,movingFrom,key,near):
            batch.Changes>0?DepotAction.Assign:DepotAction.None;
        if(action==DepotAction.None){dropHint="松开保持原设置";return;}
        dropHint=batch!=null?DescribeBatch(batch):action switch
        {
            DepotAction.Reorder=>"调整同级优先级",
            DepotAction.Follow=>"恢复跟随「"+settings.GroupName(settings.ParentOf(movingGroup))+"」",
            _=>key=="auto"?"改为自动分配":bag?"整组优先放入背包 · 持续生效":"首选仓库 → "+Label(key)
        };
        if(!auto && !included && action!=DepotAction.Reorder)dropHint+="（未参与，勾选后生效）";
        ImGui.GetForegroundDrawList().AddRect(start,start+new Vector2(width,height),ImGui.GetColorU32(Aqua),6*Scale,ImDrawFlags.None,2*Scale);
        if(!ImGui.IsMouseReleased(ImGuiMouseButton.Left))return;
        if(batch!=null)depotBatch=batch;
        else if(tree.Drop(movingGroup,movingFrom,key,near))Change();
        movingGroup=0;draggingGroup=false;
    }
}
