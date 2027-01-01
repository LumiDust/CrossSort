using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool changesOnly;
    private bool BagOnlyPreview=>section==4;
    private bool RetainerOnlyPreview=>section==5;
    private string? plannedLocal;
    private sealed record FamilyRow(int Group,string Name,int Count,int FromRuns,int ToRuns,int[] Pages);
    private FamilyRow[] families=[];
    private string? familyView;
    private void FamilyPreview(Stack?[] before,Stack?[] after)
    {
        if(familyView!=view)
        {
            (int Group,int Category,int Sub) Key(Stack x)
            {
                var info=Info(x.Id);
                return (x.Group,info.FamilyCategory,info.Sub);
            }
            var original=Enumerable.Range(0,before.Length).Where(i=>before[i]!=null).ToLookup(i=>Key(before[i]!));
            static int Runs(IEnumerable<int> positions)
            {
                int previous=-2,count=0;
                foreach(int pos in positions){if(pos!=previous+1)count++;previous=pos;}
                return count;
            }
            families=Enumerable.Range(0,after.Length).Where(i=>after[i]!=null).GroupBy(i=>Key(after[i]!))
                .Select(group=>new FamilyRow(group.Key.Group,Info(after[group.First()]!.Id).FamilyName,group.Count(),
                    Runs(original[group.Key]),Runs(group),group.Select(i=>i/35).Distinct().ToArray()))
                .ToArray();
            familyView=view;
        }
        if(families.Length==0)return;
        ImGui.Separator();
        ImGui.TextColored(Gold,$"{Label(view)}   ·   {families.Length} 个细分类");
        ImGui.TextDisabled("点击定位整理后格位    整理前 → 整理后");
        for(int i=0;i<families.Length;i++)
        {
            var row=families[i];
            var pages=row.Pages;
            int at=Array.IndexOf(pages,page);
            if(ImGui.Selectable($"{row.Name}    {row.Count} 格    {row.FromRuns} → {row.ToRuns} 段###family{i}",at>=0))
                page=pages[(at+1)%pages.Length];
            if(ImGui.IsItemHovered())
                ImGui.SetTooltip($"{settings.GroupName(row.Group)}  ›  {row.Name}\n整理后 {string.Join("、",pages.Select(p=>WorkspaceLayout.PageLabel(view,after.Length,p)))}"+
                    (pages.Length>1?"，重复点击切换页面":""));
        }
    }
    private void ShowRetainerPreview(string key)
    {
        section=5;view=key;focusSlot=-1;focus=dragging=0;selected.Clear();bagSelection.Clear();dirty=true;
        page=0;
    }
    private string search="";
    private Dictionary<string,Store> previewStores=new();
    private List<Store> PreviewScope()=>previewStores.Values.Where(s=>Included(s.Key)).ToList();
    private string FirstSortStore()=>settings.TransitOnly?
        LookupKeys().FirstOrDefault(Included)??(Included("bird")?"bird":"bag"):"bag";
    private bool MissingScope=>MissingStock().Any();
    private bool MissingLive=>MissingStock(liveOnly:true).Any();
    private void Contents()
    {
        if(RetainerOnlyPreview && (!stores.ContainsKey(view) || !roster.ContainsKey(view) || !Included(view)))
        {section=0;view="bag";page=0;dirty=true;}
        float navWidth=WorkspaceLayout.Sidebar(ImGui.GetContentRegionAvail().X/Scale)*Scale;
        ImGui.PushStyleColor(ImGuiCol.ChildBg,Rgb(colors.Base));
        bool navVisible=ImGui.BeginChild("##sections",new Vector2(navWidth,0),false);
        ImGui.PopStyleColor();
        try { if(navVisible)Navigation(); }
        finally { ImGui.EndChild(); }
        if(Running)return;
        string? localKey=BagOnlyPreview?"bag":RetainerOnlyPreview?view:section==6?"supplies":null;
        if((dirty || plannedLocal!=localKey || plannedQuick!=quickMode || plannedTarget!=sortTarget) && stores.TryGetValue("bag",out var pack))
        {
            familyView=null;capacityTrial=null;capacityChoice=0;
            bool enteringRetainer=RetainerOnlyPreview && plannedLocal!=localKey;
            plannedLocal=localKey;plannedQuick=quickMode;plannedTarget=sortTarget;
            previewStores=LookupStores().Select(s=>s.ForPreview(x=>Make(x.Id,x.Hq,x.Count,x.Locked))).ToDictionary(s=>s.Key);
            stockIndex=new StockIndex(previewStores.Values,Included);
            supplyTree=settings.Targets.Count==0?new():SupplyTree.Calculate(stockIndex,settings,Recipes);
            refreshResults=true;
            plan=BagOnlyPreview?Planner.BagOnly(pack.Slots,settings,Info):
                RetainerOnlyPreview?Planner.RetainerOnly(pack,stores[view],settings,Info):
                (section==6?MissingLive:MissingScope)?(section==0?LocalFreePreview():null)??
                    new(PreviewScope().ToDictionary(s=>s.Key,s=>s.Slots),["尚未读全所选仓库，仅显示已读库存。"]):
                section==6?Restock.Build(Scope(),settings,supplyTree,Name):CrossPlan(PreviewScope(),quick:quickMode,goal:plannedTarget);
            analysis=localKey==null && !MissingScope?SpaceAnalysis.Analyze(PreviewScope(),plan):[];
            mergeEstimate=mergeTrial=null;
            spaceBreakdown=null;
            if(mergePicks.Count>0 && localKey==null && !MissingScope)
                foreach(var key in mergePicks.Keys.Except(analysis.Where(r=>r.Potential>0).Select(r=>new MergeKey(r.Id,r.Hq))).ToArray())
                    mergePicks.Remove(key);
            if(enteringRetainer)
            {
                int first=Enumerable.Range(0,stores[view].Slots.Length)
                    .FirstOrDefault(i=>plan.Result[view][i]!=stores[view].Slots[i],0);
                page=Math.Max(0,first)/35;
            }
            dirty=false;
        }
        if(sortChoice.TakeReview() && section==0 && !demo && !dirty && error=="")PrepareSort();
        Same();
        var line=ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(line-new Vector2(3*Scale,0),line+new Vector2(-3*Scale,ImGui.GetContentRegionAvail().Y),ImGui.GetColorU32(Rgb(colors.Edge)));
        ImGui.SetCursorPosX(ImGui.GetCursorPosX()+5*Scale);
        int active=section;
        bool footer=section!=SettingsPage && section!=3 && section!=ArmoryPage && section!=GalleryPage && section!=CompanyPage && !(EquipmentPage && ReviewingGear);
        float body=footer?Math.Max(100*Scale,ImGui.GetContentRegionAvail().Y-ImGui.GetFrameHeight()-18*Scale):0;
        ImGui.BeginGroup();
        ImGui.PushStyleColor(ImGuiCol.ChildBg,Rgb(colors.Base));
        bool visible=ImGui.BeginChild("##workspace"+active,new Vector2(0,body),false);
        ImGui.PopStyleColor();
        try { if(visible)Workspace(); }
        finally { ImGui.EndChild(); }
        EndDepositDrag();
        if(!Running && active==section)
        {
            DrawDepositEditor();
            if(footer && !(EquipmentPage && ReviewingGear))
            {
                ImGui.Separator();
                ActionBar();
            }
        }
        ImGui.EndGroup();
        if(!Running)ConfirmDeleteGroup();
        if(!Running)SortConfirmation();
    }

    private void ActionBar()
    {
        if(InKits && kitCopy is {} copy){KitCopyActions(copy);return;}
        if(section==1 && boardTab==0 && shelfProposal!=null && !MissingScope && !requiresRead && error=="")
        {ProposalActions(shelfProposal);return;}
        if(demo)
        {
            ImGui.AlignTextToFramePadding();ImGui.TextColored(Gold,"示例模式 · 仅预览，不移动物品");
            RightButtons("重置示例","返回角色");
            if(Button("重置示例"))Reset(true);
            Same();if(Button("返回角色"))Reset(false);
            return;
        }
        if(EquipmentPage){GearActions();return;}
        if(InKits){KitActions();return;}
        if(section==SpacePage){SpaceActions();return;}
        bool local=BagOnlyPreview || RetainerOnlyPreview;
        bool need=!local && (requiresRead || (section==6?MissingLive:MissingScope && !LocalFreePlan));
        string read=BagOnlyPreview?"刷新背包":RetainerOnlyPreview?"返回整理预览":need?"读取库存":"刷新库存";
        bool rules=section is 2 or 3;
        bool cross=section is 0 or 1;
        string start=rules?"查看整理预览":BagOnlyPreview?"开始排背包":RetainerOnlyPreview?"开始排此仓":
            section==6?"只补材料":"开始整理";
        float gap=ImGui.GetStyle().ItemSpacing.X;
        float extra=(settings.TransitOnly?0:ImGui.GetFrameHeight()+Scale)+ImGui.CalcTextSize(SortModeLabel).X+gap;
        float summaryRoom=ImGui.GetContentRegionAvail().X-ImGui.CalcTextSize(read).X-ImGui.CalcTextSize(start).X
            -4*ImGui.GetStyle().FramePadding.X-extra-3*gap-3*Scale;
        ImGui.AlignTextToFramePadding();
        if(local)ImGui.TextColored(Gold,$"单仓整理    {Label(view)}    仅换位");
        else
        {
            int n=LookupKeys().Count(Included);
            bool transit=settings.TransitOnly && section!=6;
            string scopeLabel=string.Join("  +  ",new[]{transit?"":"背包",n>0?$"{n} 名雇员":"",Included("bird")?"鸟包":""}.Where(x=>x!=""));
            if(scopeLabel=="")scopeLabel="未选仓库";
            if(!cross || WorkspaceLayout.Fits(summaryRoom,ImGui.CalcTextSize(scopeLabel).X+ImGui.CalcTextSize("背包空位  140 → 140").X,gap))
            {
                Text(scopeLabel);
                summaryRoom-=ImGui.CalcTextSize(scopeLabel).X+gap;
                Same();
            }
            if(need)ImGui.TextColored(Amber,"待重新读取");
            else if(section==6)Hint($"备料目标  {settings.Targets.Count} 种");
            else if(rules)ImGui.TextDisabled(saved==""?"修改自动保存":saved);
            else if(stores.TryGetValue("bag",out var pack) && plan.Result.TryGetValue("bag",out var end))
                Hint(transit?$"可借 {pack.Slots.Count(x=>x==null)} 格":$"背包空位  {pack.Slots.Count(x=>x==null)} → {end.Count(x=>x==null)}");
            else ImGui.TextDisabled("等待库存");
            if(cross && !need && previewStores.Values.Any(s=>s.Cached && Included(s.Key)))
            {
                float left=summaryRoom-ImGui.GetItemRectSize().X-gap;
                string label=left>=ImGui.CalcTextSize("含缓存 · 执行时核对").X?"含缓存 · 执行时核对":"含缓存";
                if(left>=ImGui.CalcTextSize(label).X){Same();ImGui.TextDisabled(label);}
                else if(ImGui.IsItemHovered())ImGui.SetTooltip("含缓存 · 执行时核对");
            }
        }
        if(cross)RightButtons(extra,read,start);
        else RightButtons(read,start);
        if(Button(read,need))
        {
            if(BagOnlyPreview){nextRead=0;dirty=true;}
            else if(RetainerOnlyPreview)section=0;
            else StartTour();
            return;
        }
        if(!local && ImGui.IsItemHovered())ImGui.SetTooltip(StartLabel()+"，不会移动物品");
        Same();
        if(cross){StartSortButton();return;}
        if(Primary(start))
        {
            if(rules)Navigate(0);
            else PrepareSort();
        }
    }

    private void Workspace()
    {
        if(section==SettingsPage){DefaultsPage();return;}
        if(section==CompanyPage){DrawCompanyPage();return;}
        if(error!="") {ImGui.TextColored(Amber,error);Same();if(Button("重试")) Open();return;}
        if(!stores.ContainsKey("bag")) {BellBar();ImGui.TextDisabled("登录后读取背包，也可查看四雇员示例。");return;}
        if(tourFailed)
        {
            ImGui.PushStyleColor(ImGuiCol.Text,Amber);
            ImGui.PushTextWrapPos(0);
            Text(tourNotice);
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
            if(failedStep is {} step)
            {
                if(Button("临时保护这一步的物品"))
                {
                    sessionLocks.Add(step.Item.Id);
                    if(step.Other!=null)sessionLocks.Add(step.Other.Id);
                    failedStep=null;
                    InvalidateSnapshots();
                    return;
                }
                Same();ImGui.TextDisabled("同编号物品含 HQ 和 NQ 均留在原位，重新读取后生效。");
            }
        }
        if(sessionLocks.Count!=0)
        {
            if(Button("解除临时保护")){sessionLocks.Clear();InvalidateSnapshots();return;}
            Same();ImGui.TextWrapped("临时保护    "+string.Join("、",sessionLocks.Select(Name)));
        }
        if(section is GalleryPage or 6 && !demo && !GalleryReady){Hint("正在切换区域，稍后重新核对库存。");return;}
        if(section==GalleryPage){DrawGallery();return;}
        if(section==ArmoryPage){DrawArmory();return;}
        if(EquipmentPage || section==SpacePage)
        {
            if(dirty){Hint("正在更新库存…");return;}
            if(!tourFailed && !ReviewingGear && tourNotice!="" && section==noticePage)
            {
                if(ImGui.SmallButton("收起"))tourNotice="";
                Same();ImGui.TextWrapped(tourNotice);
            }
            var scope=PreviewScope();
            if(EquipmentPage)DrawGearReport(scope);
            else DrawSpacePage(scope);
            return;
        }
        if(section==1)
        {
            if(boardTab==2)
            {
                if(Button("返回预览")){Navigate(0);return;}
                Same();ImGui.TextColored(Gold,"整理建议");
                BoardAdvice(BoardData());
            }
            else PreferencesPage();
            return;
        }
        if(section==3) {SpecialGroups();return;}
        if(section==2)
        {
            if(InKits && kitCopy is {} copy){DrawKitCopy(copy);return;}
            if(StorageTabs())return;
            ImGui.Separator();
            if(InKits){SupplyStatus();KitWindow();}
            else Favorites();
            return;
        }
        if(section==6) {SupplyWindow();return;}
        if(PreviewModes())return;
        if(plan.Block is {} blocked && section==0)
        {
            ImGui.TextColored(Amber,$"预览未应用 · {Name(blocked.Item.Id)} {blocked.Item.Grade} 还需 {blocked.Slots} 格");
            if(focus!=0 && !showWarnings)
            {
                Same();if(ImGui.SmallButton("查看满仓原因"))showWarnings=true;
            }
        }
        else if(!showWarnings && plan.Warnings.FirstOrDefault()?.StartsWith("预览未应用")==true)
            ImGui.TextWrapped(plan.Warnings[0]);
        Preview();
    }

    private void InvalidateSnapshots()
    {
        ClearGridSelection();
        previewRead=null;
        stores.Clear();manual.Clear();nextRead=0;requiresRead=dirty=true;
        section=0;view="bag";page=0;
        tourFailed=true;tourNotice="临时保护已更改，请重新读取并预览。";
    }

    private void Preview()
    {
        var rows=previewStores.Values.Where(s=>plannedLocal==null || s.Key==plannedLocal).ToList();
        if(!rows.Any(s=>s.Key==view)) {view="bag";page=0;}
        var count=rows.Count;
        float w=ImGui.GetContentRegionAvail().X;
        int columns=WorkspaceLayout.Columns(w/Scale,count,132,8);
        float width=(w-(columns-1)*7*Scale)/columns;
        if(section==0)
        {
            DailyScope();
            if(dirty || section!=0)return;
        }
        else for(int n=0;n<count;n++)
        {
            if(n%columns!=0) Same();
            var s=rows[n];
            plan.Result.TryGetValue(s.Key,out var slots);
            ImGui.PushID(s.Key);
            bool active=s.Key==view;
            int cap=s.Slots.Length;
            int occupied=s.Slots.Count(x=>x!=null);
            int planned=slots?.Count(x=>x!=null)??occupied;
            float tabHeight=2*ImGui.GetTextLineHeight()+20*Scale;
            if(ImGui.InvisibleButton("##warehouse",new Vector2(width,tabHeight)))
            {
                view=s.Key;page=0;focusSlot=-1;dragging=focus=0;selected.Clear();bagSelection.Clear();
            }
            var a=ImGui.GetItemRectMin();var b=ImGui.GetItemRectMax();
            var canvas=ImGui.GetWindowDrawList();
            if(active || ImGui.IsItemHovered())
                canvas.AddRectFilled(a,b,ImGui.GetColorU32(Rgb(active?colors.Panel:colors.Field)),5*Scale);
            float inset=8*Scale;
            string title=s.Name;
            string marker=s.Key=="bag" && settings.TransitOnly && section==0?"仅中转":s.Cached?"缓存":"";
            float available=width-2*inset-ImGui.CalcTextSize(marker).X-4*Scale;
            if(ImGui.CalcTextSize(title).X>available)
            {
                while(title.Length>1 && ImGui.CalcTextSize(title+"…").X>available)title=title[..^1];
                title+="…";
            }
            canvas.AddText(a+new Vector2(inset,5*Scale),ImGui.GetColorU32(active?Aqua:Rgb(colors.Ink)),title);
            if(marker!="")canvas.AddText(new(b.X-inset-ImGui.CalcTextSize(marker).X,a.Y+5*Scale),ImGui.GetColorU32(Rgb(colors.Muted)),marker);
            string used=WorkspaceLayout.CapacityLabel(occupied,slots==null?null:planned,cap);
            if(ImGui.CalcTextSize(used).X>width-2*inset)used=used.Replace(" ","");
            canvas.AddText(a+new Vector2(inset,8*Scale+ImGui.GetTextLineHeight()),ImGui.GetColorU32(Rgb(colors.Muted)),used);
            var left=new Vector2(a.X+inset,b.Y-6*Scale);
            var length=width-2*inset;
            canvas.AddRectFilled(left,left+new Vector2(length,3*Scale),ImGui.GetColorU32(Rgb(colors.Edge) with {W=0.36f}),2*Scale);
            if(planned>0 && cap>0)
                canvas.AddRectFilled(left,left+new Vector2(length*planned/cap,3*Scale),
                    ImGui.GetColorU32(slots==null?Rgb(colors.Muted):planned==cap?Amber:active?Aqua:Gold),2*Scale);
            if(section==0 && view=="bag" && !settings.TransitOnly)DropTarget(s.Key);
            if(ImGui.IsItemHovered()) ImGui.SetTooltip($"{s.Name}   {(s.Cached?"本机缓存 ":"")}{s.Time:yyyy-MM-dd HH:mm:ss}   ·   整理前 → 整理后 / 容量");
            ImGui.PopID();
        }
        var current=previewStores[view];
        var before=current.Slots;
        bool included=plan.Result.TryGetValue(view,out var after);after??=before;
        int pages=(before.Length+34)/35;
        page=Math.Clamp(page,0,pages-1);
        bool Match(Stack? x)=>x!=null && (Name(x.Id).Contains(search,StringComparison.OrdinalIgnoreCase) ||
            x.Id.ToString().Contains(search));
        int Hits(int p)
        {
            int n=0;
            for(int i=p*35;i<Math.Min((p+1)*35,before.Length);i++)
                if(search==""?before[i]!=after[i]:Match(before[i]) || Match(after[i]))n++;
            return n;
        }
        for(int p=0;p<pages;p++)
        {
            if(p>0) Same();
            int hits=Hits(p);
            if(hits>0)ImGui.PushStyleColor(ImGuiCol.Text,Gold);
            var pageName=WorkspaceLayout.PageLabel(view,before.Length,p);
            if(ViewTab($"{pageName}###page{p}",p==page))page=p;
            if(hits>0)ImGui.PopStyleColor();
            if(ImGui.IsItemHovered())ImGui.SetTooltip($"{pageName}   {hits} 个"+(search==""?"变化格位":"匹配格位"));
        }
        Flow(100*Scale);ImGui.Checkbox("突出变化",ref changesOnly);
        if(ImGui.IsItemHovered()) ImGui.SetTooltip("淡化未变化格位。橙角为整理前，青角为整理后。");
        Flow(222*Scale);ImGui.SetNextItemWidth(155*Scale);
        if(ImGui.InputTextWithHint("##find","物品名或 ID",ref search,64) && search!="" && Hits(page)==0)
            page=Enumerable.Range(0,pages).FirstOrDefault(p=>Hits(p)>0,page);
        if(search!=""){Same();if(Button("清除"))search="";}
        SaleSelectionBar();
        if(section==0 && view=="bag" && !settings.TransitOnly)
        {
            if(deposits.Count>0)
            {
                Flow(DepositPick.SelectionLabel(deposits.Count));
                if(Button(DepositPick.SelectionLabel(deposits.Count))){OpenDepositList();return;}
            }
            if(depositNotice!="")ImGui.TextColored(Amber,depositNotice);
            else if(bagSelection.Count>1)Hint($"已选背包 {bagSelection.Count} 格    右键批量入库");
        }
        if(section==0 && !current.Cached && roster.ContainsKey(view) && Included(view))
        {
            Flow("仅排此仓");if(Button("仅排此仓")){ShowRetainerPreview(view);return;}
        }
        if(current.Cached)ImGui.TextColored(Gold,$"本机缓存    {current.Time:yyyy-MM-dd HH:mm}    访问时核对，有变化自动重算。");
        else if(!Ordered(view))
            ImGui.TextColored(Amber,"未取得游戏显示顺序，当前使用原槽位。请打开物品栏重新读取。");
        if(!included) ImGui.TextColored(Amber,"本仓库未参与整理，左右均为原布局。");
        float room=ImGui.GetContentRegionAvail().Y;
        float h=Math.Max(310*Scale,room-(tourNotice!="" && !tourFailed || cacheIssue!=""?31:3)*Scale);
        bool below=WorkspaceLayout.StackInspector(w/Scale);
        if(below)h=Math.Max(310*Scale,h-206*Scale);
        float size=WorkspaceLayout.Cell(w/Scale,h/Scale)*Scale;
        float gridWidth=below?(w-7*Scale)/2:5*size+42*Scale;
        GridPanel(before,after,false,size,gridWidth,h);
        Same();GridPanel(after,before,true,size,gridWidth,h);
        if(!below)Same();
        float detailHeight=below?Math.Max(200*Scale,ImGui.GetContentRegionAvail().Y-3*Scale):h;
        if(Panel(showWarnings?"##warnings":"##detail",0,detailHeight))
        {
            if(section==0 && plan.Block is {} issue && (showWarnings || focus==0))
            {
                if(showWarnings && focus!=0 && ImGui.SmallButton("返回物品"))showWarnings=false;
                DrawCapacityBlock(issue);
            }
            else if(showWarnings)
            {
                ImGui.TextColored(Gold,$"整理提示  {plan.Warnings.Count}");
                Same();if(ImGui.SmallButton("返回详情"))showWarnings=false;
                ImGui.Separator();
                int redirected=plan.Warnings.Count(x=>x.Contains("目标已满，另放"));
                if(redirected>0 && section==0)
                {
                    ImGui.TextWrapped($"{redirected} 项因首选仓已满而另放。可在整理建议里检查分散的同类。");
                    if(ImGui.SmallButton("查看整理建议")){ChangeBoardTab(2);Navigate(1);}
                    ImGui.Separator();
                }
                foreach(var note in plan.Warnings.Where(x=>redirected==0 || !x.Contains("目标已满，另放")))ImGui.TextWrapped(note);
                if(redirected>0 && ImGui.CollapsingHeader($"另放明细  {redirected}"))
                    foreach(var note in plan.Warnings.Where(x=>x.Contains("目标已满，另放")))ImGui.TextWrapped(note);
            }
            else if(focus!=0)
            {
                Inspector();
                ImGui.Separator();ImGui.TextColored(Gold,"本次预览 · 按品质查看数量与位置");
                ImGui.PushTextWrapPos(0);
                try { Movement(focus); }
                finally { ImGui.PopTextWrapPos(); }
                if(ImGui.SmallButton("取消选择"))ClearGridSelection();
            }
            else
            {
                int changed=0,here=0;
                for(int i=0;i<before.Length;i++)
                {
                    if(before[i]==after[i])continue;
                    changed++;if(i/35==page)here++;
                }
                ImGui.TextColored(Gold,$"{Label(view)}   ·   变化 {changed} 格");
                ImGui.TextDisabled($"{WorkspaceLayout.PageLabel(view,before.Length,page)} 变化 {here} 格    读取 {current.Time:HH:mm:ss}");
                if(search!="")Hint($"本页匹配 {Hits(page)} 格，悬停页码查看其他页");
                int freed=before.Count(x=>x!=null)-after.Count(x=>x!=null);
                if(freed!=0)ImGui.TextColored(freed>0?Aqua:Amber,freed>0?$"腾出 {freed} 格":$"新增占用 {-freed} 格");
                if(view=="bag" && included)
                {
                    static int Last(Stack?[] slots)=>Array.FindLastIndex(slots,x=>x!=null)+1;
                    Hint($"最后占用格    {Last(before)} → {Last(after)}");
                }
                ImGui.TextWrapped(section==0 && view=="bag"?
                    settings.TransitOnly?"原物品和位置保持不变。只借空格中转，完成后归还。":"Ctrl 多选，右键加入自定义分组或指定去向。拖到仓库仅本次存入。":
                    "悬停查看去向。Ctrl 多选，右键加入自定义分组或指定去向。");
                if(included && ImGui.CollapsingHeader("查看仓内分类"))FamilyPreview(before,after);
            }
        }
        EndPanel();
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left))dragging=0;
        if(!tourFailed && tourNotice!="")ImGui.TextWrapped(tourNotice);
        if(cacheIssue!="")ImGui.TextColored(Amber,cacheIssue);
    }
    private void Capacity(Stack?[] slots)
    {
        float width=ImGui.GetContentRegionAvail().X;
        var pos=ImGui.GetCursorScreenPos();
        var list=ImGui.GetWindowDrawList();
        list.AddRectFilled(pos,pos+new Vector2(width,5*Scale),ImGui.GetColorU32(Rgb(colors.Field)),3);
        int used=slots.Count(s=>s!=null);
        if(used!=0)list.AddRectFilled(pos,pos+new Vector2(width*used/slots.Length,5*Scale),
            ImGui.GetColorU32(used==slots.Length?Amber:Aqua),3);
        ImGui.Dummy(new Vector2(width,6*Scale));
    }
    private void GridPanel(Stack?[] slots,Stack?[] other,bool after,float size,float width,float height)
    {
        if(Panel(after?"##after":"##before",width,height))
        {
            int used=slots.Count(x=>x!=null);
            ImGui.TextColored(after?Aqua:Gold,after?"整理后":"整理前");
            Same();Text($"  {used}/{slots.Length}   空 {slots.Length-used} 格");
            Capacity(slots);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing,new Vector2(3)*Scale);
            Grid(slots,other,after,size);
            ImGui.PopStyleVar();
        }
        EndPanel();
    }
}
