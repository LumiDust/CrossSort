using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool companyWindow;
    private DutySettingsTab? requestedDutyTab;
    private int companyEntry;

    private void PickDeliveryItem(HashSet<uint> listed,ref int entry,bool skipReserved)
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
                if(!seen.Add(id) || listed.Contains(id) || skipReserved && ReservedGear(id) ||
                   sheet.GetRowOrDefault(id) is not {} row || row.EquipSlotCategory.RowId==0 ||
                   RelicWeapons.Identify(row,row.Name.ToString())!=0)continue;
                any=true;
                if(ImGui.Selectable($"{row.Name} · 品级 {row.LevelItem.RowId}##bag{id}"))entry=(int)id;
            }
            if(!any)ImGui.TextDisabled("没有新的候选装备");
        }
        finally{ImGui.EndCombo();}
    }

    private void DrawCompanyWindow()
    {
        if(!companyWindow)return;
        if(requestedDutyTab!=null && (!IpcReady || companyTask!=null || loopTask!=null))requestedDutyTab=null;
        if(requestedDutyTab!=null)
        {
            ImGui.SetNextWindowCollapsed(false,ImGuiCond.Always);
            ImGui.SetNextWindowFocus();
        }
        ImGui.SetNextWindowSize(new(620*Scale,600*Scale),ImGuiCond.FirstUseEver);
        bool show=ImGui.Begin("副本维护设置###CrossSortDuty",ref companyWindow);
        try
        {
            if(!show)return;
            if(!IpcReady){ImGui.TextUnformatted("请先登录角色并退出演示模式。");return;}
            ImGui.TextColored(Gold,$"{objects.LocalPlayer?.Name.TextValue}  ·  副本维护");
            if(ImGui.SmallButton("打开军团交装与兑换"))
            {
                Open();
                Navigate(CompanyPage);
                if(section==CompanyPage)companyWindow=false;
                return;
            }
            ImGui.TextWrapped("在副本插件中选择动作和时机。这里按角色自动保存，修改设置不会启动任务。");
            if(companyNotice!="")ImGui.TextWrapped(companyNotice);
            if(loopTask!=null)
            {
                if(ImGui.Button("停止副本维护"))EndLoopTask("手动停止。");
                return;
            }
            if(companyTask!=null)
            {
                if(companyTask.IsGeneral)
                    ImGui.TextDisabled(companyTask.Id==manualCompanyId
                        ?"请在「军团事务」页停止手动操作。":"请在发起军团任务的插件中停止。");
                else if(ImGui.Button("停止副本维护"))EndCompanyTask("手动停止。");
                return;
            }
            var access=CompanyAccess??new();
            access.DeliveryIds??=[];
            access.Maintenance??=new();
            if(!ImGui.BeginTabBar("##dutyTabs"))return;
            try
            {
                Tab(DutySettingsTab.Coffer,"开箱",()=>DrawLoopItemAccess(access.Maintenance,true));
                Tab(DutySettingsTab.Desynth,"分解",()=>DrawLoopItemAccess(access.Maintenance,false));
                Tab(DutySettingsTab.Materia,"精炼",()=>DrawMateriaSettings(access.Maintenance));
                Tab(DutySettingsTab.Restock,"雇员补货",()=>DrawRestockSettings(access.Maintenance));
                Tab(DutySettingsTab.Delivery,"旧版交装",()=>DrawDeliverySettings(access));
                Tab(DutySettingsTab.Exchange,"旧版兑换",()=>DrawExchangeSettings(access));
            }
            finally{ImGui.EndTabBar();}

            void Tab(DutySettingsTab page,string label,Func<bool> draw)
            {
                bool select=requestedDutyTab==page;
                if(!ImGui.BeginTabItem(label,select?ImGuiTabItemFlags.SetSelected:ImGuiTabItemFlags.None))return;
                try
                {
                    if(select)requestedDutyTab=null;
                    ImGui.Spacing();
                    if(draw())SaveCompanyAccess(access);
                }
                finally{ImGui.EndTabItem();}
            }
        }
        finally
        {
            if(!companyWindow)requestedDutyTab=null;
            ImGui.End();
        }
    }

    private bool DrawExchangeSettings(CompanyPermissions access)
    {
        ImGui.TextWrapped("仅兼容旧版副本接口。新版调用使用调用方指定的商品和限额。");
        if(!ImGui.CollapsingHeader("旧版军票兑换设置"))return false;
        ImGui.TextColored(Gold,"指定商品");
        ImGui.TextWrapped("支持普通背包物品和探险币。商品必须与副本插件中的选择一致。军票兑换无法撤销。");
        int product=(int)access.Product,reserve=access.Reserve,limit=access.Limit;
        bool edited=DrawCompanyProduct(ref product,legacy:true);
        ImGui.Separator();
        ImGui.TextColored(Gold,"交易限制");
        edited|=DutyNumber("保留军票（0–99999）",ref reserve,0,99999);
        edited|=DutyNumber("每笔最多（1–99）",ref limit,1,99);
        ImGui.TextWrapped("交装前后可能各兑换一笔。两边取较高的军票保留量和较低的单笔上限。");
        if(!edited)return false;
        access.Product=product is >=0 and <1000000?(uint)product:0;
        access.Reserve=reserve;
        access.Limit=limit;
        return true;
    }

    private bool DutyNumber(string label,ref int value,int min,int max)
    {
        ImGui.SetNextItemWidth(104*Scale);
        if(!ImGui.InputInt(label,ref value,0))return false;
        value=Math.Clamp(value,min,max);
        return true;
    }

    private bool DutyLevels(ref int min,ref int max)
    {
        bool edited=DutyNumber("最低品级",ref min,1,9999);
        ImGui.SameLine();
        edited|=DutyNumber("最高品级",ref max,1,9999);
        if(!LoopAccess.ValidRange(min,max))ImGui.TextColored(Amber,"品级范围无效，当前动作不会执行。");
        return edited;
    }

    private void SaveCompanyAccess(CompanyPermissions access)
    {
        config.CompanyAccess[character]=access;
        pi.SavePluginConfig(config);
        companyNotice="当前角色的维护设置已保存。";
    }
}
