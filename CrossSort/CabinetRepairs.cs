using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    // Per character session, never a retry authorization. A repair may change item state.
    private readonly Dictionary<uint,ushort> cabinetRepairs=[];
    private string repairNotice="";
    private bool repairExpanded,checkedBagWear;
    private long repairUntil;
    private ulong repairOwner;
    private uint repairZone;

    private void RecordRepair(uint id,ushort condition)
    {
        if(cabinetRepairs.TryGetValue(id,out var old) && old==condition)return;
        cabinetRepairs[id]=condition;
        repairExpanded=true;
        repairNotice="";
        log.Information($"CrossSort 收藏柜待修 · #{id} {Name(id)} · 耐久 {condition}/{CabinetDurability.Full}，未计为收纳");
    }

    private void DeferCabinet(GearJob job,uint id,ushort condition)
    {
        if(job.Order.Leve!=null || job.Order.Outputs[job.Stored].Id!=id || !CabinetDurability.NeedsRepair(condition))
            throw new InvalidOperationException("待修装备与当前收纳清单不符。");
        RecordRepair(id,condition);
        job.Deferred++;
        job.StorePiece=null;job.DurabilityRejected=false;
        if(++job.Stored==job.Order.Outputs.Length){NextCabinet(job,false);return;}
        job.Enter(GearStep.Store,"跳过耐久不足的「"+Name(id)+"」，继续核对下一件");
    }

    private unsafe void CheckRepairs(bool select)
    {
        int ready=0,unknown=0;
        var ids=cabinetRepairs.Keys.ToHashSet();
        if(!select && stores.TryGetValue("bag",out var bag))
        {
            var carried=bag.Slots.OfType<Stack>().Select(i=>i.Id).ToHashSet();
            ids.UnionWith(gearRows.Where(r=>carried.Contains(r.Advice.Id) && !r.Advice.Box &&
                r.Advice.Storable>0 && CabinetEligible(r.Advice)).Select(r=>r.Advice.Id));
        }
        foreach(uint id in ids)
        {
            try
            {
                var item=SingleGear(id,true);
                if(item==null){if(cabinetRepairs.ContainsKey(id))unknown++;continue;}
                var value=item->GetCondition();
                if(CabinetDurability.NeedsRepair(value)){RecordRepair(id,value);continue;}
                if(!cabinetRepairs.ContainsKey(id))continue;
                cabinetRepairs[id]=value;
                if(!select)continue;
                var a=gearRows.FirstOrDefault(x=>x.Advice.Id==id)?.Advice;
                if(a==null || a.Box || a.Storable==0 || !CabinetEligible(a) || settings.GearProtected(id) ||
                    sessionLocks.Contains(id) || !Bag.Any(x=>(InventoryType)x==item->Container) ||
                    item->Flags!=InventoryItem.ItemFlags.None)
                {unknown++;continue;}
                cabinetChoices[id]=[];ready++;
            }
            catch(InvalidOperationException){if(cabinetRepairs.ContainsKey(id))unknown++;}
        }
        repairNotice=select && ready==0?"没有已修好且可勾选的装备。耐久未满时请先选择修理并收纳。":
            select?$"已勾选 {ready} 件已修装备，保留原有勾选。请重新规划收纳。":
            $"已核对可识别的收藏装备，待修 {cabinetRepairs.Values.Count(CabinetDurability.NeedsRepair)} 件。";
        if(select && ready>0){cabinetReview=null;cabinetConsent=false;cabinetProblem="";}
        if(unknown!=0)repairNotice+=$" {unknown} 件无法核实或不在背包，请检查位置和保护。";
        if(cabinetRepairs.Count>0)repairExpanded=true;
    }

    private unsafe void RequestRepairWindow()
    {
        if(Running || demo || character==0 || player.ContentId!=character || client.IsPvP ||
            UnsafeWindow() || Visible("Request") || BellOpen() || Visible("SelectString") || Visible("Talk") ||
            Visible("CabinetWithdraw") || Visible("Repair"))
        {repairNotice="请先结束其他交互。";return;}
        if(CabinetOpen())
        {
            var agent=AgentCabinet.Instance();
            var addon=Ready("Cabinet");
            if(agent==null || addon==null || !agent->IsAgentActive() || addon->Id==0 || agent->GetAddonId()!=addon->Id)
            {repairNotice="无法核实收藏柜，请先手动关闭。";return;}
            agent->Hide();
        }
        repairOwner=character;repairZone=client.TerritoryType;
        repairUntil=Environment.TickCount64+5000;
        repairNotice="等待结束收藏柜交互，准备打开修理窗口…";
    }

    private unsafe void PollRepairWindow()
    {
        if(repairUntil==0)return;
        if(Running || !opened || section!=CabinetPage || demo || !client.IsLoggedIn || repairOwner!=player.ContentId ||
           repairZone!=client.TerritoryType || client.IsPvP || UnsafeWindow() || BellOpen() ||
           Visible("Talk") || Visible("SelectString") || Environment.TickCount64>=repairUntil)
        {repairUntil=0;repairNotice="未打开修理窗口，请结束当前交互后重试。";return;}
        if(CabinetOpen() || BlockingReason()!="")return;
        repairUntil=0;
        const uint actionId=6;
        var actions=ActionManager.Instance();
        if(actions==null || data.GetExcelSheet<GeneralAction>().GetRow(actionId).Name.ToString()!="修理" ||
           !actions->UseAction(ActionType.GeneralAction,actionId))
        {repairNotice="修理指令不可用，请使用游戏内修理功能。";return;}
        repairNotice="修理完成后关闭游戏窗口，点击「修理选项」中的「重新检查耐久」。";
    }

    private void DrawRepairActions(uint[] worn)
    {
        if(worn.Length==0)return;
        ImGui.TextColored(Gold,$"先修理再收纳    仅处理本次选中的 {worn.Length} 件待修装备");
        ImGui.BeginDisabled(repairUntil!=0 || Running);
        if(Button("自身修理并收纳…"))ReviewRepairs(RepairMethod.Self,worn,true);
        Flow("前往修理工并收纳…");
        if(Button("前往修理工并收纳…"))ReviewRepairs(RepairMethod.Vendor,worn,true);
        ImGui.EndDisabled();
        Hint("先查看消耗和路线，确认后才执行。其他装备与箱子保留勾选。");
    }

    private void DrawCabinetRepairs()
    {
        if(!checkedBagWear && !demo && !Running && !dirty && character!=0 && player.ContentId==character &&
           stores.TryGetValue("bag",out var bag) && bag.Slots.Any(x=>x!=null))
        {
            checkedBagWear=true;
            string previous=repairNotice;
            CheckRepairs(false);
            repairNotice=previous;
        }
        if(cabinetRepairs.Count>0)
        {
            bool selected=cabinetChoices.Count>0;
            var wornIds=RepairLine.Worn(cabinetRepairs,selected?cabinetChoices.Keys:cabinetRepairs.Keys);
            int count=cabinetRepairs.Values.Count(CabinetDurability.NeedsRepair);
            string title=count==0?"已修装备 "+cabinetRepairs.Count:$"待修 {count} 件";
            if(ViewTab(title+"###wearList",repairExpanded))repairExpanded=!repairExpanded;
            var method=settings.CabinetRepair;
            if(wornIds.Length>0 && method!=RepairMethod.Manual)
            {
                string action=(method==RepairMethod.Vendor?"前往修理工并收纳":"自身修理并收纳")+
                    (selected?"所选":"全部")+$" {wornIds.Length} 件…";
                Flow(action);ImGui.BeginDisabled(repairUntil!=0);
                if(Button(action))ReviewRepairs(method,wornIds,true);
                ImGui.EndDisabled();
            }
            if(count<cabinetRepairs.Count)
            {
                Flow("勾选已修装备");
                if(Button("勾选已修装备"))CheckRepairs(true);
            }
            Flow("修理选项");
            if(Button("修理选项"))ImGui.OpenPopup("repairOptions");
            if(ImGui.BeginPopup("repairOptions"))
            {
                ImGui.TextDisabled(selected?"仅处理选中的待修装备":"处理全部待修装备");
                ImGui.BeginDisabled(wornIds.Length==0 || repairUntil!=0);
                if(method!=RepairMethod.Self && ImGui.MenuItem("自身修理并收纳…"))ReviewRepairs(RepairMethod.Self,wornIds,true);
                if(method!=RepairMethod.Vendor && ImGui.MenuItem("前往修理工并收纳…"))ReviewRepairs(RepairMethod.Vendor,wornIds,true);
                if(ImGui.MenuItem("只用暗物质修理…"))ReviewRepairs(RepairMethod.Self,wornIds,false);
                if(ImGui.MenuItem("只找修理工修理…"))ReviewRepairs(RepairMethod.Vendor,wornIds,false);
                ImGui.EndDisabled();
                ImGui.Separator();
                if(method!=RepairMethod.Manual && ImGui.MenuItem("打开游戏修理窗口"))RequestRepairWindow();
                if(ImGui.MenuItem("重新检查耐久"))CheckRepairs(false);
                if(ImGui.MenuItem("清空待修记录")){cabinetRepairs.Clear();repairNotice="";repairExpanded=false;}
                ImGui.EndPopup();
            }
            if(method==RepairMethod.Manual)
            {
                Flow("打开游戏修理窗口");
                if(Button("打开游戏修理窗口"))RequestRepairWindow();
            }
        }
        else if(ImGui.SmallButton("检查背包装备耐久"))CheckRepairs(false);
        if(repairNotice!="")ImGui.TextWrapped(repairNotice);
        if(!repairExpanded || cabinetRepairs.Count==0)return;
        float height=(Math.Min(3,cabinetRepairs.Count)*ImGui.GetTextLineHeightWithSpacing()+6*Scale);
        if(ImGui.BeginChild("##cabinetRepairList",new Vector2(0,height),false))
        {
            foreach(var (id,value) in cabinetRepairs)
            {
                bool worn=CabinetDurability.NeedsRepair(value);
                ImGui.TextColored(worn?Amber:Aqua,$"{Name(id)}    {CabinetDurability.Percent(value)}%    "+(worn?"待修 · 未收纳":"已修复 · 待核对"));
            }
        }
        ImGui.EndChild();
    }
}
