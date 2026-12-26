using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private int editingGroup,classView;
    private string groupFilter="";
    private string classSearch="",categorySearch="",classNotice="";
    private const string GlamTitle="染剂与幻化武器", ShopTitle="商城服装候选";
    private static string SourceLabel(ItemFacts f)=>RelicWeapons.Original(f.Sub)?"肝武本体":RelicWeapons.Replica(f.Sub)?"肝武复制品":
        f.Dye?"成品染剂":f.Glamour?"幻化武器候选":
        f.Shop?"商城服装候选 · 国际服清单":f.Purple?"紫色武器或盾":
        f.Weapon && f.Sub==0?"武器或盾 · 可手动指定":"";

    private string BirdSummary(Stack?[] slots)
    {
        var items=slots.OfType<Stack>().Select(x=>Info(x.Id)).ToArray();
        return $"鸟包   武器和盾 {items.Count(x=>x.Weapon)} 格   成品染剂 {items.Count(x=>x.Dye)} 格"+
            $"   ·   幻化候选 {items.Count(x=>x.Glamour)}   紫色 {items.Count(x=>x.Purple)}   绝武 {items.Count(x=>x.Ultimate)}";
    }

    private void OpenClass(int id)
    {
        if(section!=SettingsPage || preferenceTab!=5 || classicView)groupFilter="";
        for(int parent=settings.ParentOf(id);parent!=0;parent=settings.ParentOf(parent))foldedGroups.Remove(parent);
        section=SettingsPage;preferenceTab=5;classicView=advancedRoutes=false;
        editingGroup=id;classSearch=categorySearch=classNotice="";classPicked.Clear();
        classView=settings.Priority.Any(i=>settings.ParentOf(i)==id)?8:0;
    }
    private void Assignments()
    {
        if(!InitialGroups.HasTree(settings))
        {
            if(Primary("升级分级预设…"))
            {
                preferenceTab=4;Navigate(SettingsPage);PresetAction(ReviewUpgrade);return;
            }
            Flow("新建分类组…");
        }
        if(Button(InitialGroups.HasTree(settings)?"新建自定义组…":"新建分类组…"))ShowSources("newGroup");
        if(ImGui.BeginPopup("newGroup"))
        {
            SourcePicker(null);
            ImGui.EndPopup();
        }
        const string orderHint="单品指定 → 优先自定义组 → 固定预设 → 满仓补位。同级同类型从上往下匹配。";
        Flow(orderHint);ImGui.TextDisabled(orderHint);
        if(!settings.Classes.ContainsKey(editingGroup))OpenClass(settings.Priority[0]);
        if(classView==6 && !settings.Assigned(editingGroup,"bird"))classView=0;
        var panes=Panes(252,298,500,0.23f);
        float h=Math.Max(430*Scale,panes.Detail);
        if(Panel("##list",panes.Width,panes.Stacked?panes.Height:h))
        {
            ImGui.SetNextItemWidth(166*Scale);
            ImGui.InputTextWithHint("##groupQuery","搜索分类或仓库",ref groupFilter,64);
            Same();if(ImGui.SmallButton("清空"))groupFilter="";
            ImGui.TextColored(Gold,"当前格数含子组");
            Same();if(ImGui.SmallButton("收起全部"))CollapseClasses();
            ImGui.Separator();
            DrawClassTree();
        }
        EndPanel();if(!panes.Stacked)Same();
        ImGui.BeginGroup();
        float room=ImGui.GetContentRegionAvail().X;
        bool split=WorkspaceLayout.SideBySideRules(room/Scale);
        if(!largePreview)
        {
            float editorWidth=split?Math.Min(610*Scale,room*0.48f):0;
            if(Panel("##edit"+editingGroup,editorWidth,split?h:h*0.45f))EditClass(editingGroup,settings.Classes[editingGroup]);
            EndPanel();
            if(split)Same();
        }
        if(Panel("##items"+editingGroup,0,largePreview || split?h:h*0.55f-6*Scale))
            MemberList(editingGroup,settings.Classes[editingGroup]);
        EndPanel();ImGui.EndGroup();
    }

    private void EditClass(int id,ClassRule rule)
    {
        var siblings=settings.Priority.Where(i=>settings.ParentOf(i)==rule.Parent && (id>=1000)==(i>=1000)).ToList();
        int order=siblings.IndexOf(id);
        string title=settings.GroupName(id);
        ImGui.SetNextItemWidth(173*Scale);
        if(ImGui.InputTextWithHint("##name","组名",ref title,40)){rule.Name=title;Change();}
        Same();
        bool enabled=rule.Enabled;
        if(ImGui.Checkbox("启用",ref enabled)){rule.Enabled=enabled;Change();}
        if(id>=1000 && PickPrecedence(rule))Change();
        Flow("上移");ImGui.BeginDisabled(order<=0);
        if(Button("上移") && order>0){settings.MoveNear(id,siblings[order-1]);Change();}
        ImGui.EndDisabled();
        Flow("下移");ImGui.BeginDisabled(order+1>=siblings.Count);
        if(Button("下移") && order+1<siblings.Count){settings.MoveNear(id,siblings[order+1]);Change();}
        ImGui.EndDisabled();
        bool builtin=InitialGroups.Known(id);
        string reset=builtin?"重置规则":"删除自定义组";
        Flow(reset);if(Button(reset))ImGui.OpenPopup("remove");
        if(ImGui.BeginPopup("remove"))
        {
            bool blocked=!builtin && settings.Priority.Any(child=>settings.ParentOf(child)==id);
            Text(blocked?"请先将子组移到其他分类或顶层。":"本组的单品指定和排除也会清除。");
            ImGui.BeginDisabled(blocked);
            if(Button("确认"+reset))
            {
                if(!builtin)shelfProposal?.Forget(id);
                settings.RemoveClass(id);Change();OpenClass(builtin?id:settings.Priority[0]);
                ImGui.EndDisabled();ImGui.CloseCurrentPopup();ImGui.EndPopup();return;
            }
            ImGui.EndDisabled();Same();if(Button("取消"))ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if(HierarchyControls(id,rule))return;
        Text("仓库顺序");Same();
        string dest=settings.PrimaryOf(id);
        ImGui.SetNextItemWidth(173*Scale);
        if(ImGui.BeginCombo("##dest",(rule.FollowParent?"随上级 · ":"")+DestinationLabel(id)))
        {
            DestinationMenu(id);
            ImGui.EndCombo();
        }
        bool birdReady=stores.TryGetValue("bird",out var bird) && (demo ||
            Visible("InventoryBuddy") && DateTime.Now-bird.Time<TimeSpan.FromSeconds(2));
        if(settings.Assigned(id,"bird"))
        {
            Flow("只选背包和鸟包");
            if(Button("只选背包和鸟包",!settings.TransitOnly && Included("bird") && settings.NoRetainers))
            {
                settings.NoRetainers=true;settings.UseBird=true;settings.Exclude.Remove("bird");SetParticipation("bag",true);
            }
            if(!Included("bird")) {Flow("加入鸟包");if(Button("加入鸟包")){settings.UseBird=true;settings.Exclude.Remove("bird");Change();}}
            else ImGui.TextDisabled("已选鸟包，读取和整理时会自动分批开窗。");
        }
        else if(dest!="auto" && !SortsStore(dest)){Same();ImGui.TextColored(Amber,"该仓库未参与");}
        ImGui.Separator();
        List<string> sources=[];
        if(builtin && rule.Preset)sources.Add(InitialGroups.Nodes[id].Name);
        if(rule.All)sources.Add("全部物品");
        if(rule.Dyes)sources.Add("成品染剂");
        if(rule.Glamour)sources.Add("幻化武器候选");
        if(rule.Shop)sources.Add("商城服装候选");
        if(rule.Weapons)sources.Add("全部武器和盾");
        if(rule.Purple)sources.Add("紫色武器和盾");
        if(rule.Ultimate)sources.Add("绝武");
        if(UsesRelicSource(rule))sources.Add("肝武");
        ImGui.AlignTextToFramePadding();ImGui.TextColored(Gold,"快捷来源");Same();
        ImGui.SetNextItemWidth(Math.Min(300*Scale,ImGui.GetContentRegionAvail().X));
        string summary=sources.Count switch {0=>"选择预设或物品类型…",1=>sources[0],_=>sources[0]+$" 等 {sources.Count} 项"};
        if(ImGui.BeginCombo("##sources",summary))
        {
            ImGui.TextDisabled("符合任一项即可，武器可能含实战装备");
            void Option(string title,bool value,Action<bool> set)
            {
                if(ImGui.Selectable(title,value,ImGuiSelectableFlags.DontClosePopups)){set(!value);Change();}
            }
            if(builtin)Option("内置分类  "+InitialGroups.Nodes[id].Name,rule.Preset,x=>rule.Preset=x);
            Option("全部物品",rule.All,x=>rule.All=x);
            Option("成品染剂",rule.Dyes,x=>rule.Dyes=x);
            Option("幻化武器候选",rule.Glamour,x=>rule.Glamour=x);
            Option("商城服装候选",rule.Shop,x=>rule.Shop=x);
            Option("全部武器和盾",rule.Weapons,x=>rule.Weapons=x);
            Option("紫色武器和盾",rule.Purple,x=>rule.Purple=x);
            Option("绝武（含盾）",rule.Ultimate,x=>rule.Ultimate=x);
            if(ImGui.BeginMenu("肝武"))
            {
                RelicPicker(rule,()=>Change());
                ImGui.EndMenu();
            }
            ImGui.EndCombo();
        }
        if(sources.Count>1)ImGui.TextWrapped(string.Join("、",sources));
        if(rule.Glamour || rule.Weapons || rule.Purple || rule.Ultimate || UsesRelicSource(rule) || settings.Assigned(id,"bird"))
        {
            if(birdReady)
            {
                Hint(BirdSummary(bird!.Slots));
                var locked=bird!.Slots.OfType<Stack>().Count(x=>x.Locked && Info(x.Id).Weapon);
                if(locked>0)ImGui.TextColored(Amber,$"其中 {locked} 格武器或盾受保护，归组后仍会留在原位。");
            }
            var weapons=birdReady?bird!.Slots.OfType<Stack>()
                .Where(x=>Info(x.Id).Weapon).Select(x=>x.Id).Distinct().ToArray():Array.Empty<uint>();
            ImGui.BeginDisabled(weapons.Length==0);
            if(Button($"收录鸟包现有武器和盾  {weapons.Length} 种"))
            {
                int n=0;
                foreach(var item in weapons)
                {
                    if(settings.ItemGroups.ContainsKey(item) || rule.Excluded.Contains(item))continue;
                    settings.AssignItem(item,id);n++;
                }
                classNotice=$"已收录 {n} 种，保留已有指定和排除。受保护的物品仍保留原位。";
                classView=2;classSearch="";Change();
            }
            ImGui.EndDisabled();
            Flow(196*Scale);ImGui.TextDisabled(birdReady?"按编号收录，含高等级武器":"打开鸟包后可收录");
            if(rule.Glamour)ImGui.TextWrapped("候选包含复制品、之幻梦系列和物品等级 1 的非白色武器及盾。其余请按用途收录。");
        }
        if(rule.Shop)ImGui.TextWrapped($"Teamcraft 国际服商城名单与国服物品表交集，共 {Groups.ShopClothes.Count} 件。仅作候选，无法判断购买记录。");
        int selected=rule.Types.Count+rule.Subs.Count+rule.Branches.Count;
        if(Button($"+ 分类与来源  {selected}"))ShowSources("categories",rule,id);
        if(ImGui.BeginPopup("categories"))
        {
            SourcePicker(rule);
            ImGui.EndPopup();
        }
        if(selected>0)
            ImGui.TextWrapped(string.Join("、",ClassSource.Roots.SelectMany(n=>n.Nodes())
                .Where(n=>n.Selected(rule) && !(n.Sub==Groups.UltimateSub && rule.Ultimate)).Select(n=>n.Name)));
        if(selected==0 && sources.Count==0)
        {
            if(rule.FilterParent)Hint("在上级分类内按下方条件筛选。");
            else ImGui.TextColored(Amber,rule.Parent==0?"未选来源，仅收录手动指定的物品。":"可添加来源或条件，留空时仅收录手动指定的物品。");
        }
        Filters(rule);
    }

    private void Filters(ClassRule r)
    {
        int count=(r.Contains!=""?1:0)+(r.Without!=""?1:0)+(r.Grade>0?1:0)+(r.Trade>0?1:0)
            +(r.MaxLevel>0?1:0)+(r.MaxItemLevel>0?1:0);
        if(!ImGui.CollapsingHeader($"更多条件  {count} 项  ·  需全部满足###constraints"))return;
        var include=r.Contains;var exclude=r.Without;
        ImGui.SetNextItemWidth(185*Scale);
        if(ImGui.InputTextWithHint("##contains","名称包含",ref include,60)){r.Contains=include;Change();}
        Same();ImGui.SetNextItemWidth(185*Scale);
        if(ImGui.InputTextWithHint("##except","名称不含",ref exclude,60)){r.Without=exclude;Change();}
        string[] grade=["不限品质","只选 HQ","只选 NQ"],trade=["不限交易","可交易","不可交易"];
        int g=r.Grade,t=r.Trade;
        ImGui.SetNextItemWidth(134*Scale);
        if(ImGui.Combo("##quality",ref g,grade,grade.Length)){r.Grade=g;Change();}
        Same();ImGui.SetNextItemWidth(134*Scale);
        if(ImGui.Combo("##trade",ref t,trade,trade.Length)){r.Trade=t;Change();}
        Flow(125*Scale);ImGui.TextDisabled("等级填 0 即不限");
        int lv=r.MaxLevel,ilv=r.MaxItemLevel;
        ImGui.SetNextItemWidth(110*Scale);
        if(ImGui.InputInt("装备等级上限",ref lv)){r.MaxLevel=Math.Clamp(lv,0,999);Change();}
        Same();ImGui.SetNextItemWidth(110*Scale);
        if(ImGui.InputInt("物品等级上限",ref ilv)){r.MaxItemLevel=Math.Clamp(ilv,0,9999);Change();}
    }

}
