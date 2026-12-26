using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private int editingGroup,classView;
    private string groupFilter="";
    private string classSearch="",categorySearch="",classNotice="";
    private const string GlamTitle="染剂与幻化武器", ShopTitle="商城服装候选";
    private static string SourceLabel(ItemFacts f)=>f.Dye?"成品染剂":f.Glamour?"幻化武器候选":
        f.Shop?"商城服装候选 · 国际服清单":f.Ultimate?"绝境 / 究极系列":f.Purple?"紫色武器或盾":
        f.Weapon?"武器或盾 · 可手动指定":"";

    private string BirdSummary(Stack?[] slots)
    {
        var items=slots.OfType<Stack>().Select(x=>Info(x.Id)).ToArray();
        return $"鸟包   武器和盾 {items.Count(x=>x.Weapon)} 格   成品染剂 {items.Count(x=>x.Dye)} 格"+
            $"   ·   幻化候选 {items.Count(x=>x.Glamour)}   紫色 {items.Count(x=>x.Purple)}   绝境 / 究极 {items.Count(x=>x.Ultimate)}";
    }

    private void OpenClass(int id)
    {
        if(section!=3)groupFilter="";
        section=3;editingGroup=id;classSearch=categorySearch=classNotice="";classView=0;classPicked.Clear();
    }
    private void AddClass(string name,bool glam=false,bool shop=false)
    {
        if(glam || shop)
            foreach(var (id,r) in settings.Classes)
                if(id>=1000 && r.Name==name){OpenClass(id);return;}
        int group=settings.AddClass(new(){Name=name,Preset=false,Dyes=glam,Glamour=glam,Shop=shop},glam?"bird":"auto");
        OpenClass(group);
        largePreview=false;
        if(!glam && !shop)classView=1;
        Change();
    }

    private void Assignments()
    {
        if(Button("新建分类组…"))ImGui.OpenPopup("newGroup");
        if(ImGui.BeginPopup("newGroup"))
        {
            if(ImGui.MenuItem("空白分类组"))AddClass("新分类组");
            ImGui.Separator();ImGui.TextDisabled("从预设创建");
            if(ImGui.MenuItem(GlamTitle))AddClass(GlamTitle,glam:true);
            if(ImGui.MenuItem(ShopTitle))AddClass(ShopTitle,shop:true);
            ImGui.EndPopup();
        }
        Flow("单品指定优先，分类从上往下匹配");ImGui.TextDisabled("单品指定优先，分类从上往下匹配");
        if(!settings.Classes.ContainsKey(editingGroup))OpenClass(settings.Priority[0]);
        if(classView==6 && !settings.Assigned(editingGroup,"bird"))classView=0;
        var panes=Panes(252,298,500,0.23f);
        float h=Math.Max(430*Scale,panes.Detail);
        if(Panel("##list",panes.Width,panes.Stacked?panes.Height:h))
        {
            ImGui.SetNextItemWidth(166*Scale);
            ImGui.InputTextWithHint("##groupQuery","搜索分类或仓库",ref groupFilter,64);
            Same();if(ImGui.SmallButton("清空"))groupFilter="";
            ImGui.TextColored(Gold,"匹配顺序   ·   去向与当前格数");
            ImGui.Separator();
            var used=Scope().SelectMany(x=>x.Slots).OfType<Stack>().CountBy(x=>x.Group).ToDictionary();
            int n=0;
            foreach(int id in settings.Priority)
            {
                n++;
                string dest=settings.Classes[id].Enabled?DestinationLabel(id):"已停用";
                if(!(settings.GroupName(id)+" "+dest).Contains(groupFilter,StringComparison.OrdinalIgnoreCase))continue;
                ImGui.PushID(id);
                if(ImGui.Selectable($"{n,2}   {settings.GroupName(id)}###class",id==editingGroup))
                    OpenClass(id);
                ImGui.TextDisabled($"       → {dest}   ·   {used.GetValueOrDefault(id)} 格");
                ImGui.PopID();
            }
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
        int order=settings.Priority.IndexOf(id);
        string title=settings.GroupName(id);
        ImGui.SetNextItemWidth(173*Scale);
        if(ImGui.InputTextWithHint("##name","组名",ref title,40)){rule.Name=title;Change();}
        Same();
        bool enabled=rule.Enabled;
        if(ImGui.Checkbox("启用",ref enabled)){rule.Enabled=enabled;Change();}
        Same();if(Button("上移") && order>0)Route(id,settings.Routes.GetValueOrDefault(id,"auto"),settings.Priority[order-1]);
        Same();if(Button("下移") && order+1<settings.Priority.Count)Route(id,settings.Routes.GetValueOrDefault(id,"auto"),settings.Priority[order+1]);
        bool builtin=Options.Builtin(id);
        string reset=builtin?"重置规则":"删除组";
        Flow(reset);if(Button(reset))ImGui.OpenPopup("remove");
        if(ImGui.BeginPopup("remove"))
        {
            Text("本组的单品指定和排除也会清除。");
            if(Button("确认"+reset))
            {
                settings.RemoveClass(id);Change();OpenClass(builtin?id:settings.Priority[0]);
                ImGui.CloseCurrentPopup();ImGui.EndPopup();return;
            }
            Same();if(Button("取消"))ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        Text("仓库顺序");Same();
        string dest=settings.Routes.GetValueOrDefault(id,"auto");
        ImGui.SetNextItemWidth(173*Scale);
        if(ImGui.BeginCombo("##dest",DestinationLabel(id)))
        {
            DestinationMenu(id);
            ImGui.EndCombo();
        }
        bool birdReady=stores.TryGetValue("bird",out var bird) && (demo ||
            Visible("InventoryBuddy") && DateTime.Now-bird.Time<TimeSpan.FromSeconds(2));
        if(settings.Assigned(id,"bird"))
        {
            Flow("只选背包和鸟包");
            if(Button("只选背包和鸟包",Included("bird") && settings.NoRetainers))
            {
                settings.NoRetainers=true;settings.UseBird=true;settings.Exclude.Remove("bird");Change();
            }
            if(!Included("bird")) {Flow("加入鸟包");if(Button("加入鸟包")){settings.UseBird=true;settings.Exclude.Remove("bird");Change();}}
            else ImGui.TextDisabled("已选鸟包，读取和整理时会自动分批开窗。");
        }
        else if(dest!="auto" && !Included(dest)){Same();ImGui.TextColored(Amber,"该仓库未参与");}
        ImGui.Separator();
        List<string> sources=[];
        if(builtin && rule.Preset)sources.Add(Groups.Names[id]);
        if(rule.All)sources.Add("全部物品");
        if(rule.Dyes)sources.Add("成品染剂");
        if(rule.Glamour)sources.Add("幻化武器候选");
        if(rule.Shop)sources.Add("商城服装候选");
        if(rule.Weapons)sources.Add("全部武器和盾");
        if(rule.Purple)sources.Add("紫色武器和盾");
        if(rule.Ultimate)sources.Add("绝境 / 究极系列");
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
            if(builtin)Option("内置分类  "+Groups.Names[id],rule.Preset,x=>rule.Preset=x);
            Option("全部物品",rule.All,x=>rule.All=x);
            Option("成品染剂",rule.Dyes,x=>rule.Dyes=x);
            Option("幻化武器候选",rule.Glamour,x=>rule.Glamour=x);
            Option("商城服装候选",rule.Shop,x=>rule.Shop=x);
            Option("全部武器和盾",rule.Weapons,x=>rule.Weapons=x);
            Option("紫色武器和盾",rule.Purple,x=>rule.Purple=x);
            Option("绝境 / 究极系列",rule.Ultimate,x=>rule.Ultimate=x);
            ImGui.EndCombo();
        }
        if(sources.Count>1)ImGui.TextWrapped(string.Join("、",sources));
        if(rule.Glamour || rule.Weapons || rule.Purple || rule.Ultimate || settings.Assigned(id,"bird"))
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
        if(Button($"+ 原生分类 / 细分  {rule.Types.Count+rule.Subs.Count}"))ImGui.OpenPopup("categories");
        if(ImGui.BeginPopup("categories"))
        {
            ImGui.SetNextItemWidth(228*Scale);
            ImGui.InputTextWithHint("##type","搜索类别或细分",ref categorySearch,50);
            Same();if(Button("完成"))ImGui.CloseCurrentPopup();
            if(Panel("##categories",355*Scale,305*Scale))
            {
                foreach(var c in Groups.Categories)
                {
                    bool parent=c.Name.Contains(categorySearch,StringComparison.OrdinalIgnoreCase);
                    if(parent)ClassChoice(rule.Types,c.Id,c.Name);
                    foreach(var sub in Groups.Subtypes)
                        if(sub.Parent==c.Id && (parent || sub.Name.Contains(categorySearch,StringComparison.OrdinalIgnoreCase)))
                            ClassChoice(rule.Subs,sub.Id,"    "+c.Name+" › "+sub.Name);
                }
            }
            EndPanel();ImGui.EndPopup();
        }
        Same();ImGui.TextDisabled("点亮即选中，重复点击取消");
        if(rule.Types.Count+rule.Subs.Count>0)
            ImGui.TextWrapped(string.Join("、",Groups.Categories.Where(x=>rule.Types.Contains(x.Id)).Select(x=>x.Name)
                .Concat(Groups.Subtypes.Where(x=>rule.Subs.Contains(x.Id)).Select(x=>x.Name))));
        if(!(builtin && rule.Preset || rule.Types.Count+rule.Subs.Count>0 || rule.All || rule.Weapons || rule.Purple || rule.Ultimate ||
             rule.Dyes || rule.Glamour || rule.Shop))ImGui.TextColored(Amber,"未选来源，仅收录手动指定的物品。");
        Filters(rule);
    }

    private void ClassChoice(HashSet<int> values,int id,string name)
    {
        bool on=values.Contains(id);
        if(ImGui.Checkbox(name,ref on))
        {
            if(on)values.Add(id);else values.Remove(id);
            Change();
        }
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
