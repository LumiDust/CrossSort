using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;

namespace CrossSort;

public sealed partial class Plugin
{
    private const string JoinGroupLabel="加入自定义分组";
    private const string NewItemGroupLabel="新建分组并加入…";

    private bool CanGroupItems()
    {
        if(Running || native!=null || sortDialog || (!demo && (character==0 || character!=player.ContentId)))return false;
        // A special draft owns an isolated copy of all item assignments.
        if(specialDraft==null || section!=3)return true;
        toasts.ShowNormal("跨仓整理 · 请先保存或取消正在编辑的分组。");
        return false;
    }

    private string CustomLabel(int group)
    {
        string home=settings.PrimaryOf(group);
        string suffix=!settings.Active(group)?" · 停用":settings.Classes[group].AfterPreset?" · 补位":"";
        return settings.GroupPath(group)+suffix+(home=="auto"?"":" → "+SpaceLabel(home));
    }

    private void SaveItemGroup(uint[] items,int group)
    {
        if(!CanGroupItems())return;
        int n=settings.BindCustomItems(items,group);
        if(n==0)return;
        ClearSuggestion();
        Change();
        string what=items.Length==1?Name(items[0]):$"{n} 种物品";
        string action=group==0?"已取消自定义指定，恢复按规则分类":
            (settings.Classes[group].AfterPreset?"已加入补位组":"已加入")+"「"+settings.GroupName(group)+"」";
        toasts.ShowNormal(what+" "+action);
    }

    private IMenuItem NativeCustomGroups(uint id,Func<bool> ready)
    {
        // Capture the base ID only. Slots can change while a submenu is open.
        void Show(IMenuItemClickedArgs click,int page)
        {
            if(!ready() || !CanGroupItems())return;
            const int pageSize=12;
            var groups=settings.CustomGroups().ToArray();
            int prior=settings.ItemGroups.GetValueOrDefault(id);
            bool Current()=>ready() && settings.ItemGroups.GetValueOrDefault(id)==prior;
            List<IMenuItem> entries=[new MenuItem{Name=NewItemGroupLabel,OnClicked=_=>{
                if(Current())NewGroupFromItems([id]);
            }}];
            if(prior>=1000)
                entries.Add(new MenuItem{Name="取消指定 · "+settings.GroupName(prior),OnClicked=_=>{
                    if(Current())SaveItemGroup([id],0);
                }});
            foreach(int group in groups.Skip(page*pageSize).Take(pageSize))
            {
                var rule=settings.Classes[group];
                entries.Add(new MenuItem{
                    Name=CustomLabel(group)+(prior==group?" · 已指定":""),
                    IsEnabled=prior!=group && settings.Active(group),
                    OnClicked=_=>{
                        if(Current() && ReferenceEquals(settings.Classes.GetValueOrDefault(group),rule))
                            SaveItemGroup([id],group);
                    }
                });
            }
            if(page>0)entries.Add(new MenuItem{Name="上一页",IsSubmenu=true,OnClicked=next=>Show(next,page-1)});
            if(groups.Length>(page+1)*pageSize)entries.Add(new MenuItem{Name="下一页",IsSubmenu=true,OnClicked=next=>Show(next,page+1)});
            click.OpenSubmenu(Name(id)+" · HQ / NQ 共用"+(prior!=0?" · 改选将替换指定":""),entries);
        }
        return new MenuItem{Name=JoinGroupLabel,IsSubmenu=true,OnClicked=click=>Show(click,0)};
    }

    private void ItemGroupMenu(IEnumerable<uint> ids)
    {
        if(ImGui.BeginMenu("加入物资清单"))
        {
            var list=ids.Distinct().ToArray();
            if(ImGui.MenuItem("新建清单并编辑…"))AddKitItems(null,list);
            for(int i=0;i<settings.Kits.Count;i++)
            {
                var kit=settings.Kits[i];
                bool all=list.All(kit.Items.ContainsKey);
                if(ImGui.MenuItem(kit.Name+"###kit"+i,"",all,!all))AddKitItems(kit,list);
            }
            ImGui.EndMenu();
        }
        if(!ImGui.BeginMenu(JoinGroupLabel))return;
        uint[] items=ids.Where(i=>i!=0).Distinct().ToArray();
        int bound=items.Count(i=>settings.ItemGroups.ContainsKey(i));
        ImGui.TextDisabled($"按物品编号 · {items.Length} 种 · HQ / NQ 共用");
        if(bound>0)ImGui.TextColored(Amber,$"改选将替换 {bound} 种物品的单品指定");
        if(ImGui.MenuItem(NewItemGroupLabel))NewGroupFromItems(items);
        if(items.Any(i=>settings.ItemGroups.GetValueOrDefault(i)>=1000) && ImGui.MenuItem("取消自定义指定，恢复按规则分类"))
            SaveItemGroup(items,0);
        if(settings.CustomGroups().Any())ImGui.Separator();
        foreach(int group in settings.CustomGroups())
        {
            bool current=items.All(i=>settings.ItemGroups.GetValueOrDefault(i)==group);
            if(ImGui.MenuItem(CustomLabel(group)+"###custom"+group,"",current,!current && settings.Active(group)))
                SaveItemGroup(items,group);
        }
        ImGui.EndMenu();
    }

    // Use the row's own ID, never the last selected item from the preview.
    private void ItemGroupPopup(uint id,string scope="",bool useSelection=false)
    {
        if(id==0 || Running || sortDialog || native!=null || !ImGui.BeginPopupContextItem($"##group{scope}_{id}"))return;
        bool multi=useSelection && selected.Count>1 && selected.Contains(id);
        ImGui.TextColored(Gold,multi?$"已选 {selected.Count} 种":Name(id));
        ItemGroupMenu(multi?selected:[id]);
        ImGui.EndPopup();
    }
}
