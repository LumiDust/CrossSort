using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private int movingGroup;
    private static readonly int[] Stripes=[0xa98959,0x579dbb,0xd68b52,0xb28bca,0x6599bc,0xa078b4,0x4f9d84,
        0xd17789,0x6d96c2,0xb8a340,0x7389ca,0x998778,0xe29864,0x6eb4ad,0x9bab5e];
    private void ApplyPreset()
    {
        var ids=LookupKeys().Where(Included).Take(4).ToList();
        for(int i=1;i<Groups.Names.Length;i++)
        {
            var dest=Groups.Defaults[i];
            int index=dest[0]-'A';
            settings.Overflow.Remove(i);settings.RouteModes.Remove(i);
            settings.Routes[i]=dest=="bag"?"bag":index<ids.Count?ids[index]:"auto";
        }
        Change();
    }
    private void Route(int id,string key,int near=0)
    {
        settings.SetPrimary(id,key);
        if(near!=0 && id!=near)
        {
            int at=settings.Priority.IndexOf(near);
            settings.Priority.Remove(id);
            settings.Priority.Insert(at,id);
        }
        movingGroup=0; Change();
    }
    private void SetParticipation(string key,bool enabled)
    {
        if(key!="bird" && settings.NoRetainers)
        {
            settings.Exclude.UnionWith(LookupKeys());settings.NoRetainers=false;
        }
        if(key=="bird")settings.UseBird=enabled;
        if(enabled) settings.Exclude.Remove(key); else settings.Exclude.Add(key);
        if(key!="bird" && !LookupKeys().Any(Included)) settings.NoRetainers=true;
        Change();
    }

    private void Board()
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
        SupplyShortcut();
        if(cacheIssue!="")ImGui.TextColored(Amber,cacheIssue);
        var boxes=LookupKeys().ToList();
        float w=ImGui.GetContentRegionAvail().X;
        int cols=WorkspaceLayout.Columns(w/Scale,boxes.Count,210,8);
        float width=(w-(cols-1)*7*Scale)/cols;
        float room=ImGui.GetContentRegionAvail().Y;
        float height=Math.Clamp((room-6*Scale)*0.563f,244*Scale,364*Scale);
        for(int i=0;i<boxes.Count;i++)
        {
            if(i%cols>0)Same();
            Depot(boxes[i],width,height);
        }
        string[] rest=["bag","bird","auto"];
        cols=WorkspaceLayout.Columns(w/Scale,rest.Length,210,3);
        width=(w-(cols-1)*7*Scale)/cols;
        float lower=Math.Max(171*Scale,(ImGui.GetContentRegionAvail().Y-2*Scale)/MathF.Ceiling((float)rest.Length/cols));
        for(int i=0;i<rest.Length;i++)
        {
            if(i%cols>0)Same();
            Depot(rest[i],width,lower);
        }
        if(movingGroup!=0 && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetTooltip($"移动  {settings.GroupName(movingGroup)}");
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left)) movingGroup=0;
    }

    private void Depot(string key,float width,float height)
    {
        bool auto=key=="auto", bag=key=="bag";
        bool included=!auto && Included(key);
        var groups=settings.Priority.Where(i=>auto?settings.Routes.GetValueOrDefault(i,"auto")=="auto":settings.Assigned(i,key)).ToArray();
        var start=ImGui.GetCursorScreenPos();
        if(Panel("##warehouse"+key,width,height))
        {
            var slots=plan.Result.GetValueOrDefault(key);
            var original=previewStores.GetValueOrDefault(key);
            bool ready=included && slots!=null && original!=null;
            if(auto || bag)ImGui.TextColored(Gold,auto?"自动分配":"背包");
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Text,included?Gold:Rgb(colors.Muted));
                if(ImGui.Checkbox(Label(key)+"##scope",ref included))SetParticipation(key,included);
                ImGui.PopStyleColor();
                if(ImGui.IsItemHovered())ImGui.SetTooltip("勾选参与整理。取消勾选会保留分配规则。");
            }
            string tag=auto?$"{groups.Length} 组":!included?"未参与":!ready?"待读取":
                $"{original!.Slots.Count(x=>x!=null)} → {slots!.Count(x=>x!=null)} / {slots!.Length}";
            if(original?.Cached==true && ready)tag="缓存 "+tag;
            float right=ImGui.GetCursorPosX()+ImGui.GetContentRegionAvail().X-ImGui.CalcTextSize(tag).X;
            if(ImGui.GetItemRectMax().X-ImGui.GetWindowPos().X+5*Scale<right){Same();ImGui.SetCursorPosX(right);}
            ImGui.TextColored(ready && slots!.All(x=>x!=null)?Amber:Rgb(colors.Muted),tag);
            if(original?.Cached==true && ImGui.IsItemHovered())ImGui.SetTooltip($"本机缓存 {original.Time:yyyy-MM-dd HH:mm}，访问时核对");
            if(ready)Capacity(slots!);
            else ImGui.Separator();
            if(Button("选分类"))ImGui.OpenPopup("choose");
            if(!bag && !auto)
            {
                bool strict=settings.Strict.Contains(key);
                Flow(111*Scale);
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
                Same();if(Button($"背包规则 {settings.Rules.Count+settings.NoBag.Count}"))OpenFavorites();
                if(deposits.Count>0){Flow(DepositPick.SelectionLabel(deposits.Count));if(Button(DepositPick.SelectionLabel(deposits.Count)))OpenDepositList();}
            }
            else {Same();ImGui.TextDisabled("同类尽量集中");}
            if(ImGui.BeginPopup("choose"))
            {
                foreach(int group in settings.Priority.ToArray())
                {
                    bool here=groups.Contains(group);
                    ImGui.PushID(group);
                    if(ImGui.MenuItem(settings.GroupName(group),"",here))
                    {
                        if(auto)Route(group,"auto");
                        else ToggleDestination(group,key);
                    }
                    if(!auto && ImGui.IsItemHovered())ImGui.SetTooltip(here?"从本组移除该仓库":"已有首选时追加为备用仓。拖入分类可更换首选。");
                    ImGui.PopID();
                }
                ImGui.EndPopup();
            }
            if(groups.Length==0)ImGui.TextDisabled("拖入分类组或点击「选分类」");
            for(int i=0;i<groups.Length;i++)
            {
                int group=groups[i];
                ImGui.PushID(group);
                int used=slots?.Count(x=>x?.Group==group)??0;
                var extent=new Vector2(ImGui.GetContentRegionAvail().X,28*Scale);
                var p=ImGui.GetCursorScreenPos();
                ImGui.InvisibleButton("group",extent);
                var list=ImGui.GetWindowDrawList();
                bool over=ImGui.IsMouseHoveringRect(p,p+extent);
                if(over)list.AddRectFilled(p,p+extent,ImGui.GetColorU32(Rgb(colors.Field)),4);
                list.AddRectFilled(p+new Vector2(4,4)*Scale,p+new Vector2(7,24)*Scale,ImGui.GetColorU32(Rgb(Stripes[group%Stripes.Length])),2);
                var order=settings.Destinations(group).ToList();
                string rank=order.Count>1?(order[0]==key?"首选  ":$"备{order.IndexOf(key)}  "):"";
                var title=$"{i+1}   {rank}{settings.GroupName(group)}";
                float rightInset=6*Scale;
                if(ready)
                {
                    int before=previewStores.GetValueOrDefault(key)?.Slots.Count(x=>x?.Group==group)??0;
                    string amount=before==used?$"{used} 格":$"{before}→{used} 格";
                    rightInset=ImGui.CalcTextSize(amount).X+7*Scale;
                    list.AddText(p+new Vector2(extent.X-rightInset,6*Scale),
                        ImGui.GetColorU32(ImGuiCol.TextDisabled),amount);
                }
                bool clipped=ImGui.CalcTextSize(title).X>extent.X-rightInset-16*Scale;
                if(clipped)
                {
                    while(title.Length>2 && ImGui.CalcTextSize(title+"…").X>extent.X-rightInset-16*Scale)title=title[..^1];
                    title+="…";
                }
                list.AddText(p+new Vector2(12,6)*Scale,ImGui.GetColorU32(settings.Classes[group].Enabled?ImGuiCol.Text:ImGuiCol.TextDisabled),title);
                if(ImGui.IsItemHovered() && movingGroup==0)
                {
                    ImGui.BeginTooltip();
                    ImGui.TextColored(Gold,settings.GroupName(group)+(settings.Classes[group].Enabled?"":"  ·  已停用"));
                    if(!MissingScope)
                    {
                        foreach(var (dest,items) in plan.Result)
                        {
                            int n=items.Count(x=>x?.Group==group);
                            if(n>0)Text($"{Label(dest)}    {n} 格");
                        }
                    }
                    if(order.Count>1)Hint(string.Join(" → ",order.Select(Label)));
                    ImGui.TextDisabled("双击查看物品，右键设置仓库顺序");
                    ImGui.EndTooltip();
                }
                if(over && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)){movingGroup=0;OpenClass(group);largePreview=true;}
                else if(ImGui.IsItemClicked()) movingGroup=group;
                if(over && movingGroup!=0 && ImGui.IsMouseReleased(ImGuiMouseButton.Left) && ImGui.GetMouseDragDelta().Length()>4)
                    Route(movingGroup,settings.Assigned(movingGroup,key)?settings.Routes[movingGroup]:key,group);
                if(ImGui.BeginPopupContextItem("group-actions"))
                {
                    if(ImGui.MenuItem("编辑分类规则"))OpenClass(group);
                    if(i>0 && ImGui.MenuItem("提高优先级")) Route(group,settings.Routes.GetValueOrDefault(group,"auto"),groups[i-1]);
                    if(i<groups.Length-1 && ImGui.MenuItem("降低优先级"))Route(group,settings.Routes.GetValueOrDefault(group,"auto"),groups[i+1]);
                    ImGui.Separator();
                    DestinationMenu(group);
                    ImGui.EndPopup();
                }
                ImGui.PopID();
            }
        }
        EndPanel();
        if(movingGroup!=0 && ImGui.IsMouseReleased(ImGuiMouseButton.Left) && ImGui.GetMouseDragDelta().Length()>4 &&
            ImGui.IsMouseHoveringRect(start,start+new Vector2(width,height))) Route(movingGroup,key);
    }
}
