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
                return (x.Group,info.Category,info.Sub);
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
                ImGui.SetTooltip($"{settings.GroupName(row.Group)}  ›  {row.Name}\n整理后第 {string.Join("、",pages.Select(p=>p+1))} 页"+
                    (pages.Length>1?"，重复点击切换页面":""));
        }
    }
    private void ShowRetainerPreview(string key)
    {
        section=5;view=key;focusSlot=-1;focus=dragging=0;selected.Clear();bagSelection.Clear();dirty=true;
        page=0;
    }
    private string search="";
    private IEnumerable<Store> OrderedStores()
    {
        if(stores.TryGetValue("bag",out var bag)) yield return bag;
        foreach(var key in roster.Keys)
            if(stores.TryGetValue(key,out var store)) yield return store;
        if(stores.TryGetValue("bird",out var bird)) yield return bird;
    }
    private Dictionary<string,Store> previewStores=new();
    private List<Store> PreviewScope()=>previewStores.Values.Where(s=>Included(s.Key)).ToList();
    private bool MissingScope=>!stores.ContainsKey("bag") || Included("bird") && !stores.ContainsKey("bird") && !FromDisk("bird") ||
        !settings.NoRetainers && (!LookupKeys().Any() || LookupKeys().Any(k=>Included(k) && !stores.ContainsKey(k) && !FromDisk(k)));
    private bool MissingLive=>!stores.ContainsKey("bag") || Included("bird") && !stores.ContainsKey("bird") ||
        !settings.NoRetainers && (roster.Count==0 || roster.Keys.Any(k=>Included(k) && !stores.ContainsKey(k)));
    private void Contents()
    {
        if(RetainerOnlyPreview && (!stores.ContainsKey(view) || !roster.ContainsKey(view) || !Included(view)))
        {section=1;view="bag";page=0;dirty=true;}
        string? localKey=BagOnlyPreview?"bag":RetainerOnlyPreview?view:section==6?"supplies":null;
        if((dirty || plannedLocal!=localKey) && stores.TryGetValue("bag",out var pack))
        {
            familyView=null;
            bool enteringRetainer=RetainerOnlyPreview && plannedLocal!=localKey;
            plannedLocal=localKey;
            previewStores=LookupStores().Select(s=>s.ForPreview(x=>Make(x.Id,x.Hq,x.Count,x.Locked))).ToDictionary(s=>s.Key);
            stockIndex=new StockIndex(previewStores.Values,Included);
            supplyTree=settings.Targets.Count==0?new():SupplyTree.Calculate(stockIndex,settings,Recipes);
            refreshResults=true;
            plan=BagOnlyPreview?Planner.BagOnly(pack.Slots,settings,Info):
                RetainerOnlyPreview?Planner.RetainerOnly(pack,stores[view],settings,Info):
                (section==6?MissingLive:MissingScope)?new(PreviewScope().ToDictionary(s=>s.Key,s=>s.Slots),["尚未读全所选仓库，仅显示已读库存。"]):
                section==6?Restock.Build(Scope(),settings,supplyTree,Name):CrossPlan(PreviewScope());
            if(enteringRetainer)
            {
                int first=Enumerable.Range(0,stores[view].Slots.Length)
                    .FirstOrDefault(i=>plan.Result[view][i]!=stores[view].Slots[i],0);
                page=Math.Max(0,first)/35;
            }
            dirty=false;
        }
        if(Navigation())return;
        ImGui.Separator();
        float body=Math.Max(160*Scale,ImGui.GetContentRegionAvail().Y-ImGui.GetFrameHeight()-16*Scale);
        ImGui.PushStyleColor(ImGuiCol.ChildBg,Rgb(colors.Base));
        bool visible=ImGui.BeginChild("##workspace"+section,new Vector2(0,body),false);
        ImGui.PopStyleColor();
        try { if(visible)Workspace(); }
        finally { ImGui.EndChild(); }
        EndDepositDrag();
        if(Running)return;
        DrawDepositEditor();
        ImGui.Separator();
        ActionBar();
        SortConfirmation();
    }

    private bool Navigation()
    {
        bool Tab(int id,string label)
        {
            bool active=section==id;
            if(id!=1)Same();
            ImGui.PushStyleColor(ImGuiCol.Button,Rgb(active?colors.Field:colors.Base));
            ImGui.PushStyleColor(ImGuiCol.Border,Rgb(active?colors.Edge:colors.Base));
            bool pressed=ImGui.Button(label,new Vector2(Math.Max(100*Scale,ImGui.CalcTextSize(label).X+30*Scale),34*Scale));
            ImGui.PopStyleColor(2);
            if(active)
            {
                var a=ImGui.GetItemRectMin();var b=ImGui.GetItemRectMax();
                ImGui.GetWindowDrawList().AddLine(new(a.X+6*Scale,b.Y-2*Scale),b-new Vector2(6,2)*Scale,
                    ImGui.GetColorU32(Gold),3*Scale);
            }
            if(!pressed || active)return false;
            if(id==1 && !demo)OpenScope();
            else section=id;
            if(id==2)OpenFavorites();
            if(id==3)largePreview=false;
            return true;
        }
        if(Tab(1,"仓库分配") || Tab(3,"分类规则") || Tab(2,$"背包规则  {settings.Rules.Count+settings.NoBag.Count}") ||
            Tab(6,"查找与备料") || Tab(0,"整理预览"))return true;
        Same();
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(),ImGui.GetWindowWidth()-224*Scale));
        if(Button("仅排背包",BagOnlyPreview))
        {
            section=4;view="bag";page=0;focusSlot=-1;focus=dragging=0;selected.Clear();bagSelection.Clear();return true;
        }
        Same();
        if(Button(demo?"返回角色":"试用示例")){Reset(!demo);return true;}
        return false;
    }

    private void ActionBar()
    {
        bool local=BagOnlyPreview || RetainerOnlyPreview;
        bool need=!local && (requiresRead || (section==6?MissingLive:MissingScope));
        var read=BagOnlyPreview?"刷新背包":RetainerOnlyPreview?"返回仓库分配":need?"读取并预览":"刷新库存";
        var start=BagOnlyPreview?"开始排背包":RetainerOnlyPreview?"开始排此仓":section==6?"只补材料":"开始整理";
        float space=ImGui.CalcTextSize(read+start).X+94*Scale;
        float right=ImGui.GetContentRegionAvail().X-space;
        ImGui.AlignTextToFramePadding();
        if(demo)ImGui.TextColored(Gold,"示例模式    只预览，不移动物品");
        else if(local)ImGui.TextColored(Gold,$"单仓整理    {Label(view)}    仅换位");
        else
        {
            int n=LookupKeys().Count(Included);
            Text("背包"+(n>0?$"  +  {n} 名雇员":"")+(Included("bird")?"  +  鸟包":""));
            Same();
            if(need)ImGui.TextColored(Amber,"待重新读取");
            else if(stores.TryGetValue("bag",out var pack) && plan.Result.TryGetValue("bag",out var end))
                ImGui.TextColored(Aqua,$"背包空位  {pack.Slots.Count(x=>x==null)} → {end.Count(x=>x==null)}");
            if(section==6){Same();Hint($"全部备料目标  {settings.Targets.Count} 种");}
            else if(previewStores.Values.Any(s=>s.Cached && Included(s.Key))){Same();ImGui.TextColored(Gold,"含缓存 · 整理时核对");}
            else if(saved!="" && right>490*Scale){Same();ImGui.TextDisabled(saved);}
        }
        Same();ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(),right));
        if(demo){if(Button("重置示例"))Reset(true);return;}
        if(Button("  "+read+"  ",need))
        {
            if(BagOnlyPreview){nextRead=0;dirty=true;}
            else if(RetainerOnlyPreview)section=1;
            else StartTour();
            return;
        }
        if(!local && ImGui.IsItemHovered())ImGui.SetTooltip(StartLabel()+"，不会移动物品");
        Same();
        if(Primary("  "+start+"  "))PrepareSort();
    }

    private void Workspace()
    {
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
        if(section==1)
        {
            BellBar();Board();return;
        }
        if(section==3) {Assignments();return;}
        if(section==2) {Favorites();return;}
        if(section==6) {SupplyWindow();return;}
        Preview();
    }

    private void InvalidateSnapshots()
    {
        previewRead=null;
        stores.Clear();manual.Clear();nextRead=0;requiresRead=dirty=true;
        section=1;view="bag";page=0;
        tourFailed=true;tourNotice="临时保护已更改，请重新读取并预览。";
    }

    private void Preview()
    {
        var rows=previewStores.Values.Where(s=>plannedLocal==null || s.Key==plannedLocal).ToList();
        if(!rows.Any(s=>s.Key==view)) {view="bag";page=0;}
        var count=rows.Count;
        float w=ImGui.GetContentRegionAvail().X;
        int columns=Math.Min(count,Math.Max(1,(int)(w/(169*Scale))));
        float width=(w-(columns-1)*7*Scale)/columns;
        for(int n=0;n<count;n++)
        {
            if(n%columns!=0) Same();
            var s=rows[n];
            string used=plan.Result.TryGetValue(s.Key,out var slots)?
                $"{s.Slots.Count(x=>x!=null)} → {slots.Count(x=>x!=null)} / {slots.Length}":"未参与";
            ImGui.PushID(s.Key);
            var viewAtStart=view;
            if(s.Key==view) ImGui.PushStyleColor(ImGuiCol.Button,Rgb(colors.Active));
            string label=BagOnlyPreview?"仅调整背包格位    不拆合堆，不访问雇员和鸟包":
                RetainerOnlyPreview?$"仅排 {s.Name}    {used}    只在该雇员仓内换位，不存取物品":s.Name+"    "+used;
            if(s.Cached){used="缓存  "+used;label=s.Name+"    "+used;}
            bool twoLines=ImGui.CalcTextSize(label).X>width-22*Scale;
            if(ImGui.Button(twoLines?s.Name+"\n"+used:label,new Vector2(width,43*Scale)))
            {
                view=s.Key;page=0;focusSlot=-1;dragging=focus=0;selected.Clear();bagSelection.Clear();
            }
            if(s.Key==view && ImGui.GetItemRectSize().X>0)
            {
                var a=ImGui.GetItemRectMin(); var b=ImGui.GetItemRectMax();
                ImGui.GetWindowDrawList().AddLine(new(a.X+5,b.Y-1),new(b.X-5,b.Y-1),ImGui.GetColorU32(Gold),2);
            }
            if(section==0 && view=="bag")DropTarget(s.Key);
            if(ImGui.IsItemHovered()) ImGui.SetTooltip($"{s.Name}   {s.Time:yyyy-MM-dd HH:mm:ss}   ·   整理前 → 整理后 / 容量");
            ImGui.PopID();
            if(viewAtStart==s.Key) ImGui.PopStyleColor();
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
            if(Button($"{p+1}  ·  {hits}###page{p}",p==page)) page=p;
            if(hits>0)ImGui.PopStyleColor();
            if(ImGui.IsItemHovered())ImGui.SetTooltip($"第 {p+1} 页   {hits} 个"+(search==""?"变化格位":"匹配格位"));
        }
        Same();ImGui.Checkbox("突出变化",ref changesOnly);
        if(ImGui.IsItemHovered()) ImGui.SetTooltip("淡化未变化格位。橙角为整理前，青角为整理后。");
        Same();ImGui.SetNextItemWidth(155*Scale);
        if(ImGui.InputTextWithHint("##find","物品名或 ID",ref search,64) && search!="" && Hits(page)==0)
            page=Enumerable.Range(0,pages).FirstOrDefault(p=>Hits(p)>0,page);
        Same();if(Button("清空"))search="";
        if(section==0 && view=="bag")
        {
            Same();if(Button(DepositPick.SelectionLabel(deposits.Count),deposits.Count>0)){OpenDepositList();return;}
            if(depositNotice!="")ImGui.TextColored(Amber,depositNotice);
            else if(bagSelection.Count>1)Hint($"已选 {bagSelection.Count} 格    拖到上方仓库指定去向，右键可批量设置数量");
        }
        if(section==0 && !current.Cached && roster.ContainsKey(view) && Included(view))
        {
            Same();if(Button("仅排此仓")){ShowRetainerPreview(view);return;}
        }
        if(current.Cached)ImGui.TextColored(Gold,$"本机缓存    {current.Time:yyyy-MM-dd HH:mm}    访问时核对，有变化自动重算。");
        else if(!Ordered(view))
            ImGui.TextColored(Amber,"未取得游戏显示顺序，当前使用原槽位。请打开物品栏重新读取。");
        if(!included) ImGui.TextColored(Amber,"本仓库未参与整理，左右均为原布局。");
        float room=ImGui.GetContentRegionAvail().Y;
        float h=Math.Max(348*Scale,room-42*Scale);
        float size=Math.Clamp(Math.Min((w-395*Scale)/10,(h-83*Scale)/7),35*Scale,56*Scale);
        float gridWidth=5*size+42*Scale;
        GridPanel(before,after,false,size,gridWidth,h);
        Same();GridPanel(after,before,true,size,gridWidth,h);
        Same();
        if(Panel("##detail",0,h))
        {
            if(focus!=0)
            {
                Inspector();
                ImGui.Separator();ImGui.TextColored(Gold,"同名物品总量变化");
                Movement(focus);
                if(ImGui.SmallButton("取消选择")) {focus=0;selected.Clear();bagSelection.Clear();focusSlot=-1;}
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
                ImGui.TextDisabled($"第 {page+1} 页变化 {here} 格    读取 {current.Time:HH:mm:ss}");
                if(search!="")Hint($"本页匹配 {Hits(page)} 格，页码旁显示匹配格数");
                int freed=before.Count(x=>x!=null)-after.Count(x=>x!=null);
                if(freed!=0)ImGui.TextColored(freed>0?Aqua:Amber,freed>0?$"腾出 {freed} 格":$"新增占用 {-freed} 格");
                if(view=="bag" && included)
                {
                    static int Last(Stack?[] slots)=>Array.FindLastIndex(slots,x=>x!=null)+1;
                    Hint($"最后占用格    {Last(before)} → {Last(after)}");
                }
                ImGui.TextWrapped("悬停看去向，右键改规则。按住 Ctrl 多选，拖到背包格可固定位置。");
                if(section==0 && view=="bag")ImGui.TextWrapped("Ctrl 多选后拖到上方仓库。Shift + 左键加入常用。「仓」表示不放入背包。");
                if(included)FamilyPreview(before,after);
            }
        }
        EndPanel();
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left))dragging=0;
        ImGui.Separator();
        int overflow=plan.Warnings.Count(v=>v.Contains("目标已满"));
        if(plan.Warnings.Count>0)
        {
            if(Button($"查看明细  {plan.Warnings.Count}")) ImGui.OpenPopup("##warnings");
            Same();
            if(overflow==plan.Warnings.Count) ImGui.TextColored(Gold,$"目标仓库已满，{overflow} 条已另行分配");
            else ImGui.TextColored(Amber,plan.Warnings.First(v=>!v.Contains("目标已满")));
            ImGui.SetNextWindowSize(new Vector2(510,325)*Scale,ImGuiCond.Appearing);
            if(ImGui.BeginPopup("##warnings"))
            {
                ImGui.TextColored(Gold,"空间与转存明细");Same();if(Button("关闭"))ImGui.CloseCurrentPopup();
                ImGui.Separator();
                foreach(var note in plan.Warnings) ImGui.TextWrapped(note);
                ImGui.EndPopup();
            }
        }
        else Hint("预览已就绪");
        if(!tourFailed){Same();ImGui.TextDisabled(tourNotice!=""?tourNotice:"预览阶段，尚未移动物品");}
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
