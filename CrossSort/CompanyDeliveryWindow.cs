using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool DrawDeliverySettings(CompanyPermissions access)
    {
        ImGui.TextWrapped("仅兼容旧版副本接口。新版交装黑名单由发起操作的插件管理。");
        if(!ImGui.CollapsingHeader("旧版交装设置"))return false;
        ImGui.TextColored(Gold,"交纳限制");
        int limit=access.DeliveryLimit,min=access.DeliveryMinLevel,max=access.DeliveryMaxLevel;
        bool changed=DutyNumber("每次最多交纳（1–140 件）",ref limit,1,140);
        ImGui.SameLine();
        if(ImGui.SmallButton("仅 1 件")){limit=1;changed=true;}
        changed|=DutyLevels(ref min,ref max);
        if(changed)
        {
            access.DeliveryLimit=limit;
            access.DeliveryMinLevel=min;
            access.DeliveryMaxLevel=max;
        }
        ImGui.TextWrapped("达到件数上限或副本插件指定的背包空格数就停止。品级含上下限。交纳无法撤销。");

        ImGui.Separator();
        ImGui.TextColored(Gold,"交装白名单");
        ImGui.TextWrapped("只交主背包内的白名单装备。排除清单优先，即使物品还在白名单内也会跳过。");
        if(access.DeliveryExcluded==null)
        {
            ImGui.TextColored(Amber,"排除清单无效，已阻止交装。");
            if(!ImGui.Button("清空白名单并重建排除清单"))return changed;
            access.DeliveryIds.Clear();
            access.DeliveryExcluded=[];
            return true;
        }
        ImGui.SetNextItemWidth(260*Scale);
        PickDeliveryItem(access.DeliveryIds,ref companyEntry,true);
        int choice=DrawCompanySearch(legacyDeliverySearch,null,companyEntry);
        if(choice>0)companyEntry=choice;
        var items=data.GetExcelSheet<Item>();
        if(companyEntry>0)
        {
            if(items.GetRowOrDefault((uint)companyEntry) is {} row && row.EquipSlotCategory.RowId!=0 &&
               !row.Name.IsEmpty && RelicWeapons.Identify(row,row.Name.ToString())==0)
            {
                ImGui.TextUnformatted($"{row.Name} · 品级 {row.LevelItem.RowId}");
                ImGui.SameLine();
                if(!access.DeliveryIds.Contains(row.RowId))
                {
                    if(ImGui.SmallButton("加入白名单"))changed|=access.DeliveryIds.Add(row.RowId);
                    ImGui.SameLine();
                }
                if(!access.DeliveryExcluded.Contains(row.RowId) && ImGui.SmallButton("加入排除清单"))
                    changed|=access.DeliveryExcluded.Add(row.RowId);
            }
            else ImGui.TextDisabled("该装备不可交纳，请选择普通装备。");
        }
        if(access.DeliveryIds.Count==0)ImGui.TextDisabled("白名单为空，不会交装。");
        else
        {
            foreach(var id in access.DeliveryIds.Order())
            {
                if(ImGui.SmallButton($"移除##delivery{id}"))
                {
                    access.DeliveryIds.Remove(id);
                    changed=true;
                    break;
                }
                ImGui.SameLine();
                bool excluded=access.DeliveryExcluded.Contains(id);
                if(!excluded)
                {
                    if(ImGui.SmallButton($"排除##skip{id}"))changed|=access.DeliveryExcluded.Add(id);
                    ImGui.SameLine();
                }
                var level=items.GetRowOrDefault(id)?.LevelItem.RowId??0;
                var reason=access.DeliveryExcluded.Contains(id)?"已排除":!access.DeliveryTarget(id,level)?"品级不符":
                    ReservedGear(id)?"整理规则保护":"";
                ImGui.TextColored(reason==""?Aqua:Amber,$"{Name(id)} · 品级 {level}  {reason}");
            }
        }

        ImGui.Separator();
        ImGui.TextColored(Gold,$"排除清单  ·  {access.DeliveryExcluded.Count} 件");
        foreach(var id in access.DeliveryExcluded.Order())
        {
            if(ImGui.SmallButton($"取消排除##restore{id}"))
            {
                access.DeliveryExcluded.Remove(id);
                changed=true;
                break;
            }
            ImGui.SameLine();
            ImGui.TextUnformatted(Name(id));
        }
        ImGui.Separator();
        ImGui.TextColored(Gold,"始终保护");
        ImGui.TextWrapped("跳过兵装库、穿戴中、套装引用、背包重复、优质、已改造、已有精炼度、已识别的古武和整理规则保留品。执行时逐件核对实物和军票剩余容量。");
        ImGui.TextWrapped("请将游戏稀有品筹备列表设为「隐去兵装库中的物品」。");
        return changed;
    }
}
