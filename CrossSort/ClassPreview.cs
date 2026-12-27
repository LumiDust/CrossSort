using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool largePreview;
    private readonly HashSet<uint> classPicked=[];
    private readonly uint[] birdList;
    private uint[] LoadBirdList()
    {
        try
        {
            var file=new FileInfo(Path.Combine(pi.AssemblyLocation.DirectoryName!,"BirdWeapons.txt"));
            if(!file.Exists || file.Length>4096)return [];
            return File.ReadLines(file.FullName).Select(line=>uint.TryParse(line.Trim(),out var id)?id:0)
                .Where(id=>id>0).Distinct().Take(SaddleLayout.Expanded).ToArray();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {log.Warning("CrossSort 无法读取可选的鸟包收藏清单。");return [];}
    }
    private void MemberList(int group,ClassRule rule)
    {
        var known=previewStores.Values.SelectMany(s=>s.Slots).OfType<Stack>().ToLookup(x=>x.Id);
        var forced=settings.ItemGroups.Where(p=>p.Value==group).Select(p=>p.Key).ToHashSet();
        var active=known.Where(g=>g.Any(x=>x.Group==group)).Select(g=>g.Key).ToHashSet();
        bool nested=settings.Priority.Any(i=>settings.ParentOf(i)==group);
        if(!nested && classView==8)classView=0;
        var dest=settings.PrimaryOf(group);
        bool routed=dest!="auto";
        var restored=settings.Assigned(group,"bird")?birdList.Where(id=>known.Contains(id) && Info(id).Weapon).ToArray():[];
        var elsewhere=new HashSet<uint>();
        var family=classView==8?known.Where(g=>g.Any(x=>settings.Within(x.Group,group))).Select(g=>g.Key).ToHashSet():null;
        string count=family==null?$"本组 {active.Count} 种":$"含子组 {family.Count} 种";
        ImGui.TextColored(Gold,$"物品预览   {settings.GroupName(group)}   ·   {count}");
        Flow(200*Scale);
        if(MissingScope)ImGui.TextColored(Amber,"未读全，暂不预测去向");
        else if(family!=null)
        {
            var distribution=plan.Result.Select(p=>(p.Key,Count:p.Value.Count(x=>x!=null && settings.Within(x.Group,group))))
                .Where(p=>p.Count!=0).Select(p=>$"{Label(p.Key)} {p.Count} 格").ToArray();
            if(distribution.Length!=0)ImGui.TextWrapped("预计   "+string.Join("   ·   ",distribution));
        }
        else if(!routed)Hint("同类集中");
        else if(settings.HasOverflow(group))
        {
            foreach(var (key,slots) in plan.Result)
                if(!settings.Assigned(group,key))foreach(var x in slots)if(x?.Group==group)elsewhere.Add(x.Id);
            ImGui.TextWrapped(string.Join(" → ",settings.Destinations(group).Select(key=>
                Label(key)+(plan.Result.TryGetValue(key,out var slots)?$" {slots.Count(x=>x?.Group==group)} 格":" 未参与"))));
            if(elsewhere.Count>0){Flow(100*Scale);ImGui.TextColored(Amber,$"另放 {elsewhere.Count} 种");}
        }
        else if(previewStores.TryGetValue(dest,out var store) && plan.Result.TryGetValue(dest,out var result))
        {
            int Count(Stack?[] slots)=>slots.Count(x=>x?.Group==group);
            foreach(var (key,slots) in plan.Result)
                if(!settings.Assigned(group,key))foreach(var x in slots)if(x?.Group==group)elsewhere.Add(x.Id);
            Hint($"{Label(dest)}   当前 {Count(store.Slots)} 格 → 预计 {Count(result)} 格");
            if(elsewhere.Count>0){Flow(100*Scale);ImGui.TextColored(Amber,$"另放 {elsewhere.Count} 种");}
        }
        else ImGui.TextColored(Amber,Label(dest)+" 未读或未参与");
        Flow("放大预览");if(ImGui.SmallButton(largePreview?"显示规则":"放大预览"))largePreview=!largePreview;
        if(classNotice!=""){ImGui.TextWrapped(classNotice);Same();if(ImGui.SmallButton("知道了"))classNotice="";}
        void Tab(string label,int index)
        {
            if(index!=0)Flow(label);
            if(ViewTab(label,classView==index)){classView=index;classPicked.Clear();classSearch="";}
        }
        Tab("本组",0);if(nested)Tab("含子组",8);
        Tab("全部已读",1);Tab("武器和盾",4);Tab($"指定 {forced.Count}",2);Tab($"排除 {rule.Excluded.Count}",3);
        Tab("其他组优先",5);
        var review=known.Where(g=>Info(g.Key).Review && !settings.ItemGroups.ContainsKey(g.Key)).Select(g=>g.Key).ToArray();
        if(review.Length>0 || classView==7)Tab($"待核对 {review.Length}",7);
        if(classView==7)ImGui.TextWrapped("用途或装备来源不明确。可右键指定分类，已指定的物品会从此处移除。");
        if(restored.Length>0)Tab($"原鸟包 {restored.Length}",6);
        if(classView==6)
        {
            int added=restored.Count(id=>!settings.ItemGroups.ContainsKey(id) && !rule.Excluded.Contains(id));
            if(added>0 && Button($"收录 {added} 种到本组"))
            {
                foreach(var id in restored)
                    if(!settings.ItemGroups.ContainsKey(id) && !rule.Excluded.Contains(id))settings.AssignItem(id,group);
                Change();classView=0;classPicked.Clear();classSearch="";
            }
            if(added>0)Same();
            ImGui.TextDisabled("本地收藏清单与已读武器的交集，保留已有指定和排除。");
        }
        ImGui.SetNextItemWidth(193*Scale);
        ImGui.InputTextWithHint("##find","搜物品名、编号或细分",ref classSearch,60);
        Same();if(ImGui.SmallButton("清空")){classSearch="";classPicked.Clear();}
        if(uint.TryParse(classSearch,out var extra) && extra>0 && Info(extra).Icon>0)
        {
            Flow("指定 "+Name(extra));if(ImGui.SmallButton("指定 "+Name(extra))){settings.AssignItem(extra,group);classView=2;Change();}
        }
        else if(classPicked.Count>0)
        {
            Flow(95*Scale);Text($"已选 {classPicked.Count} 种");
            Flow("指定到本组");if(ImGui.SmallButton("指定到本组"))ApplySelection(group,0);
            Flow("排除");if(ImGui.SmallButton("排除"))ApplySelection(group,1);
            Flow("取消指定");if(ImGui.SmallButton("取消指定"))ApplySelection(group,2);
        }
        else {Flow(290*Scale);ImGui.TextDisabled("悬停看去向   Ctrl 多选   右键分组   橙框为另放");}
        IEnumerable<uint> all=known.Select(g=>g.Key);
        IEnumerable<uint> ids=classView switch
        {
            0=>active,1=>all,2=>forced,3=>rule.Excluded,4=>all.Where(i=>Info(i).Weapon),6=>restored,7=>review,
            8=>family??all.Where(i=>known[i].Any(x=>settings.Within(x.Group,group))),
            _=>all.Where(i=>known[i].Any(x=>!settings.Within(x.Group,group) && settings.MatchesGroup(group,Info(i),x.Hq)))
        };
        if(Panel($"##icons{classView}",0,0))
        {
            var list=ImGui.GetWindowDrawList();
            float size=42*Scale,gap=4*Scale;
            int cols=Math.Max(1,(int)((ImGui.GetContentRegionAvail().X+gap)/(size+gap)));
            int shown=0;
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing,new Vector2(gap));
            foreach(uint id in ids.Where(i=>classSearch=="" || Name(i).Contains(classSearch,StringComparison.OrdinalIgnoreCase)
                || Info(i).FamilyName.Contains(classSearch,StringComparison.OrdinalIgnoreCase)
                || i.ToString().Contains(classSearch)).OrderBy(i=>classView==6?Array.IndexOf(restored,i):Info(i).FamilyCategory)
                .ThenBy(i=>Info(i).Sub).ThenBy(i=>Info(i).Category).ThenBy(i=>i).ToArray())
            {
                if(shown++%cols!=0)ImGui.SameLine(0,gap);
                ImGui.PushID((int)id);
                var pos=ImGui.GetCursorScreenPos();var end=pos+new Vector2(size);
                ImGui.InvisibleButton("##preview",new Vector2(size));
                bool hover=ImGui.IsItemHovered(),picked=classPicked.Contains(id);
                if(ImGui.IsItemVisible())
                {
                    var info=Info(id);
                    var rows=known[id].Where(x=>classView switch {0=>x.Group==group,8=>settings.Within(x.Group,group),_=>true});
                    int total=rows.Sum(x=>x.Count),hq=rows.Where(x=>x.Hq).Sum(x=>x.Count);
                    list.AddRectFilled(pos,end,0xff51483f,5);
                    if(info.Icon>0)
                    {
                        var wrap=textures.GetFromGameIcon(new GameIconLookup(info.Icon,hq>0 && hq==total,true)).GetWrapOrEmpty();
                        list.AddImage(wrap.Handle,pos+Vector2.One,end-Vector2.One);
                    }
                    void Caption(Vector2 at,string text,uint color)
                    {
                        list.AddText(at+Vector2.One,0xff000000,text);list.AddText(at,color,text);
                    }
                    if(total!=1)
                    {
                        string text=total.ToString();
                        Caption(end-ImGui.CalcTextSize(text)-new Vector2(2),text,0xffffffff);
                    }
                    if(hq>0)Caption(pos+Vector2.One,hq==total?"H":"H+",0xff95ebff);
                    if(forced.Contains(id))list.AddCircleFilled(pos+new Vector2(size-6*Scale,6*Scale),4*Scale,0xff7deaff);
                    if(picked || hover)list.AddRect(pos,end,0xff7deaff,5,ImDrawFlags.None,2);
                    else if(elsewhere.Contains(id))list.AddRect(pos,end,0xff448aff,5,ImDrawFlags.None,2);
                    if(hover)
                    {
                        ImGui.BeginTooltip();
                        ImGui.TextColored(Gold,$"{info.Name}    #{id}    NQ ×{total-hq}   HQ ×{hq}");
                        Text($"{Groups.Categories.FirstOrDefault(c=>c.Id==info.Category).Name}   {SourceLabel(info)}");
                        if(info.Sub!=0)ImGui.TextColored(Aqua,info.FamilyName);
                        if(info.Evidence!="")ImGui.TextDisabled("识别依据 · "+info.Evidence);
                        foreach(var x in known[id].DistinctBy(x=>x.Hq))
                            Text($"{x.Grade}   {settings.GroupPath(x.Group)}"+(x.Locked?"    受保护":""));
                        if(forced.Contains(id))Hint("单品指定到本组");
                        if(rule.Excluded.Contains(id))ImGui.TextColored(Amber,"已从本组排除");
                        if(!MissingScope)Movement(id);
                        foreach(var s in previewStores.Values.Where(s=>!plan.Result.ContainsKey(s.Key) && s.Slots.Any(x=>x?.Id==id)))
                            ImGui.TextDisabled(s.Name+"   未参与");
                        ImGui.EndTooltip();
                    }
                    if(ImGui.IsItemClicked())
                    {
                        if(!ImGui.GetIO().KeyCtrl)classPicked.Clear();
                        if(!classPicked.Add(id))classPicked.Remove(id);
                    }
                    if(ImGui.IsItemClicked(ImGuiMouseButton.Right) && !picked){classPicked.Clear();classPicked.Add(id);}
                }
                if(ImGui.BeginPopupContextItem("actions"))
                {
                    Text(classPicked.Count>1?$"已选 {classPicked.Count} 种":Name(id));
                    ItemGroupMenu(classPicked);
                    if(ImGui.MenuItem("指定到本组"))ApplySelection(group,0);
                    if(ImGui.MenuItem("从本组排除"))ApplySelection(group,1);
                    if(ImGui.MenuItem("取消本组指定"))ApplySelection(group,2);
                    if(ImGui.MenuItem("撤销本组排除"))ApplySelection(group,3);
                    ImGui.EndPopup();
                }
                ImGui.PopID();
            }
            ImGui.PopStyleVar();
            if(shown==0)ImGui.TextDisabled("没有符合条件的物品。可切换到「全部已读」或按编号补录。");
        }
        EndPanel();
    }
    private void ApplySelection(int group,int action)
    {
        foreach(uint id in classPicked)
        {
            if(action==0)settings.AssignItem(id,group);
            else if(action==1)settings.ExcludeItem(id,group);
            else if(action==2 && settings.ItemGroups.GetValueOrDefault(id)==group)settings.AssignItem(id,0);
            else if(action==3)settings.Classes[group].Excluded.Remove(id);
        }
        classPicked.Clear();Change();
    }
}
