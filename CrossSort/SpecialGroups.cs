using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private SpecialDraft? specialDraft;
    private string specialQuery="";
    private bool specialAll,reviewSpecial;
    private Plan? specialSnapshot;
    private sealed record SpecialItem(uint Id,bool Hq,int Was,int Now,string Locations,bool Matches);
    private SpecialItem[] specialItems=[];

    private void AddToSpecial(int id)
    {
        var items=selected.ToArray();
        EditSpecial(id);
        if(specialDraft is not {} draft)return;
        foreach(var item in items)draft.Rules.AssignItem(item,draft.Id);
        reviewSpecial=id!=0;
    }

    private bool specialOptions;
    private string suggested="";
    private void EditSpecial(int id,string destination="")
    {
        Navigate(3);
        if(section!=3)return;
        specialDraft=new(settings,id);specialQuery=suggested="";
        specialAll=reviewSpecial=specialOptions=false;specialSnapshot=null;
        if(id==0 && destination!="")specialDraft.Rules.SetPrimary(specialDraft.Id,destination);
    }
    private void SpecialGroups()
    {
        if(specialDraft!=null)EditSpecialGroup(specialDraft);
        else Navigate(1);
    }
    private void PurposeShortcuts(ClassRule? rule)
    {
        void Pick(string text,bool on,Action<ClassRule,bool> set)
        {
            string label=(on?"✓ ":"")+text;
            Flow(label);
            if(!Button(label,on))return;
            if(rule==null)EditSpecial(0,boardStore);
            if(specialDraft==null)return;
            set(specialDraft.Rule,!on);
            specialSnapshot=null;specialQuery="";specialAll=false;
        }
        void Set(HashSet<int> set,int key,bool on){if(on)set.Add(key);else set.Remove(key);}
        Pick("成品染剂",rule?.Dyes==true,(r,v)=>r.Dyes=v);
        Pick("幻化武器候选",rule?.Glamour==true,(r,v)=>r.Glamour=v);
        if(ImGui.IsItemHovered())ImGui.SetTooltip("复制品、之幻梦系列、物品等级 1 的非白色武器和盾。其他武器可按名字勾选。");
        Pick("绝武",rule?.Ultimate==true,(r,v)=>r.Ultimate=v);
        Pick("魔晶石",rule?.Types.Contains(58)==true,(r,v)=>Set(r.Types,58,v));
        Pick("鱼王和鱼皇",rule?.Subs.Contains(181)==true && rule.Subs.Contains(182),
            (r,v)=>{Set(r.Subs,181,v);Set(r.Subs,182,v);});
        Pick("装备箱",rule?.Subs.Contains(11)==true,(r,v)=>Set(r.Subs,11,v));
        if(rule==null)return;
        Flow("更多用途");if(Button("更多用途"))ShowSources("criteria",rule);
        if(ImGui.BeginPopup("criteria")){SourcePicker(rule,draftChanged:()=>specialSnapshot=null);ImGui.EndPopup();}
    }
    private void SpecialMatches(SpecialDraft draft)
    {
        if(ReferenceEquals(specialSnapshot,plan))return;
        specialSnapshot=plan;
        specialItems=PreviewScope().Where(s=>SortsStore(s.Key)).SelectMany(s=>
            s.Slots.OfType<Stack>().Select(x=>(s.Key,x))).GroupBy(p=>(p.x.Id,p.x.Hq)).Select(g=>{
                var f=Info(g.Key.Id);
                string places=string.Join("、",g.GroupBy(i=>i.Key).Select(w=>SpaceLabel(w.Key)+" ×"+w.Sum(i=>i.x.Count)));
                int now=draft.Rules.Classify(f,g.Key.Hq);
                return new SpecialItem(f.Id,g.Key.Hq,g.First().x.Group,now,places,
                    draft.Rule.Matches(f,g.Key.Hq,false));
            }).OrderBy(i=>Name(i.Id)).ThenBy(i=>i.Id).ThenBy(i=>i.Hq).ToArray();
    }
    private void EditSpecialGroup(SpecialDraft draft)
    {
        var rule=draft.Rule;
        var o=draft.Rules;
        int id=draft.Id;
        bool Here(int group)=>o.Within(group,id);
        bool HasPicks()=>rule.All || rule.Glamour || rule.Dyes || rule.Shop || rule.Ultimate || rule.Weapons || rule.Purple ||
            rule.Subs.Count+rule.Branches.Count+rule.Types.Count>0 || o.ItemGroups.ContainsValue(id);
        if(Button(reviewSpecial?"返回修改":"返回分配"))
        {
            if(reviewSpecial)reviewSpecial=false;else Navigate(1);
            return;
        }
        Same();ImGui.TextColored(Gold,reviewSpecial?"核对指定存放":draft.New?"按用途选物品":settings.GroupName(id));
        string dest=o.PrimaryOf(id);
        if(!reviewSpecial)
        {
            Flow(260*Scale);Text("优先放入");Same();ImGui.SetNextItemWidth(176*Scale);
            if(ImGui.BeginCombo("##specialTarget",dest=="auto"?(draft.New?"选择仓库":"自动分配"):SpaceLabel(dest)))
            {
                foreach(var key in LookupKeys().Prepend("bag").Append("bird").Append("auto"))
                {
                    string label=key=="auto"?(draft.New?"只查看":"自动分配"):SpaceLabel(key)+(SortsStore(key)?"":"（未参与）");
                    if(ImGui.Selectable(label+"###dest"+key,dest==key)){o.SetPrimary(id,key);dest=key;}
                }
                ImGui.EndCombo();
            }
            if(o.HasOverflow(id)){Flow(155*Scale);ImGui.TextDisabled("备用仓 "+string.Join("、",o.Destinations(id).Skip(1).Select(SpaceLabel)));}
            ImGui.Separator();
            ImGui.AlignTextToFramePadding();ImGui.TextColored(Gold,"可多选");
            PurposeShortcuts(rule);
            var sources=ClassSource.Roots.SelectMany(n=>n.Nodes()).Where(n=>n.Selected(rule) && n.Type!=58 &&
                n.Sub!=11 && !(n.Sub is 181 or 182 && rule.Subs.Contains(181) && rule.Subs.Contains(182)) &&
                !(n.Sub==Groups.UltimateSub && rule.Ultimate)).Select(n=>n.Name).Distinct().ToList();
            if(rule.All)sources.Add("全部物品");
            if(rule.Purple)sources.Add("紫色武器和盾");
            if(rule.Weapons)sources.Add("所有武器和盾");
            if(rule.Shop)sources.Add("商城服装候选");
            if(sources.Count>0)ImGui.TextWrapped("其他用途    "+string.Join("、",sources));
            ImGui.SetNextItemWidth(227*Scale);
            if(ImGui.InputTextWithHint("##specialQuery","搜名称或 ID，单独勾选物品",ref specialQuery,72))specialAll=false;
            if(specialQuery!=""){Same();if(ImGui.SmallButton("清除"))specialQuery="";}
            else if(HasPicks()){Flow(134*Scale);ImGui.Checkbox("浏览全部库存",ref specialAll);}
            Flow("名称与筛选");if(Button("名称与筛选",specialOptions))specialOptions=!specialOptions;
            if(specialOptions)
            {
                string title=rule.Name;
                ImGui.SetNextItemWidth(180*Scale);
                if(ImGui.InputTextWithHint("##specialName","留空自动命名",ref title,40))rule.Name=title;
                Flow(190*Scale);
                string contains=rule.Contains;
                ImGui.SetNextItemWidth(180*Scale);
                if(ImGui.InputTextWithHint("##specialContains","名称必须包含",ref contains,100))
                {rule.Contains=contains;specialSnapshot=null;}
                Flow(140*Scale);ImGui.SetNextItemWidth(126*Scale);int grade=rule.Grade;
                if(ImGui.Combo("##specialGrade",ref grade,["不限品质","仅 HQ","仅 NQ"],3)){rule.Grade=grade;specialSnapshot=null;}
                Flow(104*Scale);bool enabled=rule.Enabled;if(ImGui.Checkbox("启用",ref enabled)){rule.Enabled=enabled;specialSnapshot=null;}
                Flow("商城服装候选");if(Button("商城服装候选",rule.Shop)){rule.Shop=!rule.Shop;specialSnapshot=null;}
            }
            if(!rule.Enabled || rule.MaxLevel!=0 || rule.MaxItemLevel!=0 || rule.Trade!=0 || rule.Without!="" || rule.Contains!="" ||
                rule.Grade!=0 || rule.Excluded.Count!=0 || o.Priority.Any(i=>o.ParentOf(i)==id))
                ImGui.TextWrapped(!rule.Enabled?"此规则已停用。":"已保留额外筛选、排除或子组。可在高级分类查看。");
        }
        SpecialMatches(draft);
        int count=specialItems.Where(i=>Here(i.Now)).Select(i=>i.Id).Distinct().Count();
        int conflicts=specialItems.Count(i=>i.Matches && !Here(i.Now));
        bool hasSource=HasPicks();
        bool browse=!hasSource || specialAll;
        if(reviewSpecial)
        {
            string target=dest=="auto"?"自动分配":string.Join(" → ",o.Destinations(id).Select(SpaceLabel));
            ImGui.TextColored(Aqua,(string.IsNullOrWhiteSpace(rule.Name)?suggested:rule.Name)+"   →   "+target);
            if(draft.New)ImGui.TextWrapped("今后获得的匹配物品也会优先放入这里。已有单品指定和背包保护优先。");
            int changed=o.ItemGroups.Count(p=>settings.ItemGroups.GetValueOrDefault(p.Key)!=p.Value && settings.ItemGroups.ContainsKey(p.Key));
            if(changed>0)ImGui.TextColored(Amber,$"将替换 {changed} 个已有的单品指定，两种品质都生效。");
            var redirected=specialItems.Where(x=>Here(x.Now) && settings.PrimaryOf(x.Was)!="auto" && settings.PrimaryOf(x.Was)!=dest)
                .Select(x=>x.Id).Distinct().Count();
            if(redirected>0)ImGui.TextColored(Amber,$"其中 {redirected} 种物品已有其他首选仓，请核对下方变化。");
        }
        if(dest!="auto" && !SortsStore(dest))ImGui.TextColored(Amber,"仓库未参与，本次会顺延到其他仓库。");
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Aqua,$"选中 {count} 种"+(conflicts>0?$"   其他规则优先 {conflicts} 项":""));
        if(MissingScope || requiresRead){Flow("仅已读库存");ImGui.TextDisabled("仅已读库存");}
        if(!reviewSpecial)
        {
            Flow("单品勾选同时影响 HQ 和 NQ");ImGui.TextDisabled("单品勾选同时影响 HQ 和 NQ");
        }
        else {Flow("保存后更新预览，暂不搬运");ImGui.TextDisabled("保存后更新预览，暂不搬运");}
        string action=reviewSpecial?"保存去向":"核对去向";
        RightButtons(action);
        ImGui.BeginDisabled(!hasSource || rule.Name.Contains("##") || dirty || draft.New && dest=="auto");
        bool submit=Primary(action);
        ImGui.EndDisabled();
        if(submit)
        {
            if(!reviewSpecial){suggested=draft.SuggestedName(Name);reviewSpecial=true;return;}
            if(string.IsNullOrWhiteSpace(rule.Name))rule.Name=suggested;
            draft.Commit(settings);Change();ChangeBoardTab(0);placementId=id;showEmptyPins=count==0;
            Navigate(1);return;
        }
        if(rule.Name.Contains("##"))ImGui.TextColored(Amber,"名称不能包含连续的两个 #。");
        else if(!reviewSpecial && draft.New && hasSource && dest=="auto")ImGui.TextDisabled("选好上方仓库即可核对去向。");
        bool drawn=false;
        if(Panel("##specialList",0,Math.Max(170*Scale,ImGui.GetContentRegionAvail().Y-2*Scale)))
        {
            foreach(var x in specialItems)
            {
                bool relevant=Here(x.Now) || Here(x.Was) || x.Matches || o.ItemGroups.GetValueOrDefault(x.Id)==id || rule.Excluded.Contains(x.Id);
                if(reviewSpecial?!relevant:specialQuery==""?!browse && !relevant:
                   !Name(x.Id).Contains(specialQuery,StringComparison.OrdinalIgnoreCase) && x.Id.ToString()!=specialQuery)continue;
                drawn=true;
                ImGui.PushID((int)x.Id);ImGui.PushID(x.Hq?1:0);
                if(!reviewSpecial)
                {
                    bool picked=Here(x.Now);
                    if(ImGui.Checkbox("##pick",ref picked))
                    {
                        // Keep the full list in place when the first individual item is selected.
                        if(!hasSource && specialQuery=="")specialAll=true;
                        draft.Pick(settings,Info(x.Id),picked);specialSnapshot=null;
                    }
                    Same();
                }
                StockIcon(x.Id);
                Text(Name(x.Id)+(x.Hq?" HQ":""));
                Flow(x.Locations);ImGui.TextDisabled(x.Locations);
                if(reviewSpecial)
                {
                    string RouteName(Options options,int group)=>options.PrimaryOf(group)=="auto"?"自动":SpaceLabel(options.PrimaryOf(group));
                    string prior=RouteName(settings,x.Was),next=RouteName(o,x.Now);
                    string path=prior==next?next:prior+" → "+next;
                    Flow(path);ImGui.TextColored(Here(x.Now)?Aqua:Gold,path);
                }
                else if(!Here(x.Now) && x.Matches){Flow("已有指定");ImGui.TextColored(Amber,"已有指定");}
                else if(rule.Excluded.Contains(x.Id)){Flow("已排除");ImGui.TextDisabled("已排除");}
                ImGui.PopID();ImGui.PopID();
            }
            if(!drawn)ImGui.TextDisabled("暂无匹配物品。可按条件提前设置分组。");
        }
        EndPanel();
    }
}
