using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace CrossSort;

public sealed partial class Plugin
{
    private enum GearStep { Locate,NextPickup,Travel,Inn,Issue,LoadCabinet,Prepare,Opening,Reopen,Deliver,Enable,HandIn,Store,Verify,Dresser }
    private sealed class GearJob(GearOrder order,ulong owner):NavigationRun
    {
        public readonly GearOrder Order=order;
        public LeveRun? Sequence;
        public CabinetRun? Storage;
        public InnVisit? Inn;
        // StartInn enters this step only after verifying the live clerk.
        public PlannedTransfer? Transfer=>Step switch
        {
            GearStep.Inn when Actor!=0 && Inn is {} visit && visit.Stop.City==Zone=>
                new(Owner,Zone,visit.Stop.Room,Deadline),
            GearStep.Travel when InTransit is {Via:not GearTravel.Manual} hop=>
                new(Owner,hop.From,hop.To,Deadline),
            _=>null
        };
        public bool InnLoading;
        public RepairTask? Repair;
        public DresserTask? Dresser;
        public bool CabinetChecked,AllowCachedBox;
        public readonly InnApproach Desk=new();
        public readonly BellMount Mount=new();
        public bool CacheOpening=>!Opened && !CabinetChecked && (Storage?.CachedWave??AllowCachedBox);
        public readonly CabinetDialog CabinetPrompt=new();
        public CabinetReopen? Reopen;
        public GearPiece[]? CofferContents;
        public GearJob? WalkingBox;
        public readonly CofferUse Use=new();
        public GearApproval? OpenConsent;
        public string UseError="";
        public GearJourney? Trip;
        public TravelHop? InTransit;
        public long ArrivedAt;
        public GearDestination? Destination=>Repair?.Review.Vendor??Inn?.Clerk??(Sequence is {NeedsIssue:true} s?s.Current.Issuer:Order.Destination);
        public bool MenuChosen,OfferChosen,AcceptSent,ClosedLeves,LeftIssuer;
        public int TalkCount;
        public long AfterAccept;
        public GearPiece? BatchSource,BatchResult;
        public readonly ulong Owner=owner;
        public GearStep Step;
        public GearApproval? Approval;
        public uint Zone;
        public long Next,Deadline=Environment.TickCount64+300000;
        public ulong Actor;
        public bool Opened,ClosedBird,FinishWave;
        public string Changing="",ChangeFrom="",ChangeError="";
        public int ChangeSet,ChangeResult,ChangeAttempts;
        public long ChangeAt;
        public int Stored,Deferred,Duplicates;
        public int Confirmed=>Stored-Deferred-Duplicates;
        public GearPiece? StorePiece;
        public bool DurabilityRejected;
        public readonly List<string> Borrowed=[];

        public void Enter(GearStep step,string text,int seconds=15)
        {
            Step=step;Message=text;Deadline=Environment.TickCount64+seconds*1000L;
            Next=Environment.TickCount64+400;
        }
    }
    private GearJob? gearJob;
    private GearJob? gearPickup;

    private void StartGear(GearOrder order,GearJourney? trip,bool early)
    {
        if(Running || native!=null || production!=null || demo)
            throw new InvalidOperationException("其他任务正在运行。");
        CheckGearStart(order,false);
        if(trip==null || !Affordable(trip) || !trip.Current(client.TerritoryType,settings) ||
           trip.Hops.Any(h=>h.Via!=GearTravel.Manual) && !singleTravelConsent)
            throw new InvalidOperationException("传送计划已过期。");
        BeginGearPickup(new(order,character){Trip=trip,Inn=order.Leve==null?singleInn:null,AllowCachedBox=early && CachedBox(order)},order.Pickup);
    }

    private void BeginGearPickup(GearJob job,Schedule? path)
    {
        if(job.Order.Leve==null && job.Trip is {Hops.Length:0})job.Zone=client.TerritoryType;
        failedStep=null;StopBell();tourNotice="";tourFailed=false;
        if(path==null){gearJob=job;return;}
        gearPickup=job;
        run=TransferRun.GearPickup(path,character,client.TerritoryType,LocatePhysical,JournalConfirmed);
        StartTour();
    }

    private void EndGear(string reason)
    {
        if(gearJob is not {} job)return;
        gearJob=null;
        try{StopGearPath(job);}catch(Exception ex){log.Warning(ex,"CrossSort 停止移动失败");reason+=" 请检查寻路是否停止。";}
        if(!ReleaseDelivery(job))reason+=" 请检查 DR 临时模块状态。";
        tourFailed=reason!="";
        noticePage=section;
        tourNotice=tourFailed?"装备处理停止。"+reason+" 已执行的操作不会撤回，请核对库存。":
            job.Order.Leve==null?$"已核对收藏柜，收纳 {job.Confirmed} 件装备。":"已核对理符完成与装备扣除。";
        if(job.Repair is {} repaired)
        {
            tourNotice=$"已核实修理 {repaired.Index}/{repaired.Review.Lines.Length} 件。"+
                (tourFailed?"修理停止。"+reason:"已勾选修复的装备，请确认收纳计划。");
            repairNotice=tourNotice;
        }
        if(job.Dresser==null && job.Storage is {} batch)
        {
            tourNotice=$"收藏柜已核实 {batch.Stored+(tourFailed?job.Confirmed:0)} 件，已收录跳过 {batch.Skipped} 项。"+(tourFailed?tourNotice:"");
            if(batch.Plan.Skipped.Length>0)
                tourNotice+=$" 规划未安排 {batch.Plan.Skipped.Length} 项，{batch.Plan.Skipped[0]}。";
            int duplicates=batch.Duplicates+(tourFailed?job.Duplicates:0);
            if(duplicates>0)tourNotice+=$" 开箱后发现已收录 {duplicates} 件，保留在身上。";
            if(tourFailed && batch.PendingCount>0)
                tourNotice+=$" 本批尚有 {batch.PendingPieces-job.Stored} 件未核实收纳，请核对背包和兵装库。";
        }
        if(job.WalkingBox is {Opened:false} outstanding)
            tourNotice+=" 途中开箱结果未核实，请检查「"+Name(outstanding.Order.Item.Id)+"」和产物。";
        if(job.Sequence is {} seq)
            tourNotice=$"理符 {seq.Index}/{seq.Plan.Lines.Length} · 已核实消耗 {seq.Spent} 额度。"+tourNotice;
        if(job.Dresser==null && job.Order.Leve==null && cabinetRepairs.Count>0)
            tourNotice+=$" 待修清单 {cabinetRepairs.Count} 件。";
        if(job.InTransit!=null)tourNotice+=" 已发出的传送可能继续，未再次请求。";
        if(job.Dresser is {} task)
        {
            var transfer=task.Transfer;
            tourNotice=$"投影台取出 {transfer.Index}/{transfer.Count} 件，已收纳 {task.Deposited.Count} 件"+
                (task.Deferred.Count>0?$"，待修 {task.Deferred.Count} 件":"")+
                (task.Skipped.Count>0?$"，已收录跳过 {task.Skipped.Count} 件":"")+"。"+
                (transfer.Pending?$"请核对「{Name(transfer.Current.Id)}」是否已经取出。":"")+
                (tourFailed?tourNotice:"");
            var remaining=transfer.Received.Where(p=>!task.Deposited.Contains(p.Id)).Select(p=>Name(p.Id)).ToArray();
            if(remaining.Length>0)
                tourNotice+=$" 请核对背包和兵装库中尚未核实收纳的 {remaining.Length} 件装备 · "+
                    string.Join("、",remaining.Take(4))+(remaining.Length>4?"等。":"。");
            dresserNotice=tourFailed?"":tourNotice;
        }
        log.Information("CrossSort "+tourNotice);
        dirty=true;previewRead=null;nextRead=0;
    }

    private void NextCabinet(GearJob job,bool skip)
    {
        if(job.Storage is not {} queue){EndGear("");return;}
        if(job.Dresser is {} task)
        {
            if(task.Phase!=DresserPhase.Deposit || !ReferenceEquals(job.Order,queue.Current))
                throw new InvalidOperationException("当前收纳项与本批不符。");
            uint id=job.Order.Item.Id;
            if(skip)task.Skipped.Add(id);
            else if(job.Deferred!=0)task.Deferred.Add(id);
            else if(!task.Deposited.Contains(id))throw new InvalidOperationException("未核实装备收纳，不能开始下一件。");
        }
        if(!queue.Advance(skip,job.Deferred,job.Duplicates))
        {
            if(job.Dresser is {} dresser)
            {
                if(dresser.Transfer.Complete){EndGear("");return;}
                dresser.Phase=DresserPhase.Between;
                job.Enter(GearStep.Dresser,"本批结束，等待收藏柜同步并核对下一批空位",25);
                return;
            }
            if(queue.FollowingRound() is not {} following){EndGear("");return;}
            var next=new GearJob(following.Current,job.Owner)
            {
                Storage=following,Zone=job.Zone,Actor=job.Actor
            };
            next.Enter(GearStep.NextPickup,"已完成本轮，准备取下一箱",25);
            gearJob=next;
            return;
        }
        if(queue.Depositing){StartQueuedDeposit(job,queue);return;}
        gearJob=new(queue.Current,job.Owner){Storage=queue,Dresser=job.Dresser,Trip=job.Trip,Inn=job.Inn,Zone=job.Zone,Actor=job.Actor,
            Message="核对下一件收藏品",Next=Environment.TickCount64+500};
    }

    private void StartQueuedDeposit(GearJob previous,CabinetRun queue)
    {
        var next=new GearJob(queue.Current,previous.Owner)
        {
            Storage=queue,Trip=previous.Trip,Zone=previous.Zone,Actor=previous.Actor,
            Opened=true,CabinetChecked=true
        };
        next.Enter(GearStep.LoadCabinet,"复核本批收纳清单");
        gearJob=next;
    }

    private unsafe bool ChangeGear(GearJob job,string? target)
    {
        if(target==null)return true;
        if(job.Approval!=null && CurrentJob()!=target)
            throw new InvalidOperationException("确认期间职业改变。");
        string current=CurrentJob();
        long now=Environment.TickCount64;
        if(current==target)
        {
            if(job.Changing=="")return true;
            log.Information($"CrossSort 已核实换装 · 套装 {job.ChangeSet+1} · {current}");
            job.Changing=job.ChangeError="";job.ChangeAttempts=0;
            job.Message="已切换至"+target+"，等待套装与库存同步";
            job.Next=now+1200;
            return false;
        }
        if(job.Storage is {PendingCount:>0})
            throw new InvalidOperationException("仍有装备待收纳，未切换职业。");
        if(job.Changing!="")
        {
            if(job.Changing!=target || job.ChangeFrom!=current)
                throw new InvalidOperationException($"换装期间实际职业变为{current}，已停止。");
            // Only an explicit failure permits one retry. A successful return
            // still requires the new live class before using any coffer.
            if(job.ChangeResult!=-1 || job.ChangeAttempts>=2)
            {
                if(now-job.ChangeAt<6000)return false;
                string why=job.ChangeError!=""?" 游戏提示「"+job.ChangeError+"」。":" 请检查套装主手和职业水晶。";
                throw new InvalidOperationException($"套装 {job.ChangeSet+1} 未切换至{target}，实际仍为{current}。"+why);
            }
            if(now-job.ChangeAt<3000)return false;
        }
        var actions=ActionManager.Instance();
        if(actions==null || actions->AnimationLock!=0 || CofferInventoryBusy() ||
           now-Interlocked.Read(ref lastInventoryChange)<1000 || BlockingReason()!="" || UnsafeWindow())
        {job.Message="等待动作和库存稳定后切换至"+target;return false;}
        int id=Gearset(target);
        if(job.Changing!="" && id!=job.ChangeSet)
            throw new InvalidOperationException("换装套装发生改变，未重试。");
        job.Changing=target;job.ChangeSet=id;job.ChangeFrom=current;
        job.ChangeAt=now;job.ChangeAttempts++;job.ChangeError="";
        job.ChangeResult=RaptureGearsetModule.Instance()->EquipGearset(id);
        log.Information($"CrossSort 换装 {current} → {target} · 套装 {id+1} · 第 {job.ChangeAttempts} 次 · 返回 {job.ChangeResult}");
        job.Message=job.ChangeResult==-1 && job.ChangeAttempts==1?$"游戏拒绝换装，等待重试套装 {id+1} · {target}":
            $"核实换装至{target} · 套装 {id+1} · 返回 {job.ChangeResult}";
        job.Next=now+1200;
        return false;
    }

    // Do not access an agent during a manual interaction or during window creation.
    private unsafe bool CabinetOpen()=>Ready("Cabinet")!=null;

    private unsafe void PollCabinetPrompt(GearJob job,long now)
    {
        if(!job.CabinetPrompt.Pending)return;
        var menu=Ready("SelectString");
        if(menu==null)return;
        var targets=TargetSystem.Instance();
        var actor=objects.FirstOrDefault(x=>x.GameObjectId==job.Actor && x.Name.TextValue=="收藏柜" &&
            x.ObjectKind is ObjectKind.EventObj or ObjectKind.HousingEventObject);
        if(gui.GameUiHidden || UnsafeWindow() || actor==null || actor.Address==0 || targets==null ||
           targets->GetTargetObject()!=(NativeObject*)actor.Address || job.Zone!=client.TerritoryType)
            throw new InvalidOperationException("收藏柜交互目标已改变，未选择菜单。");
        int index=job.CabinetPrompt.Select(actor.GameObjectId,ReadMenuLabels(menu));
        if(index<0)return;
        job.Enter(GearStep.LoadCabinet,"已选择放入道具，等待收藏柜窗口和收录数据",15);
        job.Next=now+500;
        SelectEntry(menu,index);
    }

    private unsafe IGameObject? FindGearActor(GearJob job)
    {
        var self=objects.LocalPlayer;
        if(self==null || self.Address==0)return null;
        var dest=job.Destination;
        return objects.Where(x=>x.IsTargetable && x.Address!=0 && (job.Actor==0 || x.GameObjectId==job.Actor) &&
            (dest!=null?x.ObjectKind==ObjectKind.EventNpc && x.BaseId==dest.Actor:
                x.ObjectKind is ObjectKind.EventObj or ObjectKind.HousingEventObject &&
                x.Name.TextValue==(job.Dresser?.Phase==DresserPhase.Approach?"投影台":"收藏柜")))
            .MinBy(x=>Vector3.DistanceSquared(self.Position,x.Position));
    }

    private unsafe bool AtGearActor(GearJob job,out IGameObject? actor)
    {
        actor=FindGearActor(job);
        var self=objects.LocalPlayer;
        var events=EventFramework.Instance();
        if(actor==null || self==null || events==null)return false;
        bool native=events->CheckInteractRange((NativeObject*)self.Address,(NativeObject*)actor.Address,1,false);
        job.NativeRange=native;
        return InteractionApproach.InReach(Vector3.Distance(self.Position,actor.Position),native,job.Following);
    }

    private unsafe void InteractGear(GearJob job,bool cabinet)
    {
        if(!AtGearActor(job,out var actor) || actor==null || TargetSystem.Instance()==null ||
           BlockingReason()!="" || UnsafeWindow() || Visible("Request") || Visible("JournalResult"))
            throw new InvalidOperationException("目标或交互状态已改变。");
        if(cabinet)
        {
            var targets=TargetSystem.Instance();
            var obj=(NativeObject*)actor.Address;
            if(actor.Name.TextValue!="收藏柜" || job.Zone!=client.TerritoryType ||
               job.Actor!=0 && job.Actor!=actor.GameObjectId)
                throw new InvalidOperationException("无法核对收藏柜。");
            if(targets->GetTargetObject()!=obj)targets->SetHardTarget(obj);
            if(targets->GetTargetObject()!=obj)throw new InvalidOperationException("未选中收藏柜。");
            job.Actor=actor.GameObjectId;
            job.CabinetPrompt.Begin(job.Actor);
        }
        job.Enter(cabinet?GearStep.LoadCabinet:GearStep.HandIn,cabinet?"等待收藏柜的放入道具菜单":"DR 正在递交，等待理符完成",cabinet?(job.Reopen!=null?30:12):35);
        var distance=Vector3.Distance(objects.LocalPlayer!.Position,actor.Position);
        ulong result=TargetSystem.Instance()->InteractWithObject((NativeObject*)actor.Address,true);
        log.Information($"CrossSort 交互 {actor.Name.TextValue} · 距离 {distance:F2} 米 · 返回 {result}");
    }

    private unsafe void PollGear(GearJob job,long now)
    {
        // A trade takes ownership even while a teleport or room entry is
        // settling. Do not resume a previously approved task after it closes.
        if(condition[ConditionFlag.TradeOpen])throw new InvalidOperationException("交易窗口已打开。");
        if(job.Step==GearStep.LoadCabinet && job.Reopen is {Attempts:>0,Responded:false} wait &&
            (Visible("SelectString") || Visible("Cabinet") || Visible("CabinetWithdraw") ||
             condition.Any(ConditionFlag.OccupiedInEvent,ConditionFlag.OccupiedInQuestEvent)))
            wait.ObserveResponse();
        if(now<job.Next)return;
        job.Next=now+240;
        var order=job.Order;
        var dest=job.Destination;
        var target=order.Target;
        bool cabinet=dest==null;
        bool changingArea=condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51);
        var transfer=job.Transfer;
        ulong who=player.ContentId;
        if(!opened || demo || !client.IsLoggedIn || character!=job.Owner ||
           who!=job.Owner && (who!=0 || transfer==null) ||
           client.IsPvP || condition.Any(ConditionFlag.LoggingOut,ConditionFlag.InCombat,ConditionFlag.Unconscious))
        {EndGear("角色或登录状态已改变。");return;}
        if(transfer==null && (job.Step is GearStep.Inn or GearStep.Travel || job.Zone!=0 && (changingArea || job.Zone!=client.TerritoryType)))
        {EndGear("意外切换地图，已停止处理。");return;}
        if(now>=job.Deadline)
        {
            if(job.Reopen is {} reopen && job.Step is GearStep.Reopen or GearStep.LoadCabinet)
            {
                log.Warning($"CrossSort 开箱后等柜超时 · 尝试 {reopen.Attempts} · 有响应 {reopen.Responded} · {job.Message}");
                EndGear($"箱子已打开，{job.Storage?.PendingPieces??order.Outputs.Length} 件待收纳装备未提交。收藏柜未就绪，请检查游戏窗口。");return;
            }
            if(job.Step==GearStep.LoadCabinet && job.CabinetPrompt.Pending)
            {
                log.Warning($"CrossSort 等待开柜超时 · 菜单 {Visible("SelectString")} · 窗口 {Visible("Cabinet")} · {BlockingReason()}");
                EndGear("收藏柜没有弹出放入菜单，请检查遮挡或其他交互。未重复开柜。");return;
            }
            if(job.Step==GearStep.Opening){EndGear(CofferTimeout(job));return;}
            EndGear(job.Approval is {Approved:false}?"二次确认超时，本次操作已取消。":job.Message+" 超时，未重试。");
            return;
        }
        if(transfer is {} leg)
        {
            var presence=leg.Check(now,who,client.TerritoryType,changingArea || objects.LocalPlayer==null);
            if(presence==MapPresence.Invalid)
            {EndGear($"未能核实角色或当前地图 {client.TerritoryType} 与预定路线 {leg.From} → {leg.To}。");return;}
            if(presence==MapPresence.Loading)
            {
                job.ArrivedAt=0;
                if(job.Step==GearStep.Inn && (changingArea || client.TerritoryType==leg.To))
                {
                    job.InnLoading=true;
                    job.Message="正在进入客房，等待地图加载";
                }
                return;
            }
            if(job.Step==GearStep.Inn)PollInn(job,now);
            else PollHop(job,now);
            return;
        }
        if(changingArea && job.Following){EndGear("步行途中意外切换地图。");return;}
        if(changingArea || objects.LocalPlayer==null)return;
        if(PollWalk(job,now))
        {
            // A previously authorized coffer still needs receipt checks while
            // moving. Never start a new one during planning, pause or a jump.
            if(job.WalkingBox!=null)WalkingBoxSettled(job,now);
            else if(job.Route is {Moving:true} && job.JumpStarted==null &&
                job.Step==GearStep.Locate && (cabinet || job.Inn!=null) &&
                job.Zone==client.TerritoryType && RideState()==MountPhase.Off)
                TryWalkingBox(job,now);
            return;
        }
        if(job.Dresser is {} dresser && PollDresser(job,dresser,now))return;
        if(job.Step==GearStep.NextPickup){PollNextPickup(job,now);return;}
        if(job.Repair is {} repair){PollRepairs(job,repair,now);return;}
        if((job.Approval!=null || job.Sequence!=null && job.Step==GearStep.Enable) && job.Step!=GearStep.Verify &&
           (gui.GameUiHidden || client.IsGPosing || BellOpen() || UnsafeWindow() ||
            Visible("InventoryBuddy") || Visible("Request") || Visible("JournalResult") ||
            job.Step!=GearStep.Store && BlockingReason()!=""))
        {EndGear("确认期间出现其他交互。");return;}
        if(job.Step==GearStep.Issue){PollIssue(job,now);return;}
        if(job.Step==GearStep.HandIn)
        {
            if(order.HandInVerified(Accepted(order.Leve!.Id),SingleGear(target.Id,true,false)!=null))
            {
                if(job.Sequence is not {} runLeves){EndGear("");return;}
                bool more=runLeves.Complete(order,false,false);
                if(!ReleaseDelivery(job)){EndGear("请检查 DR 模块状态。");return;}
                if(!more){EndGear("");return;}
                gearJob=new(runLeves.Current.Order,job.Owner){Sequence=runLeves,Trip=job.Trip,Next=now+1200};
                return;
            }
            if(Visible("JournalResult"))
            {
                var leve=AgentLeveQuest.Instance();
                if(leve!=null && leve->LeveRowId!=0 && leve->LeveRowId!=order.Leve.Id)
                {EndGear("理符结果与所选任务不符。");return;}
            }
            if(Visible("SelectYesno"))job.Message="请核对游戏确认框，插件不会代选「是」。";
            return;
        }
        if(job.Step==GearStep.Verify)
        {
            var expected=order.Outputs[job.Stored];
            var registered=InCabinet(expected.Cabinet!);
            var live=SingleGear(expected.Id,true,false);
            if(!order.StoredVerified(job.Stored,registered,live!=null))
            {
                if(!job.DurabilityRejected)return;
                GearPiece? piece=live==null?null:new(expected.Id,(int)live->Container,live->Slot,
                    live->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality),live->CrafterContentId,
                    live->GetCondition(),live->SpiritbondOrCollectability);
                if(CabinetDurability.CanDeferRejected(registered,job.StorePiece,piece))
                    DeferCabinet(job,expected.Id,piece!.Value.Condition);
                else EndGear("游戏报告耐久不足，但无法核对「"+expected.Name+"」的实际状态，未重复提交。");
                return;
            }
            cabinetRepairs.Remove(expected.Id);
            RememberStored(expected.Id);
            job.Dresser?.Deposited.Add(expected.Id);
            if(++job.Stored==order.Outputs.Length){NextCabinet(job,false);return;}
            job.Enter(GearStep.Store,"继续收纳");return;
        }
        if(job.Step==GearStep.Store)
        {
            if(!CabinetOpen() || UnsafeWindow())throw new InvalidOperationException("收藏柜已关闭或有其他弹窗。");
            if(CofferInventoryBusy()){job.Message="等待上一件库存操作完成";return;}
            var item=order.Outputs[job.Stored];
            if(!AuthorizeGear(job,GearAction.Store,now))return;
            if(job.StorePiece is not {} piece || piece.Id!=item.Id)throw new InvalidOperationException("待收纳装备已改变。");
            var present=InCabinet(item.Cabinet!);
            if(present==true && job.Storage is {CachedWave:true,Depositing:true})
            {
                RememberStored(item.Id);
                job.Duplicates++;
                job.StorePiece=null;
                log.Information($"CrossSort 缓存与实况不符 · {item.Name} 已收录，保留在身上");
                if(++job.Stored==order.Outputs.Length){NextCabinet(job,false);return;}
                job.Enter(GearStep.Store,"已收录，保留「"+item.Name+"」，继续核对下一件");
                return;
            }
            if(present!=false)throw new InvalidOperationException("无法确认装备尚未收录。");
            if(CabinetDurability.NeedsRepair(piece.Condition))
            {
                DeferCabinet(job,piece.Id,piece.Condition);return;
            }
            job.DurabilityRejected=false;
            job.Enter(GearStep.Verify,"正在核对收藏柜 · "+item.Name,10);
            log.Information($"CrossSort 请求收纳 #{piece.Id} · 实读耐久 {piece.Condition}/{CabinetDurability.Full}");
            if(!UIState.Instance()->Cabinet.StoreCabinetItem(item.Cabinet!.Row))
                EndGear($"游戏未接受「{item.Name}」收纳请求，实读耐久 {CabinetDurability.Percent(piece.Condition)}%，未重试。");
            return;
        }
        if(job.Step==GearStep.Reopen)
        {
            if(!CabinetOpen()){PollCofferReopen(job,now);return;}
            job.Enter(GearStep.LoadCabinet,"已检测到收藏柜，正在复核");
        }
        if(job.Step==GearStep.Locate && job.WalkingBox!=null && !WalkingBoxSettled(job,now))return;
        if(job.Step==GearStep.Locate && cabinet && CabinetOpen())
        {
            StopGearPath(job);
            if(job.Storage is {CachedWave:true,PendingCount:>0})job.Opened=true;
        }
        if(job.Step==GearStep.Locate && cabinet && Ready("CabinetWithdraw")!=null)
        {job.Message="请先关闭取出道具窗口，关闭后自动继续。";return;}
        if(job.Step==GearStep.LoadCabinet || job.Step==GearStep.Locate && cabinet && CabinetOpen())
        {
            if(Ready("CabinetWithdraw")!=null)
                throw new InvalidOperationException("当前是取出道具窗口，请关闭后重试。");
            if(job.Step==GearStep.LoadCabinet && Visible("SelectString"))
            {
                PollCabinetPrompt(job,now);
                return;
            }
            if(!CabinetOpen())
            {
                if(job.Reopen!=null && job.CabinetPrompt.Pending)PollCofferReopen(job,now);
                return;
            }
            job.CabinetPrompt.Disarm();
            if(cabinetCache!=null && (!watchingCabinet || !cabinetReady) && cabinetWarning=="")
            {job.Message="等待收藏柜收录状态连续两次读取一致";return;}
            if(job.Dresser is {WaitingForCabinet:true} check){FinishDresserInspection(job,check,now);return;}
            if(job.Opened && job.Storage is {Depositing:false,PendingCount:>0} stagedBoxes)
            {
                CheckCofferBatch(stagedBoxes);
                if(stagedBoxes.Plan.Lines.Skip(stagedBoxes.Index).Take(stagedBoxes.PendingCount)
                    .Any(o=>o.Outputs.Any(x=>InCabinet(x.Cabinet!)==null)))
                {job.Message="等待本批所有装备的收藏柜收录状态";return;}
                stagedBoxes.BeginDeposit();
                log.Information($"CrossSort 第 {stagedBoxes.Wave} 批统一收纳 · {stagedBoxes.PendingCount} 箱 · {stagedBoxes.PendingPieces} 件");
                StartQueuedDeposit(job,stagedBoxes);
                return;
            }
            if(InCabinet(target.Cabinet!)==null){job.Message="收藏柜已打开，等待收录数据";return;}
            if(job.Storage!=null && !job.Opened && order.Outputs.Any(x=>InCabinet(x.Cabinet!)==true))
            {NextCabinet(job,true);return;}
            if(job.Storage is not {CachedWave:true,Depositing:true} && order.Outputs.Any(x=>InCabinet(x.Cabinet!)!=false))
                throw new InvalidOperationException(job.Opened?"实况已有目标装备，本箱产物保留在身上。":"收藏柜已收录目标装备。");
            job.Zone=client.TerritoryType;job.CabinetChecked=true;
            if(job.Storage is {} current && !job.Opened && !current.Bind(BatchPiece(order.Item.Id,!order.Source.Box)))
                throw new InvalidOperationException("来源物品已移动。");
            if(order.Source.Box && !job.Opened)
            {
                if(CofferInventoryBusy()){job.Message="等待库存同步后再关柜";return;}
                CheckGearStart(order,true);
                var agent=AgentCabinet.Instance();
                var window=Ready("Cabinet");
                if(agent==null || window==null || !agent->IsAgentActive() || window->Id==0 || agent->GetAddonId()!=window->Id)
                    throw new InvalidOperationException("无法确认存入窗口，未继续开箱。");
                if(job.Storage is {} boxes)
                {
                    boxes.CheckWindow(o=>o.Outputs.All(x=>InCabinet(x.Cabinet!)==false) &&
                        boxes.Bind(BatchPiece(o.Item.Id,false)));
                    log.Information($"CrossSort 第 {boxes.Wave} 批 · 已核实未收藏的连续箱子，按实时空位开箱");
                }
                agent->Hide();
                job.Use.Closing(now);
                job.Enter(GearStep.Prepare,"等待收藏柜交互结束，再核对开箱状态",25);
            }
            else job.Enter(GearStep.Store,"正在核对待收纳装备");
            return;
        }
        if(job.Step==GearStep.Opening)
        {
            if(!CofferVerified(job,job,now))return;
            if(cabinet)
            {
                job.CofferContents=ReadCofferContents(order);
                job.Storage?.Received(order,job.CofferContents);
                job.Opened=true;
                job.Arrival.Reset();
                job.Reopen=new(now);
                job.Enter(GearStep.Reopen,"产物已核对，等待动作结束并检查背包空位",25);
                log.Information($"CrossSort 开箱 #{order.Item.Id} · 核实 {order.Outputs.Length} 件，等待可交互");
                return;
            }
            if(job.Sequence!=null)job.BatchResult=BatchPiece(target.Id,true);
            job.Opened=true;
            job.Enter(GearStep.Deliver,"产物已核对，准备交纳");
            return;
        }
        if(job.Step==GearStep.Prepare && cabinet && job.CabinetChecked && order.Source.Box &&
           !CofferReady(job,now))return;
        if(BellOpen()) {job.Message="等待退出雇员交互";return;}
        if(Visible("InventoryBuddy"))
        {
            if(!job.ClosedBird && (order.From.Key=="bird" || job.Storage?.Plan.Pickup?.Visits.Any(x=>x.Key=="bird")==true))
            {
                var module=AgentModule.Instance();
                var bird=module==null?null:module->GetAgentByInternalId(AgentId.InventoryBuddy);
                if(bird!=null && bird->IsAgentActive()){job.ClosedBird=true;bird->Hide();}
            }
            else job.Message="请先关闭鸟包。";
            return;
        }
        string block=BlockingReason();
        bool dialog=UnsafeWindow() || Visible("Request") || Visible("JournalResult");
        if(block!="" || dialog)
        {
            if(job.Walking!=GearNavigation.Manual || job.Borrowed.Count!=0)
                throw new InvalidOperationException(dialog?"出现其他操作窗口，已停止。":block+"，已停止。");
            return;
        }
        if(job.Step==GearStep.Locate)
        {
            if(job.Storage is {} storage && job.BatchSource==null)
            {
                foreach(var row in storage.Plan.Lines.Skip(storage.Index))
                {
                    var piece=BatchPiece(row.Item.Id,!row.Source.Box);
                    if(!storage.Bind(piece))throw new InvalidOperationException("待收纳物品或格位发生变化。");
                    if(row==storage.Current)job.BatchSource=piece;
                }
            }
            if(job.Dresser?.WaitingForCabinet!=true && order.Leve==null && !order.Source.Box)
            {
                var direct=SingleGear(order.Item.Id,true);
                if(direct!=null && CabinetDurability.NeedsRepair(direct->GetCondition()))
                {
                    DeferCabinet(job,order.Item.Id,direct->GetCondition());return;
                }
            }
            if(job.Sequence is {} queue)
            {
                if(Allowances()!=queue.Expected){EndGear("受理限额已变化，请重新规划。");return;}
                if(job.BatchSource==null)
                {
                    foreach(var line in queue.Plan.Lines.Skip(queue.Index))
                    {
                        var box=BatchPiece(line.Order.Item.Id,false);
                        if(!queue.Bind(box))throw new InvalidOperationException("待处理箱子或位置已变化。");
                        if(line==queue.Current)job.BatchSource=box;
                    }
                }
            }
            if(dest!=null && client.TerritoryType!=dest.Territory)
            {
                BeginHop(job,dest,now);return;
            }
            if(!AtGearActor(job,out var actor))
            {
                job.Arrival.Reset();
                if(actor==null && dest==null)
                {
                    job.Message="等待当前地图的收藏柜加载。";return;
                }
                job.Zone=client.TerritoryType;
                if(job.Inn!=null && actor!=null && job.Endpoint.Stopped &&
                   job.Desk.Last is {} point && Vector3.DistanceSquared(actor.Position,point)>9f)
                {
                    StopGearPath(job);job.Next=now+500;return;
                }
                ApproachGear(job,actor?.Position??dest!.Position,dest?.Name??"收藏柜",actor!=null);
                return;
            }
            StopGearPath(job);
            if(!job.Arrival.Settled(actor!.GameObjectId,objects.LocalPlayer.Position,now))
            {
                job.Message="已靠近"+(dest?.Name??"收藏柜")+"，等待站稳";return;
            }
            job.Zone=client.TerritoryType;job.Actor=actor.GameObjectId;
            if(cabinet && job.Storage is {CachedWave:true,PendingCount:>0} arrived)
            {
                ReturnToCabinet(job,arrived,now,false);return;
            }
            job.Enter(GearStep.Prepare,"到达目标，核对装备");
            return;
        }
        if(!AtGearActor(job,out _))throw new InvalidOperationException("目标已不在交互范围内。");
        if(job.Step==GearStep.Prepare)
        {
            if(job.Sequence is {NeedsIssue:true}){StartIssue(job);return;}
            if(job.Inn!=null)
            {
                if(job.Storage is {CachedWave:true,PendingCount:>0} carried)CheckCofferBatch(carried);
                else CheckGearStart(order,true);
                StartInn(job);return;
            }
            if(cabinet && !job.CabinetChecked)
            {
                if(!job.CacheOpening && job.Storage is {} initial)BeginEarlyWave(initial);
                if(!job.CacheOpening){InteractGear(job,true);return;}
                if(!CachedBox(order) || order.Outputs.Any(x=>InCabinet(x.Cabinet!)==true))
                {
                    if(job.Storage is {PendingCount:>0} pending){ReturnToCabinet(job,pending,now);return;}
                    if(job.Approval!=null)throw new InvalidOperationException("收藏柜缓存已变化，未开箱。");
                    job.AllowCachedBox=false;
                    InteractGear(job,true);return;
                }
            }
            CheckGearStart(order,true);
            if(!order.Source.Box){job.Enter(GearStep.Deliver,"核对交纳物品");return;}
            if(job.Storage is {PendingCount:>0} outstanding && CabinetBatch.NeedsSwitch(order,CurrentJob()))
            {
                ReturnToCabinet(job,outstanding,now);
                return;
            }
            if(!ChangeGear(job,target.OpeningJob))return;
            // Only a live-checked cabinet already passed the guard above.
            // Leve coffers also need the action and inventory to be idle.
            if((!cabinet || !job.CabinetChecked) && !CofferReady(job,now))return;
            var bag=Read(Bag,140);
            if(bag==null || !Ordered("bag") || SorterBusy("bag"))
            {
                if(job.Approval!=null)throw new InvalidOperationException("背包格位正在变化。");
                return;
            }
            int slot=Array.FindIndex(bag,x=>x==order.Item);
            if(slot<0)throw new InvalidOperationException("待开箱子已变化。");
            if(bag.Count(x=>x==null)<CabinetBatch.Required(order))
            {
                if(job.Storage is {PendingCount:>0} waiting)
                {
                    ReturnToCabinet(job,waiting,now);return;
                }
                throw new InvalidOperationException("当前背包空位不足，未开箱。");
            }
            if(job.Storage is {PendingCount:>0} previous)CheckCofferBatch(previous);
            SendCoffer(job,slot,now);
            return;
        }
        if(cabinet)throw new InvalidOperationException("收藏柜阶段异常，未重复发送交互。");
        CheckDelivery(order);
        if(!ChangeGear(job,order.Leve!.Crafter))return;
        if(!AuthorizeGear(job,GearAction.HandIn,now))return;
        if(job.Step==GearStep.Deliver)job.Enter(GearStep.Enable,"正在准备 DR 单次交纳",8);
        if(PrepareDelivery(job))
        {
            if(!AuthorizeGear(job,GearAction.HandIn,Environment.TickCount64))return;
            job.Approval=null;
            InteractGear(job,false);
        }
    }
}
