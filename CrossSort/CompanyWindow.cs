using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool companyWindow;
    private bool showCompanyPermissions;
    private int companyEntry;

    private void PickDeliveryItem(CompanyPermissions access)
    {
        if(!ImGui.BeginCombo("##companyBag","从主背包选择装备…"))return;
        try
        {
            HashSet<uint> seen=[];
            var sheet=data.GetExcelSheet<Item>();
            bool any=false;
            foreach(var page in Bag)
            foreach(ref readonly var slot in inventory.GetInventoryItems(page))
            {
                if(slot.IsEmpty || slot.IsHq || slot.IsCollectable)continue;
                uint id=slot.BaseItemId;
                if(!seen.Add(id) || access.DeliveryIds.Contains(id) || ReservedGear(id) ||
                   sheet.GetRowOrDefault(id) is not {} row || row.EquipSlotCategory.RowId==0 ||
                   RelicWeapons.Identify(row,row.Name.ToString())!=0)continue;
                any=true;
                if(ImGui.Selectable($"{row.Name} · {id}"))companyEntry=(int)id;
            }
            if(!any)ImGui.TextDisabled("没有新的候选装备");
        }
        finally{ImGui.EndCombo();}
    }

    private bool PickCompanyProduct(ref int product)
    {
        if(!ImGui.BeginCombo("##companyProducts","按本军团商品和单价选择…"))return false;
        try
        {
            var stock=data.GetSubrowExcelSheet<GCScripShopItem>();
            foreach(var group in data.GetExcelSheet<GCScripShopCategory>())
            {
                if(group.GrandCompany.RowId!=player.GrandCompany.RowId)continue;
                foreach(var row in stock.GetRow(group.RowId))
                {
                    if(row.Item.ValueNullable is not {} item || item.Name.IsEmpty || item.EquipSlotCategory.RowId!=0 ||
                       item.IsCollectable || row.CostGCSeals==0)continue;
                    if(ImGui.Selectable($"{item.Name} · {row.CostGCSeals} 军票 · ID {item.RowId}",product==item.RowId))
                    {
                        product=(int)item.RowId;
                        return true;
                    }
                }
            }
        }
        finally{ImGui.EndCombo();}
        return false;
    }

    private void DrawCompanyWindow()
    {
        if(!companyWindow)return;
        ImGui.SetNextWindowSize(new(540*Scale,590*Scale),ImGuiCond.FirstUseEver);
        bool show=ImGui.Begin("副本维护授权###CrossSortDuty",ref companyWindow);
        try
        {
            if(!show)return;
            if(!IpcReady){ImGui.TextUnformatted("请先登录角色并退出演示模式。");return;}
            ImGui.TextUnformatted($"当前角色 · {objects.LocalPlayer?.Name.TextValue}");
            ImGui.TextWrapped("仅允许其他插件通过 IPC 发起已勾选的操作。开箱、分解、交装和消费无法撤销。整理预设不会修改授权。");
            if(companyNotice!="")ImGui.TextWrapped(companyNotice);
            if(loopTask!=null)
            {
                if(ImGui.Button("停止副本维护"))EndLoopTask("手动停止。");
                return;
            }
            if(companyTask!=null)
            {
                if(ImGui.Button("停止副本维护"))EndCompanyTask("手动停止。");
                return;
            }
            var access=CompanyAccess??new();
            access.DeliveryIds??=[];
            access.Maintenance??=new();
            if(Button("物品维护",!showCompanyPermissions))showCompanyPermissions=false;
            Same();
            if(Button("军团交纳与兑换",showCompanyPermissions))showCompanyPermissions=true;
            if(!showCompanyPermissions)
            {
                if(DrawLoopAccess(access.Maintenance))SaveCompanyAccess(access);
                return;
            }
            bool changed=false;
            ImGui.Separator();
            bool turn=access.AllowDelivery;
            if(ImGui.Checkbox("允许交纳下列装备",ref turn)){access.AllowDelivery=turn;changed=true;}
            ImGui.TextWrapped("仅处理主背包中唯一、未改造且精炼度为零的普通品质装备。跳过套装、兵装库、已识别的古武及整理规则保留品。请先将游戏筹备列表设置为「隐去兵装库中的物品」。");
            PickDeliveryItem(access);
            ImGui.SetNextItemWidth(110*Scale);
            if(ImGui.InputInt("装备 ID",ref companyEntry,0))companyEntry=Math.Clamp(companyEntry,0,999999);
            if(companyEntry>0 && data.GetExcelSheet<Item>().GetRowOrDefault((uint)companyEntry) is {} row &&
               row.EquipSlotCategory.RowId!=0 && RelicWeapons.Identify(row,row.Name.ToString())==0)
            {
                ImGui.SameLine();
                if(ImGui.Button("添加 "+row.Name.ToString()) && access.DeliveryIds.Add(row.RowId))
                {access.AllowDelivery=false;changed=true;}
            }
            foreach(var id in access.DeliveryIds)
            {
                if(ImGui.SmallButton($"移除##company{id}"))
                {
                    access.DeliveryIds.Remove(id);
                    if(access.DeliveryIds.Count==0)access.AllowDelivery=false;
                    changed=true;
                    break;
                }
                ImGui.SameLine();
                ImGui.TextUnformatted($"{Name(id)} · {id}");
            }
            ImGui.Separator();
            bool spend=access.AllowPurchase;
            if(ImGui.Checkbox("允许用军票兑换指定物品",ref spend)){access.AllowPurchase=spend;changed=true;}
            ImGui.TextWrapped("支持普通背包物品和探险币。物品必须与 AE 一致。两边取较高的保留值和较低的单笔上限。修改商品或限额后需要重新勾选。");
            int product=(int)access.Product,reserve=access.Reserve,limit=access.Limit;
            bool edited=PickCompanyProduct(ref product);
            ImGui.SetNextItemWidth(110*Scale);
            edited|=ImGui.InputInt("物品 ID",ref product,0);
            ImGui.SameLine();
            if(ImGui.SmallButton("填入探险币")){product=21072;edited=true;}
            if(product>0)ImGui.TextUnformatted(Name((uint)product));
            ImGui.SetNextItemWidth(110*Scale);
            edited|=ImGui.InputInt("保留军票",ref reserve,0);
            ImGui.SetNextItemWidth(110*Scale);
            edited|=ImGui.InputInt("每笔最多（1–99）",ref limit,0);
            if(edited)
            {
                access.Product=(uint)Math.Clamp(product,0,999999);
                access.Reserve=Math.Clamp(reserve,0,99999);
                access.Limit=Math.Clamp(limit,1,99);
                access.AllowPurchase=false;
                changed=true;
            }
            if(changed)SaveCompanyAccess(access);
        }
        finally{ImGui.End();}
    }

    private void SaveCompanyAccess(CompanyPermissions access)
    {
        config.CompanyAccess[character]=access;
        pi.SavePluginConfig(config);
        companyNotice="当前角色的授权已保存。";
    }
}
