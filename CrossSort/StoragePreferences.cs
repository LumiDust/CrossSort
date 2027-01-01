using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.ContextMenu;

namespace CrossSort;

public sealed partial class Plugin
{
    private static string ModeLabel(StorageMode mode)=>mode switch
    {
        StorageMode.Minimal=>"尽量少搬",
        StorageMode.Together=>"尽量集中同类",
        _=>"按库存自动分配"
    };

    private void StorageModePicker()
    {
        ImGui.SetNextItemWidth(163*Scale);
        if(ImGui.BeginCombo("##storageMode",ModeLabel(settings.StorageMode)+(settings.AllowExchanges.HasValue?" *":"")))
        {
            foreach(var mode in Enum.GetValues<StorageMode>())
            {
                if(ImGui.Selectable(ModeLabel(mode),settings.StorageMode==mode))
                {settings.StorageMode=mode;Change();}
                if(ImGui.IsItemHovered())ImGui.SetTooltip(mode switch
                {
                    StorageMode.Minimal=>"尽量保留原仓，仍会合堆、整理仓内顺序。",
                    StorageMode.Together=>"优先让同类放在一起，必要时调换其他物品的仓库。",
                    _=>"先满足手动指定，再跨多个雇员集中同类。集中效果相同时优先少搬，满仓互换需至少 2 个背包空格。"
                });
            }
            ImGui.Separator();
            ImGui.TextDisabled("保留所有自定义偏好");
            ImGui.EndCombo();
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("自动分配未指定去向的物品。切换模式不会重置偏好。"+
            (settings.AllowExchanges.HasValue?"\n* 已自定义换仓策略，前往设置可恢复跟随模式。":""));
    }

    private void ExchangePreference()
    {
        string[] labels=["跟随模式","允许调换自动分类","不调换其他分类"];
        int value=settings.AllowExchanges switch {true=>1,false=>2,null=>0};
        ImGui.SetNextItemWidth(208*Scale);
        if(ImGui.BeginCombo("##exchangePolicy",labels[value]))
        {
            for(int i=0;i<labels.Length;i++)
                if(ImGui.Selectable(labels[i],i==value))
                {settings.AllowExchanges=i==0?null:i==1;Change();}
            ImGui.EndCombo();
        }
        if(value==0)ImGui.TextDisabled(settings.ExchangeAutomaticGroups?"多名雇员可互相腾位，优先满足手动指定":
            settings.Exchanges?"当前允许调换":"当前尽量保留原仓");
    }

    private void DailyScope()
    {
        var keys=LookupKeys().ToArray();
        if(!demo && (keys.Length==0 || tourFailed || bellSession.Searching || bellSession.Phase==BellPhase.Opening))
            BellBar();
        var data=BoardData();
        var stores=keys.Prepend("bag").Append("bird").ToArray();
        float available=ImGui.GetContentRegionAvail().X;
        int cols=WorkspaceLayout.Columns(available/Scale,stores.Length,146,6);
        int rows=(stores.Length+cols-1)/cols;
        cols=(stores.Length+rows-1)/rows;
        float width=(available-(cols-1)*ImGui.GetStyle().ItemSpacing.X-1)/cols;
        for(int n=0;n<stores.Length;n++)
        {
            if(n%cols!=0)Same();
            BoardStore(stores[n],width,data,true);
        }
    }

    private int HomeGroup(int id)=>id>0 && settings.Within(id,258) &&
        settings.RouteOwner(id)==settings.RouteOwner(258)?258:id;
    private string DestinationLabel(string key)=>SpaceLabel(key)+(SortsStore(key)?"":"（未参与）");

    private void SaveHome(IEnumerable<uint> ids,string? target)
    {
        foreach(uint id in ids)settings.PreferItem(id,target);
        ClearSuggestion();Change();
    }
    private void SaveGroupHome(int group,string? key)
    {
        if(!settings.Classes.ContainsKey(group))return;
        if(key==null && settings.ParentOf(group)>0)settings.FollowRoute(group);
        else settings.AssignDepot(group,key??"auto");
        ClearSuggestion();Change();
    }
    private void PreferenceMenu(Stack item)
    {
        if(ImGui.BeginMenu(selected.Count>1?"所选物品优先存到":"此物品优先存到"))
        {
            ImGui.TextDisabled("长期记住 · 先保留背包常用数量");
            foreach(string key in DepositKeys())
                if(ImGui.MenuItem(DestinationLabel(key)+"###home"+key,"",selected.All(i=>settings.HomeFor(i)==key)))
                    SaveHome(selected,key);
            if(selected.Any(i=>settings.HomeFor(i)!=null) && ImGui.MenuItem("取消单品首选"))SaveHome(selected,null);
            ImGui.EndMenu();
        }
        int group=HomeGroup(item.Group);
        if(selected.Count!=1 || !settings.Classes.ContainsKey(group))return;
        if(ImGui.BeginMenu("同类优先存到 · "+settings.GroupName(group)))
        {
            ImGui.TextDisabled("更改分类首选，单品偏好优先");
            foreach(string key in DepositKeys())
                if(ImGui.MenuItem(DestinationLabel(key)+"###family"+key,"",settings.PrimaryOf(group)==key))
                    SaveGroupHome(group,key);
            if(!settings.HasOverflow(group) && settings.RouteOwner(group)==group && (settings.ParentOf(group)>0 || settings.PrimaryOf(group)!="auto") &&
               ImGui.MenuItem(settings.ParentOf(group)>0?"恢复跟随上级":"恢复自动分配"))
                SaveGroupHome(group,null);
            ImGui.EndMenu();
        }
    }

    private IMenuItem NativePreferences(uint id,bool hq,bool backpack,Func<bool> ready)=>
        new MenuItem{Name="存放偏好",IsSubmenu=true,OnClicked=click=>
        {
            if(!ready())return;
            int group=HomeGroup(settings.Classify(Info(id),hq));
            List<IMenuItem> rows=[NativeHome(id,0,ready)];
            if(settings.Classes.ContainsKey(group))rows.Add(NativeHome(id,group,ready));
            if(backpack)
            {
                bool away=settings.NoBag.Contains(id);
                rows.Add(new MenuItem{Name=away?"不放背包 · "+NoBagLabel(settings.NoBagTargets.GetValueOrDefault(id)):"不放背包",
                    IsSubmenu=true,OnClicked=sub=>{
                        if(!ready())return;
                        List<IMenuItem> targets=[new MenuItem{Name="自动分配",OnClicked=_=>{if(ready())MarkNoBag([id],true,"auto");}}];
                        foreach(string key in DepositKeys())
                            targets.Add(new MenuItem{Name=NoBagLabel(key),OnClicked=_=>{if(ready())MarkNoBag([id],true,key);}});
                        if(away)targets.Add(new MenuItem{Name="取消限制",OnClicked=_=>{if(ready())MarkNoBag([id],false);}});
                        sub.OpenSubmenu("长期首选 · 满仓自动转存",targets);
                    }});
            }
            click.OpenSubmenu("存放偏好 · 长期生效",rows);
        }};

    private IMenuItem NativeHome(uint id,int group,Func<bool> ready)
    {
        bool family=group>0;
        return new MenuItem{Name=family?"同类首选 · "+settings.GroupName(group):"单品首选",IsSubmenu=true,OnClicked=sub=>
        {
            if(!ready() || family && !settings.Classes.ContainsKey(group))return;
            void Pick(string? key)
            {
                if(!ready())return;
                if(family)SaveGroupHome(group,key);else SaveHome([id],key);
            }
            var current=family?settings.PrimaryOf(group):settings.HomeFor(id);
            List<IMenuItem> rows=[];
            foreach(string key in DepositKeys())
                rows.Add(new MenuItem{Name=DestinationLabel(key)+(key==current?" · 首选":""),OnClicked=_=>Pick(key)});
            bool child=family && settings.ParentOf(group)>0;
            if(family?!settings.HasOverflow(group) && settings.RouteOwner(group)==group && (child || current!="auto"):current!=null)
                rows.Add(new MenuItem{Name=child?"恢复跟随上级":family?"恢复自动分配":"取消单品首选",OnClicked=_=>Pick(null)});
            sub.OpenSubmenu(family?"同类首选 · 单品偏好优先":"长期首选 · 先保留常用数量",rows);
        }};
    }

    private void SavedDestinations()
    {
        ImGui.TextWrapped("这里的指定会一直生效。切换整理模式时仍然保留。");
        var homes=settings.ItemHomes.Concat(settings.NoBagTargets).OrderBy(x=>Name(x.Key)).ToArray();
        var pins=BoardData().Pinned.Where(p=>!settings.Recommended(p.Id)).ToArray();
        var excluded=settings.AvoidStores.SelectMany(p=>p.Value.Select(k=>(Group:p.Key,Key:k))).ToArray();
        if(homes.Length==0 && pins.Length==0 && excluded.Length==0)
        {
            Hint("还没有手动指定的去向。");
            if(Button("查看仓库分工和推荐"))shelfSaved=false;
            return;
        }
        ImGui.Separator();
        void Entry(uint id,int group,string target)
        {
            bool single=id!=0;
            ImGui.PushID(single?"home"+id:"class"+group);
            if(single)StockIcon(id,"home");
            ImGui.AlignTextToFramePadding();
            Text(single?Name(id):settings.GroupName(group));
            if(single)ItemGroupPopup(id,"home");
            bool multi=!single && settings.HasOverflow(group);
            string undo=single?"取消首选":multi?"管理备用仓":settings.ParentOf(group)>0?"跟随上级":"恢复自动";
            RightButtons(186*Scale,undo);
            ImGui.SetNextItemWidth(170*Scale);
            if(ImGui.BeginCombo("##home",DestinationLabel(target)))
            {
                foreach(var key in DepositKeys())
                    if(ImGui.Selectable(DestinationLabel(key)+"###"+key,key==target))
                    {if(single)SaveHome([id],key);else SaveGroupHome(group,key);}
                ImGui.EndCombo();
            }
            Same();if(Button(undo))
            {
                if(multi){OpenAdvancedRoutes();boardQuery=settings.GroupName(group);}
                else if(single)SaveHome([id],null);
                else SaveGroupHome(group,null);
            }
            ImGui.PopID();
        }
        if(homes.Length>0)ImGui.TextColored(Gold,$"单品首选   {homes.Length}");
        foreach(var (id,target) in homes)Entry(id,0,target);
        if(pins.Length>0)ImGui.TextColored(Gold,$"分类首选   {pins.Length}");
        foreach(var pin in pins)Entry(0,pin.Id,pin.Target);
        if(excluded.Length>0)ImGui.TextColored(Gold,$"不放入   {excluded.Length}");
        foreach(var (group,key) in excluded)
        {
            ImGui.PushID("avoid"+group+"-"+key);
            ImGui.AlignTextToFramePadding();Text(settings.GroupName(group)+"    不放入 "+SpaceLabel(key));
            RightButtons("允许放入");
            if(Button("允许放入"))ToggleShelfExclusion(group,key,false);
            ImGui.PopID();
        }
    }
}
