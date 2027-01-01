using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private static readonly string[] DutyTypes=["全部类型","迷宫挑战","讨伐歼灭战","大型任务"];
    private static readonly uint[] DutyTypeIds=[0,2,4,5];
    private static readonly string[] DutyFilters=["全部副本","尚未集齐","已集齐","收集中"];
    private static readonly string[] DutyGearFilters=["全部","待收集","已收集"];
    private int dutyCategory,dutyGearFilter;
    private uint dutyFocus;
    private DutySetSearch? dutySearch;
    private DutySetRow[]? dutyRows;
    private (CollectionIndex Index,int Count,string Text,int Filter,int Type) dutyQuery;

    private DutySetSearch BuildDutySearch()
    {
        var sheet=data.GetExcelSheet<Item>();
        var sets=DutyGearCatalog.Items.Keys.Select(GetDutySet).OfType<DutySet>()
            .OrderByDescending(d=>d.Level).ThenByDescending(d=>d.Id).ToArray();
        return new(sets,id=>sheet.GetRow(id).Name.ToString());
    }

    private void DrawDutyGallery(CollectionIndex index)
    {
        if(!demo && (!GalleryReady || collectionBook==null || collectionBook.Owner!=character))
        {
            ImGui.TextDisabled("当前角色的收藏记录不可用。");
            return;
        }
        bool Seen(uint id)=>demo?index.State(id)!=ExhibitState.Unknown:collectionBook!.Has(id);
        dutySearch??=BuildDutySearch();
        GallerySearchBox(228,"副本、装备名或拼音");
        Flow(137*Scale);ImGui.SetNextItemWidth(137*Scale);
        if(ImGui.BeginCombo("##dutyType",DutyTypes[dutyCategory]))
        {
            for(int i=0;i<DutyTypes.Length;i++)
                if(ImGui.Selectable(DutyTypes[i],i==dutyCategory))
                {dutyCategory=i;resetGalleryScroll=true;galleryId=0;}
            ImGui.EndCombo();
        }
        GalleryFilter(DutyFilters);
        var query=(index,collectionBook?.Count??0,gallerySearch,galleryFilter,dutyCategory);
        if(dutyRows==null || dutyQuery!=query)
        {
            dutyRows=dutySearch.Find(gallerySearch,galleryFilter,DutyTypeIds[dutyCategory],Seen);
            if(dutyRows==null){Hint("正在准备拼音搜索…");return;}
            if(dutyQuery.Text!=gallerySearch)lastGalleryDetail=0;
            dutyQuery=query;
        }
        if(dutyRows.Length==0){ImGui.TextDisabled("没有匹配的副本套装。");return;}
        Flow(162*Scale);Hint($"集齐  {dutyRows.Count(r=>r.Progress.Complete)} / {dutyRows.Length}  个副本");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("按当前角色的收藏记录累计。已分解或交纳的装备仍计入，未记录不代表从未获得。");
        GalleryCoverage();
        var active=Array.Find(dutyRows,d=>d.Duty.Id==dutyFocus)??dutyRows[0];
        var panes=Panes(270,520,365,0.38f);
        if(Panel("##dutySets",panes.Width,panes.Height))
        {
            if(resetGalleryScroll){ImGui.SetScrollY(0);resetGalleryScroll=false;}
            var clipper=ImGui.ImGuiListClipper();
            try
            {
                clipper.Begin(dutyRows.Length,ImGui.GetFrameHeightWithSpacing());
                while(clipper.Step())
                    for(int i=clipper.DisplayStart;i<clipper.DisplayEnd;i++)
                    {
                        var entry=dutyRows[i];
                        if(DutyRow(entry,entry==active))active=entry;
                    }
            }
            finally{clipper.Destroy();}
        }
        EndPanel();if(!panes.Stacked)Same();
        dutyFocus=active.Duty.Id;
        if(Panel("##dutyGear",0,panes.Detail))
        {
            if(lastGalleryDetail!=dutyFocus)
            {
                lastGalleryDetail=dutyFocus;
                galleryId=0;ImGui.SetScrollY(0);
            }
            DrawDutyGear(index,active,Seen);
        }
        EndPanel();
    }

    private bool DutyRow(DutySetRow row,bool selected)
    {
        var duty=row.Duty;
        string badge=$"{row.Progress.Collected}/{row.Progress.Total}";
        string title=$"Lv.{duty.Level}  {duty.Name}";
        float width=ImGui.GetContentRegionAvail().X;
        float label=width-ImGui.CalcTextSize(badge).X-6*Scale;
        var start=ImGui.GetCursorScreenPos();
        bool clicked=ImGui.Selectable(FitDepotLabel(title,label-10*Scale)+"###duty"+duty.Id,selected,
            ImGuiSelectableFlags.None,new Vector2(0,ImGui.GetFrameHeight()));
        if(ImGui.IsItemHovered())ImGui.SetTooltip($"{title}   {badge}");
        var ink=row.Progress.Complete?Aqua:row.Progress.Collected!=0?Gold:Rgb(colors.Muted);
        ImGui.GetWindowDrawList().AddText(start+new Vector2(label,0),ImGui.GetColorU32(ink),badge);
        return clicked;
    }

    private void DrawDutyGear(CollectionIndex index,DutySetRow row,Func<uint,bool> seen)
    {
        ImGui.TextColored(Gold,FitDepotLabel(row.Duty.Name,ImGui.GetContentRegionAvail().X));
        if(ImGui.IsItemHovered())ImGui.SetTooltip(row.Duty.Name);
        var details=DetailsFor(row.Duty);
        var selection=DrawDutySelection(row.Duty.Id,details.Roles,seen);
        var progress=selection.Progress(details.Gear,seen);
        if(progress.Total==0)ImGui.TextColored(Amber,"目标与当前目录不符，请重新选择。");
        else Hint($"已收集  {progress.Collected} / {progress.Total}   ·   缺少 {progress.Total-progress.Collected} 件");
        for(int i=0;i<DutyGearFilters.Length;i++)
        {
            string label=DutyGearFilters[i];
            if(i!=0)Flow(label);
            if(ViewTab(label,dutyGearFilter==i)){dutyGearFilter=i;galleryId=0;}
        }
        bool any=false;
        foreach(var group in details.Roles)
        {
            bool heading=false;
            foreach(uint id in group.Items)
            {
                if(!selection.Includes(id,group.Id))continue;
                bool found=seen(id);
                if(!row.Visible(id,dutyGearFilter,found))continue;
                if(!heading)
                {
                    heading=any=true;
                    ImGui.Separator();
                    var items=selection.OnlyPicked?group.Items.Where(selection.Picks.Contains).ToArray():group.Items;
                    string name=$"{items.Count(seen)}/{items.Length}   {group.Name}";
                    ImGui.TextColored(Gold,FitDepotLabel(name,ImGui.GetContentRegionAvail().X));
                    if(ImGui.IsItemHovered())ImGui.SetTooltip(group.Name);
                }
                bool pick=selection.Picks.Contains(id);
                if(ImGui.Checkbox($"##dutyPick{id}",ref pick))
                {
                    selection.Pick(id,pick);
                    SaveDutySelection(row.Duty.Id,selection);
                }
                if(ImGui.IsItemHovered())ImGui.SetTooltip(pick?"从本副本自选中移除":"加入本副本自选");
                Same();
                ExhibitRow(id,"",found?"已收集":"待收集",found,true);
                if(galleryId!=id)continue;
                ImGui.PushID((int)id);
                DrawExhibit(index,id);
                ImGui.PopID();
                if(section!=GalleryPage || galleryTab!=DutyGalleryPage)return;
            }
        }
        if(!any)ImGui.TextDisabled("当前筛选下没有装备。");
    }

    private DutySelection DrawDutySelection(uint duty,DutyRole[] roles,Func<uint,bool> seen)
    {
        settings.DutySelections??=[];
        var target=settings.DutySelections.GetValueOrDefault(duty)??new DutySelection();
        target.Picks??=[];
        var role=Array.Find(roles,g=>g.Id==target.Group);
        var label=target.OnlyPicked?"自选装备":target.Group==0?"全部职业组":role?.Name??"未知职业组";
        ImGui.SetNextItemWidth(MathF.Min(216*Scale,ImGui.GetContentRegionAvail().X));
        if(ImGui.BeginCombo("##dutyRole",label))
        {
            void Select(uint id,string title)
            {
                if(!ImGui.Selectable($"{title}###dutyGroup{id}",!target.OnlyPicked && target.Group==id))return;
                target.Group=id;
                target.OnlyPicked=false;
                SaveDutySelection(duty,target);
            }
            Select(0,"全部职业组");
            foreach(var group in roles)
                if(group.Id!=0)Select(group.Id,$"{group.Name}    {group.Items.Count(seen)} / {group.Items.Length}");
            ImGui.EndCombo();
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip(label);
        string picks=target.Picks.Count==0?"自选 0":$"自选 {target.Picks.Count(seen)} / {target.Picks.Count}";
        Flow(picks);
        ImGui.BeginDisabled(target.Picks.Count==0);
        if(ViewTab(picks,target.OnlyPicked))
        {
            target.OnlyPicked=!target.OnlyPicked;
            SaveDutySelection(duty,target);
        }
        ImGui.EndDisabled();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))ImGui.SetTooltip("勾选装备后，点击这里仅查看自选进度。");
        if(target.Picks.Count!=0)
        {
            Flow("清空自选");
            if(Button("清空自选"))
            {
                target.Picks.Clear();
                target.OnlyPicked=false;
                SaveDutySelection(duty,target);
            }
        }
        return target;
    }

    private void SaveDutySelection(uint duty,DutySelection target)
    {
        if(!demo && !GalleryReady)return;
        if(target.Group==0 && target.Picks.Count==0)settings.DutySelections.Remove(duty);
        else settings.DutySelections[duty]=target;
        galleryId=0;
        SavePreferences();
    }
}
