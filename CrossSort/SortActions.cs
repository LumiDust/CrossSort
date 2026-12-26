using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly SortChoice sortChoice=new();
    private bool quickMode=>!settings.TransitOnly && sortChoice.Current(settings.QuickByDefault);
    private string SortModeLabel=>settings.TransitOnly?"背包仅中转":SortChoice.Name(quickMode);
    private static string ModeHint(bool quick)=>quick
        ?"保留常用和备料数量，只往外存，不取回物品或重排仓库。"
        :"按分类和保留规则跨仓存取，再整理各仓内部格位。";

    private void DefaultSortMode(bool quick)
    {
        settings.QuickByDefault=quick;
        sortChoice.Reset();
        dirty=true;
        SavePreferences();
    }

    private void ModeOptions(bool defaults)
    {
        bool current=defaults?settings.QuickByDefault:quickMode;
        foreach(bool quick in new[]{true,false})
        {
            bool standard=quick==settings.QuickByDefault;
            string label=SortChoice.Name(quick)+(!defaults && standard?"    · 默认":"");
            if(ImGui.MenuItem(label,"",quick==current))
            {
                if(defaults)DefaultSortMode(quick);
                else
                {
                    sortChoice.Select(quick,settings.QuickByDefault);
                    dirty=true;showWarnings=false;
                }
            }
            if(ImGui.IsItemHovered())ImGui.SetTooltip(ModeHint(quick));
        }
    }

    private void StartSortButton()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(settings.TransitOnly || quickMode!=settings.QuickByDefault?Aqua:Gold,SortModeLabel);
        if(ImGui.IsItemHovered())ImGui.SetTooltip(settings.TransitOnly?
            "仅整理勾选的仓库。要存入背包余量，请先在整理预览中勾选背包。":ModeHint(quickMode));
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
        Open();
        Navigate(0);
        view=FirstSortStore();page=0;dirty=true;
        Refresh();
        if(error!="" || character==0)return;
        if(requiresRead || MissingScope)
        {
            StartTour();
            if(!Running)return;
        }
        // Open the normal confirmation only after the matching preview was built.
        sortChoice.RequestReview();
    }
}
