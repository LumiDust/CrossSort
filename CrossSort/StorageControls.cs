using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool plannedQuick;
    private bool IsCrossMode=>section is 0 or 1 or 2 or 3 or SpacePage;
    private string DestinationLabel(int id)=>Label(settings.PrimaryOf(id))+
        (settings.Overflow.TryGetValue(settings.RouteOwner(id),out var extra)?$" +{extra.Count}":"");

    private void ToggleDestination(int group,string key)
    {
        var order=settings.Destinations(group).ToList();
        if(!order.Remove(key))order.Add(key);
        settings.SetDestinations(group,order);
        Change();
    }
    private void DestinationMenu(int group)
    {
        if(settings.ParentOf(group)!=0)
        {
            bool follow=settings.Classes[group].FollowParent;
            if(ImGui.Checkbox("跟随上级仓库",ref follow))
            {
                if(follow)settings.FollowRoute(group);else settings.DetachRoute(group);
                Change();
            }
            ImGui.Separator();
        }
        var ordered=settings.Destinations(group).ToList();
        if(settings.Classes[group].FollowParent)
        {
            ImGui.TextDisabled(ordered.Count==0?"上级自动分配":"上级 · "+string.Join(" → ",ordered.Select(Label)));
            ImGui.Separator();
            ImGui.TextDisabled("单独存到");
            foreach(var key in LookupKeys().Prepend("bag").Append("bird"))
                if(ImGui.MenuItem(Label(key)+"###only"+key))
                {settings.SetDestinations(group,[key]);Change();return;}
            return;
        }
        if(ordered.Count>1 && !ordered.Contains("bag"))
        {
            string[] labels=["按顺序","同类集中","少搬动"];
            string[] help=["按下方顺序放满再换仓","优先选择能容纳整个细分类的仓库","优先使用已存放同物品、同品质最多的仓库"];
            for(int n=0;n<labels.Length;n++)
            {
                if(n>0)Same();
                if(Button(labels[n],settings.ModeOf(group)==(RouteMode)n))
                {settings.DetachRoute(group);settings.RouteModes[group]=(RouteMode)n;Change();}
                if(ImGui.IsItemHovered())ImGui.SetTooltip(help[n]);
            }
        }
        if(ordered.Count>0)
        {
            bool reserve=settings.Classes[group].ReserveSpace;
            if(ImGui.Checkbox("优先为本组留位",ref reserve))
            {settings.Classes[group].ReserveSpace=reserve;Change();}
            if(ImGui.IsItemHovered())ImGui.SetTooltip("同一仓库内先收这组，仍遵守常用、备料和单品保护。");
        }
        ImGui.TextDisabled("满仓或未参与时顺延");
        for(int i=0;i<ordered.Count;i++)
        {
            var key=ordered[i];
            ImGui.PushID(key);
            bool removed=ImGui.SmallButton("移除");
            Same();
            bool up=i>0 && ImGui.SmallButton("上移");
            if(i>0)Same();
            Text($"{i+1}  {Label(key)}"+(SortsStore(key)?"":"（未参与）"));
            ImGui.PopID();
            if(removed || up)
            {
                if(removed)ordered.RemoveAt(i);
                else (ordered[i],ordered[i-1])=(ordered[i-1],ordered[i]);
                settings.SetDestinations(group,ordered);Change();return;
            }
        }
        ImGui.Separator();
        foreach(var key in LookupKeys().Prepend("bag").Append("bird").Except(ordered))
        {
            if(ImGui.SmallButton("+ "+Label(key)+"###add"+key))
            {ToggleDestination(group,key);return;}
        }
        if(ordered.Count>0 && ImGui.MenuItem("恢复自动分配"))Route(group,"auto");
    }

    private void LoadSpeedDefaults()
    {
        fastSort=settings.FastSort;batchWidth=settings.BatchWidth;autoRecover=settings.AutoRecover;
    }
    private void SavePreferences()
    {
        if(demo || character==0)return;
        config.Characters[character.ToString()]=settings;
        pi.SavePluginConfig(config);
        saved="设置已保存";
    }
    private void OpenDefaults()
    {
        if(Running || sortDialog || native!=null)return;
        if(demo)Reset(false);
        Open();Navigate(SettingsPage);
    }

    private static readonly string[] CraftLabels=["自动选择","仅 Artisan","仅 Vulcan"];
    private string ExecutorLabel=>CraftLabels[Enum.IsDefined(settings.CraftEngine)?(int)settings.CraftEngine:0];
    private void UpdateLinks(bool retry=false)
    {
        if(retry)
        {
            ResetBridge();
            if(vulcanEntry is {BrowserReady:false} or {Issue.Length:>0})DetachVulcan();
            if(artisanEntry is {Issue.Length:>0})DetachArtisan();
            vulcanFailed=artisanFailed=false;artisanIssue=vulcanIssue="";
        }
        else SavePreferences();
        nextNativeProbe=nextPartnerCheck=0;
        kitPreview=null;
    }
    private string LinkSummary()
    {
        var state=Partners();
        string Status(bool enabled,bool present,Version? version,Version baseline,string issue)=>
            !enabled?"已关闭":!present?"未加载":version==null?issue==""?"等待空闲或接口就绪":"未接入 · "+issue:
            $"{version} · "+(version==baseline?"已接入":"兼容接入");
        string v=Status(settings.LinkVulcan,state.Vulcan,vulcanEntry?.Assembly.GetName().Version,VulcanEntry.Supported,vulcanIssue);
        if(vulcanEntry!=null)
        {
            if(vulcanEntry.Issue!="")v="清单使用原生流程 · "+vulcanEntry.Issue;
            v+=vulcanEntry.BrowserReady?(vulcanEntry.Issue==""?" · 清单和配方页":" · 配方页已接入"):
                " · 配方页使用原生流程 "+vulcanEntry.BrowserIssue;
        }
        string a=Status(settings.LinkArtisan,state.Artisan,artisanEntry?.Assembly.GetName().Version,ArtisanEntry.Supported,artisanIssue);
        if(artisanEntry is {Issue.Length:>0})a="清单使用原生流程 · "+artisanEntry.Issue;
        string g=!settings.GatherMissing?"补采已关闭":!state.Gather?"未加载":
            !gatherApiReady?"自动补采接口未就绪":state.Gathering==true?"执行中":state.Gathering==false?"已加载 · 空闲":"状态未知";
        return $"Vulcan   {v}\nArtisan   {a}\nGatherBuddy   {g}";
    }

    private int preferenceTab;
    private long diagnosisCopiedUntil;
    private static readonly string[] PreferenceTabs=["整理","寻路与装备","制作备料","窗口与快捷操作","整理预设","高级分类","AI 建议"];
    private bool classicView,advancedRoutes;
    private bool InRoutes=>section==SettingsPage && preferenceTab==5 && advancedRoutes;
    private void OpenAdvancedRoutes()
    {
        Navigate(SettingsPage);preferenceTab=5;classicView=false;advancedRoutes=true;ChangeBoardTab(1);
    }
    private bool InClassic=>section==SettingsPage && preferenceTab==5 && classicView;

    private void PreferenceRow(string name,string detail,Action control)
    {
        ImGui.PushID(name);
        float w=ImGui.GetContentRegionAvail().X;
        var layout=WorkspaceLayout.Preference(w/Scale);
        float left=ImGui.GetCursorPosX();
        ImGui.BeginGroup();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold,name);
        ImGui.PushTextWrapPos(left+layout.Label*Scale);
        ImGui.TextDisabled(detail);
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        if(!layout.Stacked)ImGui.SameLine(left+w-layout.Control*Scale);
        ImGui.BeginGroup();
        control();
        ImGui.EndGroup();
        ImGui.Spacing();ImGui.Separator();ImGui.Spacing();
        ImGui.PopID();
    }

    private void DefaultsPage()
    {
        for(int i=0;i<PreferenceTabs.Length;i++)
        {
            if(i>0)Flow(PreferenceTabs[i]);
            if(ViewTab(PreferenceTabs[i],preferenceTab==i))
            {
                if(i!=preferenceTab){presetReview=null;presetFiles=null;LeaveAdvisorSettings();}
                preferenceTab=i;
            }
        }
        ImGui.Separator();
        ImGui.Spacing();
        void Row(string name,string detail,Action control)=>PreferenceRow(name,detail,control);
        void Toggle(string name,string detail,bool value,Action<bool> set)
        {
            Row(name,detail,()=>
            {
                if(ImGui.Checkbox(value?"已开启###enabled":"已关闭###enabled",ref value))set(value);
            });
        }
        switch(preferenceTab)
        {
            case 6:
                DrawAdvisorSettings();return;
            case 5:
                if(!stores.ContainsKey("bag")){Hint("请先登录角色。");return;}
                if(ViewTab("多级分类",!classicView && !advancedRoutes))classicView=advancedRoutes=false;
                Same();if(ViewTab("分类去向",advancedRoutes))OpenAdvancedRoutes();
                Same();if(ViewTab("传统仓库视图",classicView)){advancedRoutes=false;classicView=true;}
                Flow("返回整理预览");if(Button("返回整理预览")){Navigate(0);return;}
                if(advancedRoutes){if(boardTab==2)ChangeBoardTab(1);Board();}
                else if(classicView)ClassicBoard();else Assignments();
                return;
            case 0:
                Row("自动分配模式","默认按细分预设和现有库存安排去向。切换后保留你的单品、分类、背包保护和自定义设置。",StorageModePicker);
                Row("自定义 · 同类集中","空间不足时，是否允许为了集中同类而挪动其他物品。优先留位和明确指定的去向优先。",ExchangePreference);
                Toggle("手动存入后提示","确认后才记住去向。仅在背包和已打开仓库的数量变化一致时提示。",settings.SuggestPreferences,
                    v=>{settings.SuggestPreferences=v;ClearSuggestion();SavePreferences();});
                Row("默认整理方式",settings.FreeByDefault?FreeHint:ModeHint(settings.QuickByDefault),()=>
                {
                    ImGui.SetNextItemWidth(208*Scale);
                    if(ImGui.BeginCombo("##defaultSort",settings.FreeByDefault?$"背包整理 · 留空 {settings.FreeSlotTarget} 格":SortChoice.Name(settings.QuickByDefault)))
                    {ModeOptions(true);ImGui.EndCombo();}
                });
                Toggle("优先腾空背包和鸟包","未指定去处的物品优先存入雇员，尽量给常用物品和备料留空。",
                    settings.KeepSpace,v=>{settings.KeepSpace=v;Change();});
                Toggle("批量移动","同一批只移动互不影响的格子。拆堆、合堆和唯一物品逐步核对。",
                    settings.FastSort,v=>{settings.FastSort=v;SavePreferences();});
                if(settings.FastSort)Row("每批移动步数","可选 1 至 5 步。整批核实后再继续，遇到延迟时可减少步数。",()=>
                {
                    int count=settings.BatchWidth;
                    ImGui.SetNextItemWidth(160*Scale);
                    if(ImGui.InputInt("步",ref count)){settings.BatchWidth=Math.Clamp(count,1,5);SavePreferences();}
                });
                Toggle("中断后自动续排",$"重新读取库存并规划剩余步骤，最多 {TransferRun.RecoveryLimit} 次。手动停止后不会继续。",
                    settings.AutoRecover,v=>{settings.AutoRecover=v;SavePreferences();});
                break;
            case 4:
                DrawPresetPage();
                break;
            case 1:
                Row("自动寻路","雇员铃、修理工、理符和收藏柜共用。",GearPathSettings);
                Toggle("自动走近雇员铃","按当前地图寻找雇员铃。主动找铃或取货时在地面自动下骑，飞行中等你落地。",
                    settings.WalkToBell,v=>{settings.WalkToBell=v;SavePreferences();});
                Toggle("无铃时跨图找铃",!settings.WalkToBell || settings.GearPath==GearNavigation.Manual ||
                    settings.LeveTravel==GearTravel.Manual?"需开启自动走近，并选择自动寻路和传送方式。":
                    "仅在需要雇员时传送。优先使用当前地图的铃，跨图费用受下方上限限制。",
                    settings.TravelToBell,v=>{settings.TravelToBell=v;SavePreferences();});
                if(settings.TravelToBell)Row("找铃首选目的地",
                    "首选不可用或超预算时自动挑选直达点。自动模式兼顾落地后到铃的距离与传送费。",BellDestinationSettings);
                Row("跨地图传送","执行前核对路线和报价。",TravelSettings);
                if(settings.LeveTravel!=GearTravel.Manual)Row("每批传送费上限","设为 0 只允许免费传送。修理费单独计算。",()=>
                {
                    int limit=settings.TravelGilLimit;
                    ImGui.SetNextItemWidth(150*Scale);
                    if(ImGui.InputInt("金币",ref limit,100,1000))
                    {settings.TravelGilLimit=Math.Clamp(limit,0,99999);SavePreferences();}
                });
                Row("默认修理方式","收纳时跳过耐久不足的装备并列入待修清单。确认修理后才会消耗材料或金币。",()=>
                {
                    int choice=(int)settings.CabinetRepair;
                    ImGui.SetNextItemWidth(208*Scale);
                    if(ImGui.Combo("##repairMethod",ref choice,RepairMethods,RepairMethods.Length))
                    {settings.CabinetRepair=(RepairMethod)choice;SavePreferences();}
                });
                Row("预留理符额度","规划制作理符时保留的额度，范围 0 至 100。",()=>
                {
                    int reserve=keepAllowances;
                    ImGui.SetNextItemWidth(160*Scale);
                    if(ImGui.InputInt("点",ref reserve))
                    {settings.ReserveLeveAllowances=Math.Clamp(reserve,0,100);SavePreferences();}
                });
                break;
            case 2:
                Row("制作联动",LinkSummary(),()=>
                {
                    ImGui.BeginDisabled(Running || native!=null || production!=null || order!=null);
                    if(Button("重新检测"))UpdateLinks(true);
                    ImGui.EndDisabled();
                });
                Row("雇员库存兼容桥",BridgeSummary(),()=>
                {
                    bool auto=settings.RetainerIpcBridge;
                    if(ImGui.Checkbox("自动启用###enabled",ref auto))
                    {settings.RetainerIpcBridge=auto;ResetBridge();UpdateLinks();}
                });
                Toggle("Vulcan 开始前取料","制作清单、配方页的开始制作与简易制作。取料后交回 Vulcan，关闭后使用原生流程。",
                    settings.LinkVulcan,v=>{settings.LinkVulcan=v;UpdateLinks();});
                Toggle("Artisan 清单开始前取料","仅接入正常启动的清单。单次制作和强制开始不触发取料。",
                    settings.LinkArtisan,v=>{settings.LinkArtisan=v;UpdateLinks();});
                Toggle("优先取仓库半成品","原清单允许跳过已有半成品时，先取半成品再重算原料。关闭后仍使用背包现货。",
                    settings.PickupPrecrafts,v=>{settings.PickupPrecrafts=v;UpdateLinks();});
                Toggle("缺料时自动补采","使用 GatherBuddy。关闭时不自动补采，Vulcan 缺料会停止，Artisan 返回自身预检。手动指令不受影响。",
                    settings.GatherMissing,v=>{settings.GatherMissing=v;UpdateLinks();});
                Row("制作执行器","仅用于跨仓整理发起的联动制作。自动优先当前职业单配方 Artisan，其他交给 Vulcan。指定后不可用会停止。",()=>
                {
                    int engine=Array.IndexOf(CraftLabels,ExecutorLabel);
                    ImGui.SetNextItemWidth(180*Scale);
                    if(ImGui.Combo("##engine",ref engine,CraftLabels,CraftLabels.Length))
                    {settings.CraftEngine=(CraftExecutor)engine;UpdateLinks();}
                });
                Toggle("清单缺料时核对采购预算","Artisan 或 Vulcan 取料后仍有原料缺口时，先查看估价和缺料表。可继续原流程或停止并自行采购。",settings.ReviewProcurement,
                    v=>{settings.ReviewProcurement=v;SavePreferences();});
                Toggle("制作笔记备料","选中配方后查看材料缺口、所在仓库和补货操作。",
                    settings.ShowRecipeNote,v=>{CloseInline();settings.ShowRecipeNote=v;nextLayout=0;noteExpanded=false;Change();});
                if(settings.ShowRecipeNote)Row("备料面板位置","内嵌时悬停展开，点击固定。自由拖动时会记住位置。",()=>
                {
                    int position=(int)settings.NotebookPosition;
                    ImGui.SetNextItemWidth(208*Scale);
                    if(ImGui.Combo("##notePlacement",ref position,NotePositions,NotePositions.Length))
                    {
                        CloseInline();settings.NotebookPosition=(NotePosition)position;
                        restoreNote=true;draggingNote=false;noteExpanded=false;nextLayout=0;SaveNotePlacement();
                    }
                });
                Toggle("展开半成品配方","共用已有半成品库存，只为不足的部分计算原料。",
                    settings.ExpandRecipes,v=>{settings.ExpandRecipes=v;Change();});
                break;
            case 3:
                Row("物品库存提示","悬停物品时，在游戏原生详情中显示存放位置和数量。",()=>
                {
                    string[] labels=["自动显示","仅已持有","关闭"];
                    StockHintMode[] modes=[StockHintMode.Always,StockHintMode.Owned,StockHintMode.Off];
                    int mode=Math.Max(0,Array.IndexOf(modes,settings.StockHints));
                    ImGui.SetNextItemWidth(170*Scale);
                    if(ImGui.Combo("##stockHint",ref mode,labels,labels.Length))
                    {settings.StockHints=modes[mode];hintRefresh=0;SavePreferences();}
                });
                Toggle("登录后打开主窗口","登录当前角色时显示跨仓整理。",settings.OpenOnLogin,v=>{settings.OpenOnLogin=v;SavePreferences();});
                Toggle("雇员铃快捷操作","打开雇员名单时显示整理入口，使用同一套整理默认值。",
                    settings.BellShortcuts,v=>{settings.BellShortcuts=v;SavePreferences();});
                Row("示例库存","使用四名虚拟雇员和 140 格扩展鸟包试排，不会移动角色物品。",()=>
                {
                    if(Button(demo?"返回角色":"试用示例"))Reset(!demo);
                });
                Row("库存诊断","复制仓库读取状态和鸟包格数。不含角色名、雇员名或物品明细，不会上传。",()=>
                {
                    if(Button(Environment.TickCount64<diagnosisCopiedUntil?"已复制###stockReport":"复制诊断###stockReport"))
                    {
                        var bird=new BirdRead(birdSlotsRead,!demo && Visible("InventoryBuddy"),!demo && Ordered("bird"),UnknownSaddlePages);
                        string report=InventoryView.Diagnostics(typeof(Plugin).Assembly.GetName().Version,
                            demo,!settings.NoRetainers,Included,requiresRead,Running,bird);
                        if(recentRuns.FirstOrDefault() is {} latest)report+="\n"+latest.Title+"\n"+latest.Detail;
                        ImGui.SetClipboardText(report);
                        diagnosisCopiedUntil=Environment.TickCount64+2500;
                    }
                });
                if(recentRuns.Count>0 && ImGui.CollapsingHeader("最近整理记录"))
                {
                    ImGui.TextWrapped("仅保留本次会话最近 5 次。次数按插件发出的请求计，名单等待含其他插件轮询及稳定核对。复制诊断仅附上最近一次。");
                    foreach(var entry in recentRuns)
                    {
                        ImGui.Separator();ImGui.TextColored(entry.Completed?Aqua:Amber,entry.Title);
                        ImGui.TextWrapped(entry.Detail);
                    }
                }
                break;
        }
        ImGui.TextDisabled(demo?"示例设置不会保存":"设置按角色自动保存");
    }

    private SpaceRow[] analysis=[];
    private string spaceFilter="";
    private bool onlySaving;
    private void DrawSpacePage(List<Store> scope)
    {
        if(ViewTab("合并物品",activityPage==0 && !compareSpacePlan && !valuePage)){compareSpacePlan=valuePage=false;activityPage=0;}
        Same();if(ViewTab("整理前后对比",activityPage==0 && compareSpacePlan && !valuePage)){compareSpacePlan=true;valuePage=false;activityPage=0;}
        Same();if(ViewTab("库存估值",activityPage==0 && valuePage)){valuePage=true;activityPage=0;}
        Flow("出入库记录");if(ViewTab("出入库记录",activityPage==1))activityPage=1;
        Flow("库存建议");if(ViewTab("库存建议",activityPage==2))activityPage=2;
        if(activityPage!=0){ImGui.Separator();DrawActivity(scope);return;}
        if(valuePage){ImGui.Separator();DrawValuation(scope);return;}
        Flow(275*Scale);ImGui.TextDisabled(compareSpacePlan?("当前方案 · "+SortModeLabel):
            (settings.TransitOnly?"背包仅中转 · ":"")+"点数量指定目标，右键表头批量指定");
        ImGui.Separator();
        if(MissingScope || requiresRead || scope.Count==0){Hint("所选库存尚未读全，刷新库存后可分析。");return;}
        DrawSpaceReport(scope);
    }
}
