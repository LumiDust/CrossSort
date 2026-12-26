using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace CrossSort;

public sealed partial class Plugin
{
    private static unsafe GearPiece[] ReadCofferContents(GearOrder order)
    {
        var pieces=new GearPiece[order.Outputs.Length];
        for(int i=0;i<pieces.Length;i++)
        {
            var item=order.Outputs[i];
            var p=SingleGear(item.Id,true);
            if(p==null)throw new InvalidOperationException("开箱产物已移动，请核对「"+item.Name+"」。");
            pieces[i]=new(item.Id,(int)p->Container,p->Slot,p->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality),
                p->CrafterContentId,p->Condition,p->SpiritbondOrCollectability);
        }
        return pieces;
    }

    private void CheckCofferBatch(CabinetRun queue)
    {
        if(!queue.Unchanged(order=>
        {
            CheckGearProtection(order);
            return ReadCofferContents(order);
        }))throw new InvalidOperationException("本批已开出的装备或格位发生变化，停止继续开箱和收纳。");
    }

    private void ReturnToCabinet(GearJob job,CabinetRun queue,long now,bool finish=true)
    {
        CheckCofferBatch(queue);
        var next=new GearJob(queue.Current,job.Owner)
        {
            Storage=queue,Trip=job.Trip,Zone=job.Zone,Actor=job.Actor,
            Opened=true,CabinetChecked=!queue.CachedWave,FinishWave=finish,Reopen=new(now),CofferContents=ReadCofferContents(queue.Current)
        };
        next.Enter(GearStep.Reopen,finish?"剩余空位有变化，先收纳已开出的装备":"已到柜前，复核途中产物和剩余空位",25);
        gearJob=next;
    }

    private unsafe void PollCofferReopen(GearJob job,long now)
    {
        var wait=job.Reopen!;
        if(!job.Opened || !job.Order.Source.Box || job.Order.Leve!=null || job.Stored!=0 ||
           job.CofferContents==null || job.Zone!=client.TerritoryType)
            throw new InvalidOperationException("开箱状态已改变，未重新开柜。");
        var actions=ActionManager.Instance();
        float actionLock=actions==null?float.NaN:actions->AnimationLock;
        bool pending=CofferInventoryBusy();
        long changed=Interlocked.Read(ref lastInventoryChange);
        bool busy=BlockingReason()!="" || BellOpen() || UnsafeWindow() || Visible("Request") ||
            Visible("JournalResult") || Visible("Cabinet") || Visible("CabinetWithdraw") || Visible("InventoryBuddy");
        bool stationary=job.Arrival.Settled(objects.LocalPlayer!.GameObjectId,objects.LocalPlayer.Position,now);
        var decision=wait.Check(now,actionLock,pending || !stationary,changed,busy);
        if(decision==ReopenDecision.Manual)
        {
            job.CabinetPrompt.Disarm();
            job.Message="未收到开柜菜单。请手动打开收藏柜并选择「放入道具」，核实窗口后继续。";
            log.Warning($"CrossSort 开箱后暂停自动交互 · 尝试 {wait.Attempts} · 有响应 {wait.Responded} · 动作锁 {actionLock:F2} · 在途 {pending}");
            return;
        }
        if(decision==ReopenDecision.Wait)
        {
            job.Message=busy?"等待当前交互结束或收藏柜窗口出现":
                !float.IsFinite(actionLock)?"等待动作状态就绪":
                actionLock>0?$"等待开箱动作结束 · 动作锁 {actionLock:F1} 秒":
                pending || now-changed<900?"等待背包与兵装库更新完成":
                !stationary?"等待角色站稳":
                wait.Attempts==0?"开箱完成，正在核对背包空位和交互状态":
                $"等待「放入道具」菜单 · 第 {wait.Attempts} 次 · {(now-wait.SentAt)/1000f:F1} 秒";
            return;
        }

        CheckGearProtection(job.Order);
        if(!AtGearActor(job,out var actor) || actor==null || actor.Name.TextValue!="收藏柜")
            throw new InvalidOperationException("已开箱，收藏柜不在交互距离内，未重新开柜。");
        var targets=TargetSystem.Instance();
        if(wait.Attempts>1 && (targets==null || targets->GetTargetObject()!=(NativeObject*)actor.Address))
            throw new InvalidOperationException("已开箱，交互目标发生变化，未重试。");
        if(SingleGear(job.Order.Item.Id,false,false)!=null ||
           !job.CofferContents.SequenceEqual(ReadCofferContents(job.Order)))
            throw new InvalidOperationException("箱子或产物格位发生变化，未重新开柜。");
        if(job.Storage is {} queue)
        {
            CheckCofferBatch(queue);
            var bag=Read(Bag,140);
            int free=bag?.Count(x=>x==null)??-1;
            // Never open another box after an attempt to interact, even when
            // space reappears while waiting for a delayed menu.
            if(wait.Attempts==1 && !job.FinishWave && queue.PendingCount>0 &&
                bag!=null && Ordered("bag") && queue.ContinueBox(free,CurrentJob()) is {} box)
            {
                var next=new GearJob(box,job.Owner)
                {
                    Storage=queue,Trip=job.Trip,Zone=job.Zone,Actor=actor.GameObjectId,CabinetChecked=!queue.CachedWave
                };
                next.Enter(GearStep.Prepare,$"第 {queue.Wave} 批 · 背包空 {free} 格，继续开箱",25);
                log.Information($"CrossSort 第 {queue.Wave} 批 · 已开 {queue.PendingCount} 箱 · 空 {free} 格 · 下一箱需要 {CabinetBatch.Required(box)} 格");
                gearJob=next;
                return;
            }
            if(queue.NextBox(free) is {} upcoming && CabinetBatch.NeedsSwitch(upcoming,CurrentJob()))
                log.Information($"CrossSort 下一箱需要切换至{upcoming.Target.OpeningJob}，先收纳 {queue.PendingPieces} 件");
            log.Information($"CrossSort 第 {queue.Wave} 批结束 · {queue.PendingCount} 箱 · 剩余 {free} 格");
        }
        log.Information($"CrossSort 开箱后开柜 · 第 {wait.Attempts} 次 · 产物就绪后 {now-wait.OpenedAt} 毫秒 · 动作锁 {actionLock:F2} · 库存静止 {now-Math.Max(wait.OpenedAt,changed)} 毫秒");
        InteractGear(job,true);
    }
}
