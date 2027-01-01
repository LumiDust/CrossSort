using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly SortChoice sortChoice=new();
    private QuickGoal? sortTarget
    {
        get
        {
            var goal=sortChoice.Goal(settings);
            if(settings.TransitOnly || goal?.OnlySpace==true || goal?.Returns!=null || goal==null && !sortChoice.Current(settings.QuickByDefault))return goal;
            return (goal??new()) with{Arrange=settings.ArrangeBackpack,Refill=settings.RefillBackpackKits};
        }
    }
    private QuickGoal? plannedTarget;
    private Plan? LocalFreePreview()=>deposits.Count==0 && delivered.Count==0 &&
        sortTarget is {Arrange:false} && !(sortTarget.Refill && settings.KitBatch(supplyTree,Info).Pickup!.Count>0) &&
        !requiresRead && stores.TryGetValue("bag",out var pack)?QuickStorage.LocalGoal(pack,settings,sortTarget):null;
    private bool quickMode=>!settings.TransitOnly && (sortTarget!=null || sortChoice.Current(settings.QuickByDefault));
    private string SortModeLabel=>settings.TransitOnly?"背包仅中转":sortTarget?.Label??SortChoice.Name(quickMode);
    private const string FreeHint="达到目标空格即停止存入。清单补货会预留这些空格。";
    private const string OnlySpaceHint="先在背包内合堆，再按保留规则存入所选仓库。达到目标即停，不补货、不重排。";
    private int spaceTarget;

    private bool SpaceShortcut()
    {
        Flow("腾空格");
        if(Button("腾空格",sortTarget?.OnlySpace==true))
        {
            spaceTarget=settings.SpaceTarget??settings.FreeSlotTarget;
            ImGui.OpenPopup("##spaceOnly");
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip(OnlySpaceHint);
        if(!ImGui.BeginPopup("##spaceOnly"))return false;
        try
        {
            ImGui.SetNextItemWidth(136*Scale);
            if(ImGui.InputInt("目标空格",ref spaceTarget))spaceTarget=Math.Clamp(spaceTarget,1,140);
            Hint("只存不取，保留常用、备料和启用清单。");
            if(deposits.Count!=0 || delivered.Count!=0)
                ImGui.TextColored(Amber,"请先完成或清除「本次入库」。");
            else if(Primary("预览腾空"))
            {
                ImGui.CloseCurrentPopup();
                if(settings.SpaceTarget!=spaceTarget){settings.SpaceTarget=spaceTarget;SavePreferences();}
                sortChoice.SelectGoal(QuickGoal.Space(spaceTarget));
                dirty=true;showWarnings=false;
                if(!demo)StartReview();
                return true;
            }
            if(sortTarget?.OnlySpace==true && Button("返回默认整理"))
            {
                ImGui.CloseCurrentPopup();
                sortChoice.Reset();dirty=true;showWarnings=false;
                return true;
            }
            return false;
        }
        finally{ImGui.EndPopup();}
    }
    private static string ModeHint(bool quick)=>quick
        ?"保留常用、备料和启用清单，尽量合堆入库。只按清单取回，不重排其他仓库。"
        :"按分类和保留规则跨仓存取，再整理各仓内部格位。";

    private void DefaultSortMode(bool quick,bool freeing=false)
    {
        settings.FreeByDefault=freeing;
        settings.QuickByDefault=quick;
        sortChoice.Reset();
        dirty=true;
        SavePreferences();
    }

    private void ModeOptions(bool defaults)
    {
        bool usual=settings.QuickByDefault || settings.FreeByDefault;
        bool current=defaults?usual:quickMode;
        bool targeted=defaults?settings.FreeByDefault:sortTarget?.FreeSlots>0;
        void Choose(bool quick,bool limit)
        {
            if(defaults)DefaultSortMode(quick,limit);
            else
            {
                if(limit)sortChoice.SelectGoal(new(settings.FreeSlotTarget));
                else sortChoice.Select(quick,settings.QuickByDefault);
                dirty=true;showWarnings=false;
            }
        }
        foreach(bool quick in new[]{true,false})
        {
            string label=SortChoice.Name(quick)+(!defaults && quick==usual?"    · 默认":"");
            if(ImGui.MenuItem(label,"",quick==current && (defaults || sortTarget?.OnlySpace!=true)))Choose(quick,false);
            if(ImGui.IsItemHovered())ImGui.SetTooltip(ModeHint(quick));
        }
        if(!defaults && sortTarget?.OnlySpace==true)
        {
            ImGui.Separator();
            ImGui.TextDisabled(sortTarget.Label);
            return;
        }
        if(!current)return;
        ImGui.Separator();
        if(ImGui.Checkbox("达到目标空格后停止存入",ref targeted))Choose(true,targeted);
        if(ImGui.IsItemHovered())ImGui.SetTooltip(FreeHint);
        if(targeted)
        {
            int goal=defaults?settings.FreeSlotTarget:sortTarget?.FreeSlots??settings.FreeSlotTarget;
            ImGui.SetNextItemWidth(130*Scale);
            if(ImGui.InputInt("目标空格",ref goal))
            {
                if(!defaults && settings.Trip is {Space:>0})
                {
                    sortChoice.SelectGoal(new(Math.Clamp(goal,1,140)));dirty=true;showWarnings=false;
                }
                else
                {
                    settings.FreeSlotTarget=Math.Clamp(goal,1,140);
                    Choose(true,true);SavePreferences();
                }
            }
        }
        bool arrange=settings.ArrangeBackpack,refill=settings.RefillBackpackKits;
        if(ImGui.Checkbox("同时排列背包",ref arrange)){settings.ArrangeBackpack=arrange;dirty=true;SavePreferences();}
        if(ImGui.IsItemHovered())ImGui.SetTooltip("开启时按常用前列和固定位置排好背包。关闭时保留未存入物品的原格位。");
        if(ImGui.Checkbox("从仓库补齐启用清单",ref refill)){settings.RefillBackpackKits=refill;dirty=true;SavePreferences();}
        if(ImGui.IsItemHovered())ImGui.SetTooltip("只取清单缺口。自动采集制作须在物资清单中单独发起。");
        ImGui.TextDisabled("排列与补货偏好会记住");
    }

    private void StartSortButton()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(settings.TransitOnly || quickMode!=settings.QuickByDefault?Aqua:Gold,SortModeLabel);
        if(ImGui.IsItemHovered())ImGui.SetTooltip(settings.TransitOnly?
            "仅整理勾选的仓库。要存入背包余量，请先在整理预览中勾选背包。":
            sortTarget?.OnlySpace==true?OnlySpaceHint:sortTarget?.FreeSlots>0?FreeHint:sortTarget?.Returns!=null?"只归还所选清单的余量。":ModeHint(quickMode));
        Same();
        bool start=Primary("开始整理");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("库存未读全时先读取，确认后才移动物品。");
        if(!settings.TransitOnly)
        {
            ImGui.SameLine(0,1*Scale);
            if(Primary("##sortArrow",arrow:true))ImGui.OpenPopup("##sortMode");
            if(ImGui.IsItemHovered())ImGui.SetTooltip("切换本次整理方式。默认值可在设置中修改。");
            if(ImGui.BeginPopup("##sortMode"))
            {
                ImGui.TextDisabled("本次整理方式");
                ModeOptions(false);
                ImGui.EndPopup();
            }
        }
        if(!start || Running || sortDialog || demo)return;
        StartReview();
    }

    private void StartReview()
    {
        Open();
        Navigate(0);
        view=FirstSortStore();page=0;dirty=true;
        Refresh();
        if(error!="" || character==0)return;
        if(requiresRead || MissingScope && LocalFreePreview()==null)
        {
            StartTour();
            if(!Running)return;
        }
        // Open the normal confirmation only after the matching preview was built.
        sortChoice.RequestReview();
    }
}
