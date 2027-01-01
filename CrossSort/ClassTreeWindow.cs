using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly HashSet<int> foldedGroups=[];
    private int deleteGroup;
    private bool openGroupDelete;
    private static string KindLabel(int id,ClassRule rule)=>id<1000?"固定预设":rule.AfterPreset?"自定义 · 满仓补位":"自定义 · 优先";

    private bool PickPrecedence(ClassRule rule)
    {
        int mode=rule.AfterPreset?1:0;
        Flow(217*Scale);Text("匹配顺序");Same();ImGui.SetNextItemWidth(148*Scale);
        bool changed=ImGui.Combo("##precedence",ref mode,["优先于固定预设","固定预设满仓补位"],2);
        if(changed)rule.AfterPreset=mode==1;
        if(ImGui.IsItemHovered())ImGui.SetTooltip("优先：同时命中时使用本组。\n补位：先按固定预设存放，剩余再进本组。\n只命中本组时直接使用本组。");
        return changed;
    }
    private void GroupMenu(int id,ShelfProposal? draft=null)
    {
        var o=draft?.Rules??settings;
        ImGui.TextDisabled(KindLabel(id,o.Classes[id]));
        if(id>=1000)
        {
            bool after=o.Classes[id].AfterPreset;
            if(draft==null && ImGui.MenuItem(after?"改为优先于预设":"改为满仓补位"))
            {settings.Classes[id].AfterPreset=!after;Change();}
            if(ImGui.MenuItem("删除自定义组…")){deleteGroup=id;openGroupDelete=true;}
        }
        else if(ImGui.BeginMenu(draft==null?"管理排除仓库":"从仓库移出"))
        {
            foreach(string key in LookupKeys().Prepend("bag").Append("bird"))
            {
                bool removed=o.Avoids(id,key);
                bool inherited=removed && o.RouteOwner(id)!=id;
                string action=!removed?"排除此仓":inherited?"跟随上级排除":draft!=null?"已排除":"恢复接收";
                if(ImGui.MenuItem(SpaceLabel(key)+" · "+action+"###remove"+key,"",false,!removed || !inherited && draft==null))
                {
                    if(draft!=null)draft.Remove(id,key);
                    else ToggleShelfExclusion(id,key,!removed);
                }
            }
            ImGui.EndMenu();
        }
        ImGui.Separator();
    }
    private void ConfirmDeleteGroup()
    {
        if(deleteGroup<1000 || !settings.Classes.ContainsKey(deleteGroup))return;
        const string title="删除自定义组###deleteCustom";
        if(openGroupDelete){ImGui.OpenPopup(title);openGroupDelete=false;}
        if(!ImGui.BeginPopupModal(title,ImGuiWindowFlags.AlwaysAutoResize))return;
        bool blocked=settings.Priority.Any(i=>settings.ParentOf(i)==deleteGroup);
        ImGui.TextColored(Gold,settings.GroupName(deleteGroup));
        Text(blocked?"请先移走或删除此组的子组。":"从所有仓库删除此组及其单品指定，物品将按其余规则重新分类。");
        Text("立即保存分类更改，游戏物品不会移动。");
        ImGui.BeginDisabled(blocked);bool confirm=Button("确认删除");ImGui.EndDisabled();Same();
        bool cancel=Button("取消");
        if(confirm && !blocked)
        {
            shelfProposal?.Forget(deleteGroup);
            settings.RemoveClass(deleteGroup);ClearDepotSelection();ClearSuggestion();
            if(editingGroup==deleteGroup)editingGroup=settings.Priority.First(i=>settings.ParentOf(i)==0);
            Change();ShelfNotice("已删除自定义组，物品已重新分类。");
        }
        if(confirm || cancel){deleteGroup=0;ImGui.CloseCurrentPopup();}
        ImGui.EndPopup();
    }
    private readonly HashSet<ClassSource> expandedSources=[];
    private void CollapseClasses()
    {
        foldedGroups.Clear();
        foldedGroups.UnionWith(settings.Priority.Select(settings.ParentOf).Where(i=>i!=0));
        editingGroup=settings.Priority.First(i=>settings.ParentOf(i)==0);
        classPicked.Clear();classSearch=categorySearch=groupFilter=classNotice="";
        classView=foldedGroups.Contains(editingGroup)?8:0;
    }

    private void ClassMenu(Action<int,string> action,bool activeOnly=false)
    {
        var children=settings.Priority.ToLookup(settings.ParentOf);
        void Draw(int parent)
        {
            foreach(int id in children[parent])
            {
                if(activeOnly && !settings.Active(id))continue;
                ImGui.PushID(id);
                var name=settings.GroupName(id);
                if(!children.Contains(id))action(id,name);
                else if(ImGui.BeginMenu(name))
                {
                    action(id,"整组 · "+name);
                    ImGui.Separator();Draw(id);
                    ImGui.EndMenu();
                }
                ImGui.PopID();
            }
        }
        Draw(0);
    }

    private void ShowSources(string popup,ClassRule? parent=null,int id=0)
    {
        categorySearch="";
        expandedSources.Clear();
        if(parent!=null)
        {
            foreach(var root in ClassSource.Roots)
                if(ExpandPath(root))expandedSources.Add(root);
            if(id is 2 or 3 or 4)expandedSources.Add(ClassSource.Branches["gear"]);
            bool ExpandPath(ClassSource source)
            {
                bool found=source.Selected(parent);
                foreach(var child in source.Children)found|=ExpandPath(child);
                if(found && source.Children.Length>0)expandedSources.Add(source);
                return found;
            }
        }
        ImGui.OpenPopup(popup);
    }

    // A label selects a whole branch. Only the disclosure arrow changes visibility.
    private void SourcePicker(ClassRule? edit,int parent=0,Action? draftChanged=null)
    {
        bool create=edit==null;
        if(create && parent!=0)ImGui.TextColored(Gold,"在「"+settings.GroupName(parent)+"」下添加子组");
        ImGui.SetNextItemWidth(245*Scale);
        ImGui.InputTextWithHint("##query","搜索大类、细分或来源",ref categorySearch,50);
        Same();if(Button(create?"取消":"完成"))ImGui.CloseCurrentPopup();
        if(create)
        {
            if(ImGui.SmallButton("空白分类组"))CreateGroup(new(){Name="新分类组",Preset=false},parent);
            if(parent==0)
            {
                Same();if(ImGui.SmallButton(GlamTitle))CreateGroup(new(){Name=GlamTitle,Preset=false,Dyes=true,Glamour=true},0,"bird");
                Same();if(ImGui.SmallButton(ShopTitle))CreateGroup(new(){Name=ShopTitle,Preset=false,Shop=true},0);
            }
        }
        ImGui.TextDisabled(create?"点名称建组并置于同级首位，点箭头展开细分":"可直接勾选整类，多个来源匹配任意一项");
        string query=categorySearch.Trim();
        bool Matches(ClassSource node)=>node.Name.Contains(query,StringComparison.OrdinalIgnoreCase) ||
            node.Children.Any(Matches);
        void DrawNode(ClassSource node,int level,bool showAll)
        {
            if(!showAll && !Matches(node))return;
            ImGui.PushID(node.Branch!=""?node.Branch:node.Type!=0?"t"+node.Type:"s"+node.Sub);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX()+level*17*Scale);
            bool open=query!="" || expandedSources.Contains(node);
            if(node.Children.Length>0)
            {
                if(ImGui.ArrowButton("##open",open?ImGuiDir.Down:ImGuiDir.Right) && query=="")
                {
                    if(open)expandedSources.Remove(node);else expandedSources.Add(node);
                    open=!open;
                }
                Same();
            }
            else ImGui.SetCursorPosX(ImGui.GetCursorPosX()+ImGui.GetFrameHeight()+ImGui.GetStyle().ItemSpacing.X);
            if(create)
            {
                ImGui.AlignTextToFramePadding();
                if(ImGui.Selectable(node.Name+"###create",false,ImGuiSelectableFlags.DontClosePopups))
                {
                    var rule=new ClassRule{Name=node.Name,Preset=false};
                    node.Select(rule,true);
                    CreateGroup(rule,parent);
                }
            }
            else
            {
                bool on=node.Checked(edit!);
                if(ImGui.Checkbox(node.Name+"###source",ref on))
                {node.Select(edit!,on);if(draftChanged==null)Change();else draftChanged();}
            }
            if(open)
            {
                bool entire=showAll || node.Name.Contains(query,StringComparison.OrdinalIgnoreCase);
                foreach(var child in node.Children)DrawNode(child,level+1,entire);
            }
            ImGui.PopID();
        }
        if(Panel("##sources",365*Scale,334*Scale))
        {
            foreach(var root in ClassSource.Roots)DrawNode(root,0,query=="");
        }
        EndPanel();
    }

    private void CreateGroup(ClassRule rule,int parent,string target="auto")
    {
        rule.Parent=parent;
        rule.FollowParent=parent!=0;
        int id=settings.AddClass(rule,target);
        largePreview=false;groupFilter="";OpenClass(id);
        if(rule.Types.Count+rule.Subs.Count+rule.Branches.Count==0 && !rule.Shop && !rule.Glamour)classView=1;
        Change();ImGui.CloseCurrentPopup();
    }

    private void DrawClassTree()
    {
        var children=settings.Priority.ToLookup(settings.ParentOf);
        var used=Scope().SelectMany(x=>x.Slots).OfType<Stack>().CountBy(x=>x.Group).ToDictionary();
        var visible=new HashSet<int>();
        string query=groupFilter.Trim();
        foreach(int id in settings.Priority)
        {
            int parent=settings.ParentOf(id);
            if(parent!=0)used[parent]=used.GetValueOrDefault(parent)+used.GetValueOrDefault(id);
            if(query=="" || (settings.GroupPath(id)+" "+DestinationLabel(id)).Contains(query,StringComparison.OrdinalIgnoreCase))
                visible.Add(id);
            if(visible.Contains(id) && parent!=0)visible.Add(parent);
        }
        void Render(int parent,int depth)
        {
            int i=0;
            foreach(int id in children[parent].OrderByDescending(i=>i>=1000))
            {
                i++;
                if(!visible.Contains(id))continue;
                var rule=settings.Classes[id];
                bool hasChildren=children.Contains(id);
                bool open=query!="" || !foldedGroups.Contains(id);
                ImGui.PushID(id);
                float left=ImGui.GetCursorPosX()+depth*13*Scale;
                ImGui.SetCursorPosX(left);
                if(hasChildren)
                {
                    if(ImGui.ArrowButton("##fold",open?ImGuiDir.Down:ImGuiDir.Right) && query=="")
                    {
                        if(open)foldedGroups.Add(id);else foldedGroups.Remove(id);
                        open=!open;
                    }
                    Same();
                }
                else ImGui.SetCursorPosX(left+ImGui.GetFrameHeight()+ImGui.GetStyle().ItemSpacing.X);
                string title=$"{i}   {settings.GroupName(id)}";
                if(id>=1000)ImGui.PushStyleColor(ImGuiCol.Text,Aqua);
                if(ImGui.Selectable(title+"###class",id==editingGroup))OpenClass(id);
                if(id>=1000)ImGui.PopStyleColor();
                if(ImGui.IsItemHovered())ImGui.SetTooltip(settings.GroupPath(id)+"   ·   "+used.GetValueOrDefault(id)+" 格（含子组）\n"+
                    (id>=1000?"右键管理优先度或删除自定义组":"右键调整去向或从仓库移出"));
                if(ImGui.IsItemClicked(ImGuiMouseButton.Right))ImGui.OpenPopup("##destinations");
                ImGui.SetCursorPosX(left+ImGui.GetFrameHeight()+ImGui.GetStyle().ItemSpacing.X);
                string dest=!rule.Enabled?"已停用":!settings.Active(id)?"上级未启用细分":
                    (rule.FollowParent?"随上级 · ":"")+DestinationLabel(id);
                ImGui.TextDisabled($"{KindLabel(id,rule)} · {dest} · {used.GetValueOrDefault(id)} 格");
                if(ImGui.BeginPopupContextItem("##destinations"))
                {
                    ImGui.TextColored(Gold,settings.GroupPath(id));GroupMenu(id);DestinationMenu(id);ImGui.EndPopup();
                }
                ImGui.PopID();
                if(open && hasChildren)Render(id,depth+1);
            }
        }
        Render(0,0);
        if(visible.Count==0)ImGui.TextDisabled("未找到分类组");
    }

    private bool HierarchyControls(int id,ClassRule rule)
    {
        if(!InitialGroups.Known(id))
        {
            Text("上级");Same();ImGui.SetNextItemWidth(152*Scale);
            if(ImGui.BeginCombo("##parent",rule.Parent==0?"顶层分类":settings.GroupName(rule.Parent)))
            {
                if(ImGui.Selectable("顶层分类",rule.Parent==0) && rule.Parent!=0)
                {
                    settings.MoveUnder(id,0);OpenClass(id);Change();
                }
                ClassMenu((parent,label)=>
                {
                    if(settings.CanMoveUnder(id,parent) && ImGui.MenuItem(label,"",rule.Parent==parent) && rule.Parent!=parent)
                    {
                        settings.MoveUnder(id,parent);OpenClass(id);Change();
                    }
                });
                ImGui.EndCombo();
            }
            Flow("+ 自定义子组");
        }
        ImGui.BeginDisabled(settings.Depth(id)>=Options.MaxDepth);
        if(Button("+ 自定义子组"))ShowSources("childGroup",rule,id);
        ImGui.EndDisabled();
        if(ImGui.BeginPopup("childGroup"))
        {
            SourcePicker(null,id);
            ImGui.EndPopup();
            if(editingGroup!=id)return true;
        }
        if(settings.Priority.Any(i=>settings.ParentOf(i)==id))
        {
            Flow("启用细分");
            bool use=rule.UseChildren;
            if(ImGui.Checkbox("启用细分",ref use)){rule.UseChildren=use;Change();}
            if(ImGui.IsItemHovered())ImGui.SetTooltip("关闭后按本组统一分配，保留子组规则和仓库设置。");
        }
        if(rule.Parent!=0)
        {
            if(!settings.Active(id) && rule.Enabled)ImGui.TextColored(Amber,"上级规则或细分已停用。");
            ImGui.TextWrapped("仅匹配上级范围内的物品。未命中子组的物品仍由上级接收。");
        }
        return false;
    }
}
