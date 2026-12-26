using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool plannedQuick;
    private bool IsCrossMode=>section is 0 or 1 or 2 or 3 or SpacePage;
    private string DestinationLabel(int id)=>Label(settings.Routes.GetValueOrDefault(id,"auto"))+
        (settings.Overflow.TryGetValue(id,out var extra)?$" +{extra.Count}":"");

    private void ToggleDestination(int group,string key)
    {
        var order=settings.Destinations(group).ToList();
        if(!order.Remove(key))order.Add(key);
        settings.SetDestinations(group,order);
        Change();
    }
    private void DestinationMenu(int group)
    {
        var ordered=settings.Destinations(group).ToList();
        if(ordered.Count>1 && !ordered.Contains("bag"))
        {
            string[] labels=["按顺序","同类集中","少搬动"];
            string[] help=["按下方顺序放满再换仓","优先选择能容纳整个细分类的仓库","优先使用已存放同物品、同品质最多的仓库"];
            for(int n=0;n<labels.Length;n++)
            {
                if(n>0)Same();
                if(Button(labels[n],settings.RouteModes.GetValueOrDefault(group)==(RouteMode)n))
                {settings.RouteModes[group]=(RouteMode)n;Change();}
                if(ImGui.IsItemHovered())ImGui.SetTooltip(help[n]);
            }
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
            Text($"{i+1}  {Label(key)}"+(Included(key)?"":"（未参与）"));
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

    private int preferenceTab;
    private static readonly string[] PreferenceTabs=["整理","寻路与装备","制作备料","窗口与快捷操作"];

    private void DefaultsPage()
    {
        for(int i=0;i<PreferenceTabs.Length;i++)
        {
            if(i>0)Flow(PreferenceTabs[i]);
            if(ViewTab(PreferenceTabs[i],preferenceTab==i))preferenceTab=i;
        }
        ImGui.Separator();
        ImGui.Spacing();
        void Row(string name,string detail,Action control)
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
        void Toggle(string name,string detail,bool value,Action<bool> set)
        {
            Row(name,detail,()=>
            {
                if(ImGui.Checkbox(value?"已开启###enabled":"已关闭###enabled",ref value))set(value);
            });
        }
        switch(preferenceTab)
        {
            case 0:
                Row("默认整理方式",ModeHint(settings.QuickByDefault),()=>
                {
                    ImGui.SetNextItemWidth(208*Scale);
                    if(ImGui.BeginCombo("##defaultSort",SortChoice.Name(settings.QuickByDefault)))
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
                Row("雇员分配预设","按当前选中顺序分配给前四名雇员。覆盖内置分类的仓库和备用去向。",()=>
                {
                    ImGui.BeginDisabled(!LookupKeys().Any(Included));
                    if(Button("套用四雇员预设…"))ImGui.OpenPopup("preset");
                    ImGui.EndDisabled();
                    if(ImGui.BeginPopup("preset"))
                    {
                        ImGui.Text("将覆盖内置分类的仓库设置");
                        ImGui.TextDisabled(string.Join("、",LookupKeys().Where(Included).Take(4).Select(Label)));
                        if(Button("取消"))ImGui.CloseCurrentPopup();
                        Same();if(Primary("确认套用")){ApplyPreset();ImGui.CloseCurrentPopup();}
                        ImGui.EndPopup();
                    }
                });
                break;
            case 1:
                Row("自动寻路","雇员铃、修理工、理符和收藏柜共用。",GearPathSettings);
                Toggle("自动走近雇员铃","只寻找当前地图已加载的铃。选择自行走近时不会自动移动。",
                    settings.WalkToBell,v=>{settings.WalkToBell=v;SavePreferences();});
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
                Toggle("登录后打开主窗口","登录当前角色时显示跨仓整理。",settings.OpenOnLogin,v=>{settings.OpenOnLogin=v;SavePreferences();});
                Toggle("雇员铃快捷操作","打开雇员名单时显示整理入口，使用同一套整理默认值。",
                    settings.BellShortcuts,v=>{settings.BellShortcuts=v;SavePreferences();});
                Row("示例库存","使用四名虚拟雇员试排，不会移动角色物品。",()=>
                {
                    if(Button(demo?"返回角色":"试用示例"))Reset(!demo);
                });
                break;
        }
        ImGui.TextDisabled(demo?"示例设置不会保存":"设置按角色自动保存");
    }

    private SpaceRow[] analysis=[];
    private string spaceFilter="";
    private bool onlySaving;
    private void DrawSpacePage(List<Store> scope)
    {
        if(ViewTab("合并物品",!compareSpacePlan))compareSpacePlan=false;
        Same();if(ViewTab("整理前后对比",compareSpacePlan))compareSpacePlan=true;
        Same();ImGui.TextDisabled(compareSpacePlan?("当前方案 · "+SortChoice.Name(quickMode)):
            "点数量指定目标，右键表头批量指定");
        ImGui.Separator();
        if(MissingScope || requiresRead || scope.Count==0){Hint("所选库存尚未读全，刷新库存后可分析。");return;}
        DrawSpaceReport(scope);
    }
}
