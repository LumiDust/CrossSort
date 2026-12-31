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
    private sealed record DutyRole(string Name,uint[] Items);
    private readonly Dictionary<uint,DutyRole[]> dutyRoles=[];

    private DutySetSearch BuildDutySearch()
    {
        var sheet=data.GetExcelSheet<Item>();
        var sets=DutyGearCatalog.Items.Keys.Select(GetDutySet).OfType<DutySet>()
            .OrderByDescending(d=>d.Level).ThenByDescending(d=>d.Id).ToArray();
        return new(sets,id=>sheet.GetRow(id).Name.ToString());
    }

    // 采用物品表自身的可装备职业分组，保留剑盾、首饰等独立部件。
    private DutyRole[] DutyRoles(DutySet duty)
    {
        if(dutyRoles.TryGetValue(duty.Id,out var groups))return groups;
        var sheet=data.GetExcelSheet<Item>();
        return dutyRoles[duty.Id]=duty.Items.Select(sheet.GetRow).GroupBy(i=>i.ClassJobCategory.RowId)
            .Select(g=>new DutyRole(g.First().ClassJobCategory.ValueNullable?.Name.ToString()??"其他",
                g.OrderBy(i=>i.EquipSlotCategory.RowId).ThenBy(i=>i.RowId).Select(i=>i.RowId).ToArray())).ToArray();
    }

    private void DrawDutyGallery(CollectionIndex index)
    {
        if(!demo && collectionBook==null)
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
        Hint($"已收集  {row.Progress.Collected} / {row.Progress.Total}   ·   缺少 {row.Progress.Total-row.Progress.Collected} 件");
        for(int i=0;i<DutyGearFilters.Length;i++)
        {
            string label=DutyGearFilters[i];
            if(i!=0)Flow(label);
            if(ViewTab(label,dutyGearFilter==i)){dutyGearFilter=i;galleryId=0;}
        }
        bool any=false;
        foreach(var group in DutyRoles(row.Duty))
        {
            bool heading=false;
            foreach(uint id in group.Items)
            {
                bool found=seen(id);
                if(!row.Visible(id,dutyGearFilter,found))continue;
                if(!heading)
                {
                    heading=any=true;
                    ImGui.Separator();
                    string name=$"{group.Items.Count(seen)}/{group.Items.Length}   {group.Name}";
                    ImGui.TextColored(Gold,FitDepotLabel(name,ImGui.GetContentRegionAvail().X));
                    if(ImGui.IsItemHovered())ImGui.SetTooltip(group.Name);
                }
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
}
