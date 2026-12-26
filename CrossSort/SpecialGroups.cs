using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private SpecialDraft? specialDraft;
    private string specialQuery="";
    private bool specialAll,reviewSpecial;
    private Plan? specialSnapshot;
    private sealed record SpecialItem(uint Id,bool Hq,int Was,int Now,string Locations,bool Matches,bool Owned=true);
    private SpecialItem[] specialItems=[];
    private readonly List<(uint Id,string Name,int Relic)> shelfItemNames=[];
    private IEnumerator<Lumina.Excel.Sheets.Item>? shelfItemReader;
    private bool shelfIndexReady;
    private string shelfItemQuery="";
    private int shelfItemCount;
    private uint[] shelfResults=[];

    // Index names and weapon series on demand on the framework thread. Avoid
    // creating ItemFacts and loading icons for the whole game catalogue.
    private void SearchShelfItems(string query)
    {
        if(!shelfIndexReady)
        {
            shelfItemReader??=data.GetExcelSheet<Lumina.Excel.Sheets.Item>().AsEnumerable().GetEnumerator();
            for(int i=0;i<900;i++)
            {
                if(!shelfItemReader.MoveNext())
                {
                    shelfItemReader.Dispose();shelfItemReader=null;shelfIndexReady=true;break;
                }
                var row=shelfItemReader.Current;
                if(row.RowId==0 || row.Icon==0)continue;
                string label=row.Name.ToString();
                if(!string.IsNullOrWhiteSpace(label))shelfItemNames.Add((row.RowId,label,RelicWeapons.Identify(row,label)));
            }
        }
        if(shelfItemQuery==query && shelfItemCount==shelfItemNames.Count)return;
        shelfItemQuery=query;shelfItemCount=shelfItemNames.Count;
        uint.TryParse(query,out uint exact);
        shelfResults=shelfItemNames.Where(p=>p.Id==exact || p.Name.Contains(query,StringComparison.OrdinalIgnoreCase) ||
                RelicWeapons.Search(p.Relic,query))
            .OrderByDescending(p=>p.Id==exact).ThenBy(p=>p.Name.Length).Take(61).Select(p=>p.Id).ToArray();
    }

    private void NewGroupFromItems(uint[] items)
    {
        if(items.Length==0 || !CanGroupItems())return;
        Open();
        EditSpecial(0);
        if(specialDraft is {} draft)draft.Rules.BindCustomItems(items,draft.Id);
    }

    private bool specialOptions,specialInProposal,openRelicPicker;
    private string originalSpecialHome="";
    private string suggested="";
    private void EditSpecial(int id,string destination="")
    {
        specialInProposal=section==1 && boardTab==0 && shelfProposal!=null;
        Navigate(3);
        if(section!=3)return;
        specialDraft=new(settings,id);specialQuery=suggested="";openRelicPicker=false;
        specialAll=reviewSpecial=specialOptions=false;specialSnapshot=null;
        if(id==0 && destination!="")specialDraft.Rules.SetPrimary(specialDraft.Id,destination);
        if(id!=0 && specialInProposal)specialDraft.Rules.SetPrimary(id,shelfProposal!.Rules.PrimaryOf(id));
        originalSpecialHome=specialDraft.Rules.PrimaryOf(specialDraft.Id);
    }
    private void SpecialGroups()
    {
        if(specialDraft!=null)EditSpecialGroup(specialDraft);
        else Navigate(1);
    }
    private static bool UsesRelicSource(ClassRule r)=>r.Branches.Contains(RelicWeapons.Originals) ||
        r.Branches.Contains(RelicWeapons.Replicas) || r.Subs.Any(s=>RelicWeapons.Branch(s)!=null);

    // Use the same source nodes here and in 更多用途 so a saved selection
    // can be changed from either entry point without a second set of flags.
    private void RelicPicker(ClassRule rule,Action changed)
    {
        var originals=ClassSource.Branches[RelicWeapons.Originals];
        var copies=ClassSource.Branches[RelicWeapons.Replicas];
        var totals=PreviewScope().Where(s=>SortsStore(s.Key)).SelectMany(s=>s.Slots.OfType<Stack>())
            .Select(x=>Info(x.Id).Sub).Where(s=>RelicWeapons.Branch(s)!=null).CountBy(s=>s).ToDictionary();
        ImGui.TextColored(Gold,"肝武 · 可多选");
        float start=ImGui.GetCursorPosX();
        float first=start+originals.Children.Max(x=>ImGui.CalcTextSize(x.Name).X)+22*Scale;
        float second=first+ImGui.GetFrameHeight()+ImGui.CalcTextSize("999 格").X+28*Scale;
        void Column(float pos){Same();ImGui.SetCursorPosX(pos);}
        Column(first);Text("本体");Column(second);Text("复制品");
        void Choice(ClassSource node,float pos)
        {
            Column(pos);
            bool on=node.Checked(rule) || node.Children.Length>0 && node.Children.All(c=>c.Checked(rule));
            if(ImGui.Checkbox("##relic"+node.Branch+node.Sub,ref on))
            {
                node.Select(rule,on);
                changed();
            }
            int count=node.Sub!=0?totals.GetValueOrDefault(node.Sub):node.Children.Sum(c=>totals.GetValueOrDefault(c.Sub));
            Same();
            if(count>0)ImGui.TextColored(Aqua,count+" 格");else ImGui.TextDisabled("—");
        }
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();Text("全部系列");
        Choice(originals,first);Choice(copies,second);
        ImGui.Separator();
        for(int i=0;i<originals.Children.Length;i++)
        {
            ImGui.AlignTextToFramePadding();Text(originals.Children[i].Name);
            Choice(originals.Children[i],first);Choice(copies.Children[i],second);
        }
        ImGui.Separator();
        ImGui.TextDisabled("按已读库存统计，含盾。受保护的装备留在原位。");
        if(rule.Glamour)ImGui.TextColored(Amber,"已选幻化武器候选，也会匹配复制品。");
        if(Button("完成"))ImGui.CloseCurrentPopup();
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
        bool relic=rule!=null && UsesRelicSource(rule);
        Flow("✓ 肝武");
        if(Button(relic?"✓ 肝武":"肝武",relic))
        {
            if(rule==null)EditSpecial(0,boardStore);
            openRelicPicker=true;
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("古武、魂武、优武、义军、曼德维尔、幻境武器。可分别选择本体和复制品。");
        if(rule!=null)
        {
            if(openRelicPicker){openRelicPicker=false;ImGui.OpenPopup("##relicPicker");}
            if(ImGui.BeginPopup("##relicPicker"))
            {
                RelicPicker(rule,()=>{specialSnapshot=null;specialQuery="";specialAll=false;});
                ImGui.EndPopup();
            }
        }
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
        var owned=PreviewScope().Where(s=>SortsStore(s.Key)).SelectMany(s=>
            s.Slots.OfType<Stack>().Select(x=>(s.Key,x))).GroupBy(p=>(p.x.Id,p.x.Hq)).Select(g=>{
                var f=Info(g.Key.Id);
                string places=string.Join("、",g.GroupBy(i=>i.Key).Select(w=>SpaceLabel(w.Key)+" ×"+w.Sum(i=>i.x.Count)+
                    (w.Any(i=>i.x.Locked)?"（含受保护物品）":"")));
                int now=draft.Rules.Classify(f,g.Key.Hq);
                return new SpecialItem(f.Id,g.Key.Hq,g.First().x.Group,now,places,
                    draft.Rule.Matches(f,g.Key.Hq,false));
            }).ToArray();
        var extras=draft.Rules.ItemGroups.Where(p=>p.Value==draft.Id).Select(p=>p.Key)
            .Concat(draft.Rule.Excluded).Except(owned.Select(x=>x.Id));
        specialItems=owned.Concat(extras.Select(i=>AbsentSpecial(draft,i)))
            .OrderBy(i=>Name(i.Id)).ThenBy(i=>i.Id).ThenBy(i=>i.Hq).ToArray();
    }
    private SpecialItem AbsentSpecial(SpecialDraft draft,uint id)
    {
        var item=Info(id);
        return new(id,false,settings.Classify(item,false),draft.Rules.Classify(item,false),
            "当前范围未持有 · #"+id,draft.Rule.Matches(item,false,false),false);
    }
    private void EditSpecialGroup(SpecialDraft draft)
    {
        var rule=draft.Rule;
        var o=draft.Rules;
        int id=draft.Id;
        bool Here(int group)=>o.Within(group,id);
        bool HasPicks()=>rule.All || rule.Glamour || rule.Dyes || rule.Shop || rule.Ultimate || rule.Weapons || rule.Purple ||
            rule.Subs.Count+rule.Branches.Count+rule.Types.Count>0 || o.ItemGroups.ContainsValue(id);
        if(Button(reviewSpecial?"返回修改":"取消并返回"))
        {
            if(reviewSpecial)reviewSpecial=false;else Navigate(1);
            return;
        }
        Same();ImGui.TextColored(Gold,reviewSpecial?"核对分类与去向":draft.New?"新建分类组":"编辑分类组");
        string dest=o.PrimaryOf(id);
        if(!reviewSpecial)
        {
            Flow(188*Scale);string title=rule.Name;
            ImGui.SetNextItemWidth(180*Scale);
            if(ImGui.InputTextWithHint("##specialName","组名，留空自动命名",ref title,88))rule.Name=title;
            Flow(260*Scale);Text("优先放入");Same();ImGui.SetNextItemWidth(176*Scale);
            if(ImGui.BeginCombo("##specialTarget",dest=="auto"?"自动分配":SpaceLabel(dest)))
            {
                foreach(var key in LookupKeys().Prepend("bag").Append("bird").Append("auto"))
                {
                    string label=key=="auto"?"自动分配":SpaceLabel(key)+(SortsStore(key)?"":"（未参与）");
                    if(ImGui.Selectable(label+"###dest"+key,dest==key)){o.SetPrimary(id,key);dest=key;}
                }
                ImGui.EndCombo();
            }
            if(o.HasOverflow(id)){Flow(155*Scale);ImGui.TextDisabled("备用仓 "+string.Join("、",o.Destinations(id).Skip(1).Select(SpaceLabel)));}
            if(PickPrecedence(rule))specialSnapshot=null;
            if(rule.AfterPreset)ImGui.TextWrapped("重叠物品先按固定预设存放，满仓后本组接收剩余数量。只命中本组时直接收纳。");
            if(!draft.New)
            {
                Flow("删除自定义组");
                if(ImGui.SmallButton("删除自定义组"))ImGui.OpenPopup("deleteSpecial");
                if(ImGui.BeginPopup("deleteSpecial"))
                {
                    bool blocked=o.Priority.Any(child=>o.ParentOf(child)==id);
                    ImGui.TextColored(Gold,"删除「"+settings.GroupName(id)+"」？");
                    Text(blocked?"请先在高级分类移走子组。":"所有仓库都会移除此组及其单品指定。物品按其余规则重新分类。");
                    ImGui.BeginDisabled(blocked);
                    bool delete=Button("确认删除");
                    ImGui.EndDisabled();Same();
                    if(Button("取消") || delete)ImGui.CloseCurrentPopup();
                    ImGui.EndPopup();
                    if(delete && !blocked)
                    {
                        shelfProposal?.Forget(id);settings.RemoveClass(id);ClearSuggestion();Change();ChangeBoardTab(0);shelfSaved=false;
                        Navigate(1);ShelfNotice("已删除自定义组，未搬动物品。");return;
                    }
                }
            }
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
            ImGui.SetNextItemWidth(302*Scale);
            if(ImGui.InputTextWithHint("##specialQuery","搜索物品名、ID 或肝武系列，含未持有物品",ref specialQuery,72))specialAll=false;
            if(specialQuery!=""){Same();if(ImGui.SmallButton("清除"))specialQuery="";}
            else if(HasPicks()){Flow(134*Scale);ImGui.Checkbox("浏览全部库存",ref specialAll);}
            Flow("更多条件");if(Button("更多条件",specialOptions))specialOptions=!specialOptions;
            if(specialOptions)
            {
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
        int count=specialItems.Where(i=>i.Owned && Here(i.Now)).Select(i=>i.Id).Distinct().Count();
        int absent=specialItems.Count(i=>!i.Owned && Here(i.Now));
        bool Fallback(SpecialItem i)=>rule.AfterPreset && rule.Enabled && i.Now is >0 and <1000 &&
            (o.ItemGroups.TryGetValue(i.Id,out int forced)?forced==id:i.Matches);
        int overflow=specialItems.Count(Fallback);
        int conflicts=specialItems.Count(i=>i.Matches && !Here(i.Now) && !Fallback(i));
        bool hasSource=HasPicks();
        bool browse=!hasSource || specialAll;
        if(reviewSpecial)
        {
            string target=dest=="auto"?"自动分配":string.Join(" → ",o.Destinations(id).Select(SpaceLabel));
            ImGui.TextColored(Aqua,(string.IsNullOrWhiteSpace(rule.Name)?suggested:rule.Name)+"   →   "+target);
            if(rule.AfterPreset)ImGui.TextWrapped("固定预设的目标仓放不下时，剩余数量才进入本组。只命中本组时直接存入。");
            else if(draft.New)ImGui.TextWrapped(dest=="auto"?"只保存分类，仓库去向由整理时自动分配。":"今后获得的匹配物品也会优先放入这里。已有单品指定和背包保护优先。");
            int changed=o.ItemGroups.Count(p=>settings.ItemGroups.GetValueOrDefault(p.Key)!=p.Value && settings.ItemGroups.ContainsKey(p.Key));
            if(changed>0)ImGui.TextColored(Amber,$"将替换 {changed} 个已有的单品指定，两种品质都生效。");
            var redirected=specialItems.Where(x=>Here(x.Now) && settings.PrimaryOf(x.Was)!="auto" && settings.PrimaryOf(x.Was)!=dest)
                .Select(x=>x.Id).Distinct().Count();
            if(redirected>0)ImGui.TextColored(Amber,$"其中 {redirected} 种物品已有其他首选仓，请核对下方变化。");
        }
        if(dest!="auto" && !SortsStore(dest))ImGui.TextColored(Amber,"仓库未参与，本次会顺延到其他仓库。");
        ImGui.Separator();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Aqua,$"库存命中 {count} 种"+(absent>0?$"   预选 {absent} 种":"")+(overflow>0?$"   满仓补位 {overflow} 项":"")+(conflicts>0?$"   其他规则优先 {conflicts} 项":""));
        if(MissingScope || requiresRead){Flow("仅已读库存");ImGui.TextDisabled("仅已读库存");}
        if(!reviewSpecial)
        {
            Flow("单品勾选同时影响 HQ 和 NQ");ImGui.TextDisabled("单品勾选同时影响 HQ 和 NQ");
        }
        else
        {
            string msg=specialInProposal?"保存分类定义，仓库去向随草案应用":"保存后更新预览，暂不搬运";
            Flow(msg);ImGui.TextDisabled(msg);
        }
        string action=reviewSpecial?"保存分类组":"核对分类";
        RightButtons(action);
        ImGui.BeginDisabled(!hasSource || rule.Name.Contains("##") || dirty);
        bool submit=Primary(action);
        ImGui.EndDisabled();
        if(submit)
        {
            if(!reviewSpecial){suggested=draft.SuggestedName(Name);reviewSpecial=true;return;}
            if(string.IsNullOrWhiteSpace(rule.Name))rule.Name=suggested;
            bool staging=specialInProposal && shelfProposal!=null;
            draft.Commit(settings,!staging);
            if(staging && (draft.New || originalSpecialHome!=dest))shelfProposal!.Place(id,dest);
            Change();ChangeBoardTab(0);placementId=id;showEmptyPins=count==0;
            shelfSaved=false;
            ShelfNotice(staging?"已保存分类定义。仓库分配仍为草案。":
                "已保存「"+settings.GroupName(id)+"」 · "+(dest=="auto"?"自动分配":"首选 "+SpaceLabel(dest))+"，已更新整理预览。");
            Navigate(1);return;
        }
        if(rule.Name.Contains("##"))ImGui.TextColored(Amber,"名称不能包含连续的两个 #。");
        else if(!reviewSpecial && draft.New && hasSource && dest=="auto")ImGui.TextDisabled("可只保存分类，稍后再指定仓库。");
        bool drawn=false;
        if(Panel("##specialList",0,Math.Max(170*Scale,ImGui.GetContentRegionAvail().Y-2*Scale)))
        {
            IEnumerable<SpecialItem> rows=specialItems;
            string query=specialQuery.Trim();
            if(!reviewSpecial && query!="")
            {
                SearchShelfItems(query);
                if(!shelfIndexReady)ImGui.TextDisabled($"正在检索游戏物品表 · 已读取 {shelfItemCount} 种");
                else if(shelfResults.Length>60)ImGui.TextDisabled("另列名称最接近的 60 种游戏物品，可用更完整的名称或 ID 缩小范围。");
                rows=rows.Concat(shelfResults.Take(60).Except(specialItems.Select(x=>x.Id)).Select(i=>AbsentSpecial(draft,i)));
            }
            foreach(var x in rows)
            {
                bool relevant=Here(x.Now) || Here(x.Was) || x.Matches || o.ItemGroups.GetValueOrDefault(x.Id)==id || rule.Excluded.Contains(x.Id);
                if(reviewSpecial?!relevant:query==""?!browse && !relevant:
                   !Name(x.Id).Contains(query,StringComparison.OrdinalIgnoreCase) && x.Id.ToString()!=query &&
                   !RelicWeapons.Search(Info(x.Id).Sub,query))continue;
                drawn=true;
                ImGui.PushID((int)x.Id);ImGui.PushID(x.Hq?1:0);
                if(!reviewSpecial)
                {
                    bool picked=Here(x.Now) || Fallback(x);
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
                if(Info(x.Id) is {} info && RelicWeapons.Branch(info.Sub)!=null)
                {Flow(info.FamilyName);ImGui.TextColored(Aqua,info.FamilyName);}
                Flow(x.Locations);ImGui.TextDisabled(x.Locations);
                if(Fallback(x))
                {
                    string from=o.PrimaryOf(x.Now);
                    Flow(200*Scale);ImGui.TextColored(Aqua,(from=="auto"?"预设":SpaceLabel(from))+" 满后 → "+(dest=="auto"?"自动分配":SpaceLabel(dest)));
                }
                else if(reviewSpecial)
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
            if(!drawn && (reviewSpecial || query=="" || shelfIndexReady))ImGui.TextDisabled("暂无匹配物品。可按用途提前设置分组。");
        }
        EndPanel();
    }
}
