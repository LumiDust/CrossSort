using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace CrossSort;

public sealed partial class Plugin
{
    // A later unique coffer is only collected after the previous wave has
    // finished. Keep the confirmed source and refresh only the bag destination.
    private unsafe void PollNextPickup(GearJob job,long now)
    {
        var queue=job.Storage!;
        var order=job.Order;
        if(Visible("CabinetWithdraw") || UnsafeWindow() || BellOpen() || Visible("InventoryBuddy") ||
           Visible("SelectString") || Visible("Talk") || Visible("Request"))
            throw new InvalidOperationException("其他交互占用，未取下一箱。");
        if(!job.CabinetChecked)
        {
            var window=Ready("Cabinet");
            var agent=AgentCabinet.Instance();
            if(window==null || agent==null || !agent->IsAgentActive() || window->Id==0 || agent->GetAddonId()!=window->Id)
                throw new InvalidOperationException("无法核实本轮收藏柜窗口，未取下一箱。");
            var status=InCabinet(order.Target.Cabinet!);
            if(status==null)return;
            if(status==true){NextCabinet(job,true);return;}
            if(CofferInventoryBusy())return;
            CheckGearStart(order,false);
            agent->Hide();
            job.CabinetChecked=true;job.Use.Closing(now);
            job.Message=$"第 {queue.Round} 轮 · 等待关柜后从{SpaceLabel(order.From.Key)}取箱";
            return;
        }
        var actions=ActionManager.Instance();
        var cabinet=AgentCabinet.Instance();
        if(!job.Use.Ready(now,!Visible("Cabinet") && (cabinet==null || !cabinet->IsAgentActive()) &&
           BlockingReason()=="" && actions!=null &&
           actions->AnimationLock==0 && !CofferInventoryBusy() && now-Interlocked.Read(ref lastInventoryChange)>=900))return;
        var bag=Read(Bag,140);
        if(bag==null || !Ordered("bag"))return;
        CheckGearStart(order,false);
        var path=CabinetCopies.Pickup(order,bag);
        log.Information($"CrossSort 同名箱第 {queue.Round}/{queue.RoundCount} 轮 · {SpaceLabel(order.From.Key)} 第 {order.From.Slot+1} 格 · #{order.Item.Id} → {order.Target.OpeningJob} #{order.Target.Id}");
        // Never carry the previous cabinet read across a bell visit. Require a
        // fresh cabinet check before opening, even in an early first wave.
        var resume=new GearJob(order,job.Owner){Storage=queue,Zone=job.Zone,Actor=job.Actor};
        gearJob=null;
        try{BeginGearPickup(resume,path);}
        catch(Exception e)
        {
            log.Warning(e,"CrossSort 下一轮取件未启动");
            EndTour($"第 {queue.Round} 轮取件未启动，之前已核实收纳 {queue.Stored} 件。"+e.Message);
        }
    }
}
