using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private const int SpacePage=7,GearPage=8,LevePage=9,CabinetPage=10,SettingsPage=11,ArmoryPage=12,GalleryPage=13,CompanyPage=14;
    private bool EquipmentPage=>section is GearPage or LevePage or CabinetPage;
    private bool ReviewingGear=>repairReview!=null || gearPending!=null || cabinetReview!=null || levePreview!=null;
    private bool showWarnings;

    private void Navigate(int id,uint item=0)
    {
        if(Running || sortDialog)return;
        if(section!=id){ClearDepotSelection();specialDraft=null;routeTrial=null;kitCopy=null;kitPreview=null;tripEditor=null;ResetArmory();}
        if(section==GalleryPage && id!=section){ResetDresserReview();ResetExchangeView();}
        if(section==CompanyPage && id!=section)StopManualCompany();
        if(section==SettingsPage && id!=section){presetReview=null;presetFiles=null;LeaveAdvisorSettings();}
        if(id!=section && bellSession.Searching)StopBell();
        if(id!=CabinetPage && repairUntil!=0){repairUntil=0;repairNotice="已取消打开修理。";}
        showWarnings=false;
        if(EquipmentPage || id is GearPage or LevePage or CabinetPage)
        {
            // Never carry a reviewed request or a checked confirmation to another task.
            gearPending=inspectedGear=null;levePreview=null;leveConsent=false;leveProblem="";
            cabinetSources.Clear();repairReview=null;repairConsent=false;
            cabinetReview=null;cabinetConsent=false;cabinetProblem="";
            singleTrip=null;singleInn=null;travelPick=null;singleTravelConsent=false;
            gearSelected=item;gearPageFocus=item!=0;gearSearch="";
            showUnmatched=id==GearPage && item!=0;
        }
        section=id;
        if(id==0 && settings.TransitOnly && !SortsStore(view))
        {
            view=FirstSortStore();page=0;focusSlot=-1;focus=dragging=0;
            selected.Clear();bagSelection.Clear();
        }
        if(id==2)OpenFavorites();
        if(id==3)largePreview=false;
        if(id==4)
        {
            view="bag";page=0;focusSlot=-1;focus=dragging=0;
            selected.Clear();bagSelection.Clear();
        }
    }

    private void Navigation()
    {
        float height=ImGui.GetContentRegionAvail().Y;
        float row=WorkspaceLayout.NavigationRow(height/Scale)*Scale;
        int target=-1;
        void Group(string title)
        {
            var pos=ImGui.GetCursorScreenPos();
            float end=pos.X+ImGui.GetContentRegionAvail().X;
            ImGui.TextDisabled(title);
            float y=pos.Y+ImGui.GetTextLineHeight()/2;
            ImGui.GetWindowDrawList().AddLine(new(ImGui.GetItemRectMax().X+9*Scale,y),new(end-4*Scale,y),
                ImGui.GetColorU32(Rgb(colors.Edge)));
        }
        void Link(int id,string title,int badge=0)
        {
            bool current=section==id || id==0 && (BagOnlyPreview || RetainerOnlyPreview || section==1 && boardTab==2) ||
                id==1 && section is 2 or 3;
            if(id==1 && boardTab==2 && section==1)current=false;
            float width=ImGui.GetContentRegionAvail().X;
            var pos=ImGui.GetCursorScreenPos();
            if(ImGui.InvisibleButton("##route"+id,new Vector2(width,row)) && (!current || ReviewingGear || id==0 && section!=0 || id==1 && section!=1))target=id;
            var draw=ImGui.GetWindowDrawList();
            if(current || ImGui.IsItemHovered())
                draw.AddRectFilled(pos,pos+new Vector2(width,row),ImGui.GetColorU32(Rgb(current?colors.Panel:colors.Field)),5*Scale);
            if(current)
                draw.AddRectFilled(pos+new Vector2(0,4*Scale),pos+new Vector2(3*Scale,row-4*Scale),ImGui.GetColorU32(Aqua),2*Scale);
            float y=pos.Y+(row-ImGui.GetTextLineHeight())/2;
            NavGlyph(id,pos+new Vector2(10*Scale,(row-18*Scale)/2),ImGui.GetColorU32(current?Aqua:Rgb(colors.Muted)));
            float x=pos.X+34*Scale;
            draw.AddText(new(x,y),ImGui.GetColorU32(current?Aqua:Rgb(colors.Ink)),title);
            if(badge>0)
            {
                string n=badge>99?"99+":badge.ToString();
                float at=pos.X+width-7*Scale-ImGui.CalcTextSize(n).X;
                if(at>x+ImGui.CalcTextSize(title).X+4*Scale)
                    draw.AddText(new(at,y),ImGui.GetColorU32(Aqua),n);
                else if(ImGui.IsItemHovered())ImGui.SetTooltip(title+"    "+badge);
            }
        }
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing,new Vector2(0,3)*Scale);
        Group("仓储");
        Link(0,"整理预览");Link(1,"存放偏好");Link(SpacePage,"空间分析");Link(6,"查找与备料");
        ImGui.Dummy(new Vector2(0,6*Scale));
        Group("装备");
        Link(GalleryPage,"收藏图鉴");Link(ArmoryPage,"兵装库");
        Link(GearPage,"装备用途");Link(LevePage,"制作理符",leveChoices.Count);Link(CabinetPage,"收藏柜",cabinetChoices.Count);
        Link(CompanyPage,"军团事务");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("军团交装与兑换");
        ImGui.SetCursorPosY(ImGui.GetCursorPosY()+Math.Max(0,ImGui.GetContentRegionAvail().Y-row-9*Scale));
        ImGui.Separator();
        Link(SettingsPage,"设置");
        ImGui.PopStyleVar();
        if(target==1){ChangeBoardTab(0);shelfSaved=false;}
        if(target>=0)Navigate(target);
    }

    // SameLine only when the next control (or a related pair) will fit.
    // Measure in actual font pixels so scaling and translated labels can wrap.
    private void Flow(float pixels)
    {
        float remaining=ImGui.GetCursorScreenPos().X+ImGui.GetContentRegionAvail().X-ImGui.GetItemRectMax().X;
        if(WorkspaceLayout.Fits(remaining,pixels,ImGui.GetStyle().ItemSpacing.X))Same();
    }
    private void Flow(string label)=>Flow(ImGui.CalcTextSize(label).X+2*ImGui.GetStyle().FramePadding.X);

    private (bool Stacked,float Width,float Height,float Detail) Panes(float min,float max,float detail,float fraction)
    {
        var room=ImGui.GetContentRegionAvail()/Scale;
        var p=WorkspaceLayout.Split(room.X,room.Y-2,min,max,detail,fraction);
        return (p.Stacked,p.Width*Scale,p.Height*Scale,p.Detail*Scale);
    }

    private void RightButtons(params string[] labels)=>RightButtons(0,labels);
    private void RightButtons(float extra,params string[] labels)
    {
        float width=extra+labels.Sum(s=>ImGui.CalcTextSize(s).X+2*ImGui.GetStyle().FramePadding.X)
            +(labels.Length-1)*ImGui.GetStyle().ItemSpacing.X+3*Scale;
        float edge=ImGui.GetCursorPosX()+ImGui.GetContentRegionAvail().X;
        Same();
        if(ImGui.GetCursorPosX()+width>edge)ImGui.NewLine();
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(),edge-width));
    }

    private bool PreviewModes()
    {
        if(BagOnlyPreview || RetainerOnlyPreview)
        {
            if(Button("返回跨仓预览")){Navigate(0);return true;}
            Same();ImGui.TextColored(Gold,BagOnlyPreview?"仅排背包":"仅排 "+Label(view));
        }
        else
        {
            if(quickMode)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(Gold,sortTarget?.Label??"背包整理");
                if(ImGui.IsItemHovered())ImGui.SetTooltip(sortTarget?.OnlySpace==true?OnlySpaceHint:ModeHint(true));
            }
            else StorageModePicker();
            var keys=LookupKeys().ToArray();
            if(keys.Length>0)
            {
                bool all=keys.All(Included);
                Flow("不选雇员");
                if(Button(all?"不选雇员":"全选雇员"))
                {
                    settings.NoRetainers=all;
                    if(!all)settings.Exclude.RemoveWhere(k=>k!="bird");
                    Change();return true;
                }
            }
            if(section==0 && !settings.TransitOnly && SpaceShortcut())return true;
            Flow("仅排背包");
            if(Button("仅排背包")){Navigate(4);return true;}
            if(demo && !settings.TransitOnly)
            {
                Flow(145*Scale);ImGui.SetNextItemWidth(145*Scale);
                if(ImGui.BeginCombo("##demoMode",SortChoice.Name(quickMode)))
                {ModeOptions(false);ImGui.EndCombo();}
            }
        }
        if(section==0)
        {
            Flow("整理建议");
            if(Button("整理建议")){ChangeBoardTab(2);Navigate(1);return true;}
        }
        if(plan.Warnings.Count>0)
        {
            string label=$"整理提示  {plan.Warnings.Count}";
            RightButtons(label);
            if(Button(label,showWarnings))showWarnings=!showWarnings;
        }
        else showWarnings=false;
        if(section==0 && AdviceBar())return true;
        return false;
    }
}
