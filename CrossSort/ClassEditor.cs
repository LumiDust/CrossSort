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
        if(Button("+ 新建组"))AddClass("新分类组");
        Same();Text("快捷预设");
        Same();if(Button(GlamTitle))AddClass(GlamTitle,glam:true);
        Same();if(Button(ShopTitle))AddClass(ShopTitle,shop:true);
        Same();ImGui.TextDisabled("单品指定优先，规则自上而下匹配");
        if(!settings.Classes.ContainsKey(editingGroup))OpenClass(settings.Priority[0]);
        if(classView==6 && settings.Routes.GetValueOrDefault(editingGroup)!="bird")classView=0;
        float h=Math.Max(340*Scale,ImGui.GetContentRegionAvail().Y-3*Scale);
        if(Panel("##list",252*Scale,h))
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
                var route=settings.Routes.GetValueOrDefault(id,"auto");
                string dest=settings.Classes[id].Enabled?Label(route):"已停用";
                if(!(settings.GroupName(id)+" "+dest).Contains(groupFilter,StringComparison.OrdinalIgnoreCase))continue;
                ImGui.PushID(id);
                if(ImGui.Selectable($"{n,2}   {settings.GroupName(id)}###class",id==editingGroup))
                    OpenClass(id);
                ImGui.TextDisabled($"       → {dest}   ·   {used.GetValueOrDefault(id)} 格");
                ImGui.PopID();
            }
        }
        EndPanel();Same();
        ImGui.BeginGroup();
        if(!largePreview)
        {
            if(Panel("##edit"+editingGroup,0,h*0.45f))EditClass(editingGroup,settings.Classes[editingGroup]);
            EndPanel();
        }
        if(Panel("##items"+editingGroup,0,largePreview?h:h*0.55f-6*Scale))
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
        Same();if(Button(reset))ImGui.OpenPopup("remove");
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
        Text("优先放入");Same();
        string dest=settings.Routes.GetValueOrDefault(id,"auto");
        ImGui.SetNextItemWidth(173*Scale);
        if(ImGui.BeginCombo("##dest",Label(dest)))
        {
            foreach(var key in new[]{"auto","bag","bird"}.Concat(LookupKeys()))
                if(ImGui.Selectable(Label(key),key==dest)){Route(id,key);dest=key;}
            ImGui.EndCombo();
        }
        bool birdReady=stores.TryGetValue("bird",out var bird) && (demo ||
            Visible("InventoryBuddy") && DateTime.Now-bird.Time<TimeSpan.FromSeconds(2));
        if(dest=="bird")
        {
            Same();
            if(Button("只选背包和鸟包",Included("bird") && settings.NoRetainers))
            {
                settings.NoRetainers=true;settings.UseBird=true;settings.Exclude.Remove("bird");Change();
            }
            if(!Included("bird")) {Same();if(Button("加入鸟包")){settings.UseBird=true;settings.Exclude.Remove("bird");Change();}}
            else ImGui.TextDisabled("已选鸟包，读取和整理时会自动分批开窗。");
        }
        else if(dest!="auto" && !Included(dest)){Same();ImGui.TextColored(Amber,"该仓库未参与");}
        ImGui.Separator();
        ImGui.TextColored(Gold,"符合任一来源");
        if(builtin){Same();if(Button("原预设 · "+Groups.Names[id],rule.Preset)){rule.Preset=!rule.Preset;Change();}}
        Same();if(Button("全部物品",rule.All)){rule.All=!rule.All;Change();}
        if(Button("成品染剂",rule.Dyes)){rule.Dyes=!rule.Dyes;Change();}
        Same();if(Button("幻化武器候选",rule.Glamour)){rule.Glamour=!rule.Glamour;Change();}
        Same();if(Button("商城服装候选",rule.Shop)){rule.Shop=!rule.Shop;Change();}
        Same();if(Button("全部武器和盾",rule.Weapons)){rule.Weapons=!rule.Weapons;Change();}
        if(Button("紫色武器和盾",rule.Purple)){rule.Purple=!rule.Purple;Change();}
        Same();if(Button("绝境 / 究极系列",rule.Ultimate)){rule.Ultimate=!rule.Ultimate;Change();}
        Same();ImGui.TextDisabled("含实战武器，按需选择");
        if(rule.Glamour || rule.Weapons || rule.Purple || rule.Ultimate || dest=="bird")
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
            Same();ImGui.TextDisabled(birdReady?"按编号收录，含高等级武器":"打开鸟包后可收录");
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
        Same();ImGui.TextDisabled("等级填 0 即不限");
        int lv=r.MaxLevel,ilv=r.MaxItemLevel;
        ImGui.SetNextItemWidth(110*Scale);
        if(ImGui.InputInt("装备等级上限",ref lv)){r.MaxLevel=Math.Clamp(lv,0,999);Change();}
        Same();ImGui.SetNextItemWidth(110*Scale);
        if(ImGui.InputInt("物品等级上限",ref ilv)){r.MaxItemLevel=Math.Clamp(ilv,0,9999);Change();}
    }

}
