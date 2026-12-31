using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private bool DrawMateriaSettings(LoopAccess access)
    {
        ImGui.TextColored(Gold,"当前穿戴的装备");
        ImGui.TextWrapped("仅精炼身上精炼度达到 100% 的装备，跳过主背包和兵装库。提取魔晶石后该件装备的精炼度会重置。");
        int limit=access.MateriaLimit;
        bool changed=DutyNumber("每次最多精炼（1–12 件）",ref limit,1,LoopAccess.EquippedSlots);
        ImGui.SameLine();
        if(ImGui.SmallButton("全部穿戴部位")){limit=LoopAccess.EquippedSlots;changed=true;}
        if(changed)access.MateriaLimit=limit;
        ImGui.Separator();
        ImGui.TextColored(Gold,"执行条件");
        ImGui.TextWrapped("需解锁精炼并至少留 1 个背包空格。每个部位每次只处理一次，逐件核对精炼度变化和新增的魔晶石。");
        return changed;
    }

    private bool DrawRestockSettings(LoopAccess access)
    {
        ImGui.TextColored(Gold,"补货范围");
        ImGui.TextWrapped("请先站在雇员铃旁。只从参与的雇员处补足所选清单，不从鸟包取货，不制作或购买。");
        if(settings.NoRetainers)ImGui.TextColored(Amber,"已在仓库设置中停用雇员。");
        else if(roster.Count>0)ImGui.TextUnformatted($"当前参与的雇员  {roster.Keys.Count(Included)} / {roster.Count}");
        else ImGui.TextDisabled("雇员名单将在铃旁实读。");
        int reserve=access.RestockFreeSlots;
        bool changed=DutyNumber("搬运时至少留空（0–140 格）",ref reserve,0,140);
        if(changed)access.RestockFreeSlots=reserve;
        ImGui.TextWrapped("若无法补足全部物品或搬运途中空格不足，整趟取货都不会开始。");
        ImGui.Separator();
        ImGui.TextColored(Gold,"物资清单");
        ImGui.SetNextItemWidth(320*Scale);
        var kit=access.Kit??"";
        if(PickLoopRestockKit(ref kit)){access.Kit=kit;changed=true;}
        if(LoopSupplyKit(kit) is not {Items.Count:>0} list)
        {
            ImGui.TextDisabled(settings.Kits.Count==0?"请先在背包的物资清单中添加物品。":"请选择非空的物资清单。");
            return changed;
        }
        ImGui.TextDisabled("下方为背包目标总量，实际只补缺口。");
        foreach(var (id,amount) in list.Items)
        {
            var target=amount.ForQuality(settings.Rules.GetValueOrDefault(id)?.Quality);
            bool allowed=settings.CanRefill(id);
            string quality=(target.Hq>0?$" · 优质 {target.Hq}":"")+(target.Nq>0?$" · 普通 {target.Nq}":"");
            ImGui.TextColored(allowed?Aqua:Amber,$"{Name(id)} ×{target.Total}{quality}"+(allowed?"":" · 规则禁止补货"));
        }
        return changed;
    }

    private bool DrawLoopItemAccess(LoopAccess access,bool open)
    {
        var label=open?"装备箱":"可分解装备";
        ImGui.TextColored(Gold,$"指定{label}");
        int id=(int)(open?access.CofferId:access.DesynthId);
        int limit=open?access.CofferLimit:access.DesynthLimit;
        ImGui.SetNextItemWidth(300*Scale);
        bool edited=PickLoopBagItem(open,label,ref id);
        ImGui.SameLine();
        if(ImGui.SmallButton("清除目标")){id=0;edited=true;}
        ImGui.SetNextItemWidth(104*Scale);
        if(ImGui.InputInt("物品 ID",ref id,0))
        {
            if(id is <0 or >=1000000)id=0;
            edited=true;
        }
        ImGui.SameLine();
        edited|=DutyNumber("每次上限（1–99）",ref limit,1,99);
        if(edited)
        {
            if(open){access.CofferId=(uint)id;access.CofferLimit=limit;}
            else{access.DesynthId=(uint)id;access.DesynthLimit=limit;}
        }
        ImGui.Separator();
        edited|=open?DrawCofferJob(access):DrawDesynthSettings(access);
        if(id==0)ImGui.TextDisabled($"请选择{label}或输入 ID。");
        else if(id is <0 or >=1000000 || limit is <1 or >99)ImGui.TextColored(Amber,"物品 ID 或每次上限无效，请修改。");
        else if(!LoopItemAllowed(open,(uint)id))ImGui.TextColored(Amber,$"{Name((uint)id)} · 类型不符、受保护或无法识别");
        else
        {
            var item=data.GetExcelSheet<Item>().GetRow((uint)id);
            var level=open?LoopItemsRules.BoxLevel(item.Description.ToString()):(int)item.LevelItem.RowId;
            bool ok=open?access.CanOpen(player.ClassJob.RowId):access.CanDesynth(item.LevelItem.RowId,item.Rarity);
            ImGui.TextColored(ok?Aqua:Amber,$"{item.Name} · 品级 {level}"+(ok?"":" · 不符合当前限制"));
        }
        ImGui.Separator();
        ImGui.TextColored(Gold,"始终保护");
        ImGui.TextWrapped("只处理主背包中符合条件的指定普通品质物品。跳过已穿戴、套装引用、改造、已有精炼度和整理规则保留品。兵装库不作为来源。");
        ImGui.TextWrapped(open?"至少留 2 格。逐箱核对产物部位、职业和品级。开箱无法撤销。":
            "至少留 3 格。只逐件分解，不批量确认。分解无法撤销。");
        return edited;
    }

    private bool DrawCofferJob(LoopAccess access)
    {
        ImGui.TextColored(Gold,"开箱职业");
        bool changed=false;
        if(ImGui.BeginCombo("##cofferJob",access.CofferJob==0?"按当前职业开箱":
            data.GetExcelSheet<ClassJob>().GetRowOrDefault(access.CofferJob)?.Name.ToString()??"职业无效"))
        {
            try
            {
                if(ImGui.Selectable("按当前职业开箱",access.CofferJob==0)){access.CofferJob=0;changed=true;}
                foreach(var job in data.GetExcelSheet<ClassJob>())
                {
                    if(job.RowId==0 || job.Name.IsEmpty)continue;
                    if(ImGui.Selectable(job.Name.ToString(),access.CofferJob==job.RowId))
                    {access.CofferJob=job.RowId;changed=true;}
                }
            }
            finally{ImGui.EndCombo();}
        }
        ImGui.TextWrapped("指定职业后，职业不符就停止。不会自动切换职业或套装。");
        return changed;
    }

    private bool DrawDesynthSettings(LoopAccess access)
    {
        ImGui.TextColored(Gold,"分解条件");
        int min=access.DesynthMinLevel,max=access.DesynthMaxLevel;
        bool changed=DutyLevels(ref min,ref max);
        if(changed){access.DesynthMinLevel=min;access.DesynthMaxLevel=max;}
        bool common=access.DesynthCommonOnly;
        if(ImGui.Checkbox("仅白色装备，跳过绿装和蓝装",ref common))
        {access.DesynthCommonOnly=common;changed=true;}
        if(!common)ImGui.TextWrapped("支持普通可交易白装和部分绿蓝副本掉落。指定绿蓝装备时会核对并确认「分解珍稀及独占道具」提示。");
        bool protect=access.DesynthProtectRecommended;
        if(ImGui.Checkbox("保护当前职业推荐装备",ref protect))
        {access.DesynthProtectRecommended=protect;changed=true;}
        if(protect)ImGui.TextWrapped("跳过游戏推荐装备，以及主背包和兵装库内当前职业可用的升级装备。仅读取，不换装。无法核实时停止分解。");
        return changed;
    }

    private bool PickLoopBagItem(bool open,string label,ref int id)
    {
        if(!ImGui.BeginCombo("##loopCandidates",$"从主背包选择{label}…"))return false;
        try
        {
            HashSet<uint> seen=[];
            bool any=false;
            foreach(var page in Bag)
            foreach(ref readonly var slot in inventory.GetInventoryItems(page))
            {
                if(slot.IsEmpty || slot.IsHq || slot.IsCollectable || slot.IsRelic || slot.Quantity!=1)continue;
                var item=slot.BaseItemId;
                if(!seen.Add(item) || !LoopItemAllowed(open,item))continue;
                any=true;
                if(ImGui.Selectable($"{Name(item)} · ID {item}",id==item))
                {
                    id=(int)item;
                    return true;
                }
            }
            if(!any)ImGui.TextDisabled($"主背包中没有可选的{label}");
        }
        finally{ImGui.EndCombo();}
        return false;
    }
}
