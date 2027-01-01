using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using Lumina.Excel.Sheets;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly IObjectTable objects;
    private readonly IFramework framework;
    private readonly BellSession bellSession=new();
    private long nextBellPoll;
    private string? localBellName;
    private bool bellFault;

    private readonly NavigationRun bellWalk=new();
    private bool allowBellWalk;
    private ulong walkBellId;

    private void StopBellWalk()
    {
        bellStepCheck=null;
        bellStepGoal=null;
        walkBellId=0;
        try { StopGearPath(bellWalk); }
        catch(Exception ex){log.Warning(ex,"CrossSort 停止雇员铃寻路失败，请检查移动状态。");}
    }

    private void StopBell(string reason="")
    {
        if(reason!="" && bellSession.Pending)log.Warning("CrossSort 找铃停止 · "+reason);
        bellMount.Reset();mountStatus="";
        ClearBellRoute();
        StopBellWalk();bellWalk.Arrival.Reset();bellSession.Stop(reason);
    }

    private void StartBell(bool walk=true)
    {
        // A confirmed inventory tour may acquire its own bell, including
        // after a transfer. A separate button must not start a second task.
        if(tour?.Running!=true && NewTaskBlocked)return;
        if(demo || !opened || error!="" || BellOpen()) return;
        if(!bellSession.Pending){ClearBellRoute();bellWalk.Arrival.Reset();bellMount.Reset();mountStatus="";}
        allowBellWalk=walk;
        bellFault=false;
        nextRead=nextBellPoll=0;
        bellSession.Start(Environment.TickCount64,client.IsLoggedIn?player.ContentId:0,client.TerritoryType);
    }

    private void OpenWithBell()
    {
        if(Running) return;
        if(demo) Reset(false);
        Open();
        Refresh();
        if(!requiresRead && !MissingScope)section=0;
        else StartTour(false);
    }

    private string BlockingReason(bool prepareMount=false)=>ActivityBlock(prepareMount,out _);

    // A jump must still block every action. A path already in progress can
    // survive it only if no other player or dialogue condition is blocking.
    private string ActivityBlock(bool prepareMount,out bool jumpOnly)
    {
        jumpOnly=false;
        if(condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))
            return "正在切换场景";
        var ride=RideState();
        if(client.IsGPosing || gui.GameUiHidden || client.IsPvP ||
           condition.Any(ConditionFlag.InCombat,ConditionFlag.Unconscious,ConditionFlag.WatchingCutscene,
               ConditionFlag.WatchingCutscene78,ConditionFlag.OccupiedInCutSceneEvent,
               ConditionFlag.Occupied,ConditionFlag.Occupied30,ConditionFlag.Occupied33,
               ConditionFlag.Occupied38,ConditionFlag.Occupied39,ConditionFlag.OccupiedInEvent,
               ConditionFlag.OccupiedInQuestEvent,ConditionFlag.TradeOpen,
               ConditionFlag.Crafting,ConditionFlag.Gathering,ConditionFlag.Fishing,
               ConditionFlag.UsingHousingFunctions,ConditionFlag.Performing,ConditionFlag.MeldingMateria) ||
           condition[ConditionFlag.Casting] && !(prepareMount && condition.Any(ConditionFlag.Mounting,ConditionFlag.Mounting71)))
            return "角色忙碌，请先结束当前操作";
        if(!prepareMount && ride!=MountPhase.Off)return "请先落地并下坐骑";
        if(Visible("SelectYesno") || Visible("SelectString") || Visible("Talk") || Visible("SelectIconString"))
            return "请先关闭当前对话";
        jumpOnly=condition.Any(ConditionFlag.Jumping,ConditionFlag.Jumping61) && (!prepareMount || ride==MountPhase.Off);
        return jumpOnly?"角色正在跳跃，请等待落地":"";
    }

    private bool BellOpen()=>condition[ConditionFlag.OccupiedSummoningBell] ||
        Visible("RetainerList") || Visible("InventoryRetainer") || Visible("InventoryRetainerLarge");

    private void PollBells(IFramework _)
    {
        // Expire the caller's lease before inventory or navigation can advance,
        // even when the plugin window or the caller's UI is not drawing.
        if(spaceRequest is {Active:true} task && (!Running || !SpaceSafe(task)))
        {
            EndTour("腾空已停止，角色、区域或轮询状态发生变化。");
            return;
        }
        if(repairUntil!=0)
        {
            try{PollRepairWindow();}
            catch(Exception ex){repairUntil=0;repairNotice="修理窗口不可用。";log.Warning(ex,"CrossSort 打开修理窗口失败");}
        }
        if(gearJob is {} gear)
        {
            try{PollGear(gear,Environment.TickCount64);}
            catch(Exception ex)
            {
                log.Warning(ex,"CrossSort 装备处理停止");
                EndGear(ex is InvalidOperationException?ex.Message:"依赖或游戏接口不可用，详情见 /xllog。");
            }
            return;
        }
        if(previewRead is {} read && (!client.IsLoggedIn || player.ContentId!=read.Owner ||
           client.TerritoryType!=read.Zone || condition.Any(ConditionFlag.BetweenAreas,
               ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut)))previewRead=null;
        if(!opened || demo || !client.IsLoggedIn || error!="")
        {
            if(Running) EndTour("读取已停止。");
            StopBell();return;
        }
        var now=Environment.TickCount64;
        try
        {
            if(listing is {Confirmed:true} sale && tour==null)
            {
                if(saleBird!=null)PollSaleBird(sale,now);
                else if(sale.BeforeBird)WaitSaleBird(sale,now);
                else EndTour("上架流程已失去当前步骤。");
                return;
            }
            if(SpaceBird is {} current && !WatchSpaceBird(current))
            {EndTour("鸟包已关闭或被替换，已停止腾空。");return;}
            if(bellTransit is {} trip){PollBellTravel(trip,now);return;}
            if(run is {Recovering:true} recovering && PollRecovery(recovering,now))return;
            if(gate!=null){PollWindow(now,gate);return;}
            if(run is {Executing:true} job && tour==null){LocalTransfers(now,job);return;}
            if(!Running)WarmBagRows(now);
            if(now>=nextBellPoll && !bellFault)
            {
                nextBellPoll=now+(bellSession.Pending || Running?200:750);
                try { CheckBells(now); }
                finally { if(!bellSession.Searching)StopBellWalk(); }
            }
            if(Running && bellTransit==null) PollTour(now);
        }
        catch(InventoryDriftException ex) when(run is {Executing:true} active)
        {
            RecoverOrStop(active,ex.Message);
        }
        catch(Exception ex)
        {
            if(run!=null)
            {
                log.Error(ex,"CrossSort 整理中止");
                EndTour(ex is InvalidOperationException?ex.Message:"库存操作异常，请查看 /xllog。");
                return;
            }
            bellFault=true;
            // Publishing a completed read releases the tour before constructing
            // the transfer route. A failed replan must release its lease too.
            if(listing!=null || gate!=null || tour!=null || spaceRequest is {Active:true})
                EndTour(ex is InvalidOperationException?ex.Message:"自动读取失败，请查看 /xllog 中的 CrossSort 记录。");
            else StopBell("检测雇员铃失败，请查看 /xllog 中的 CrossSort 记录。");
            log.Error(ex,"CrossSort 雇员铃交互失败");
        }
    }

    private unsafe void CheckBells(long now)
    {
        ulong who=player.ContentId;
        var zone=client.TerritoryType;
        bool engaged=BellOpen();
        var self=objects.LocalPlayer;
        bool prepare=allowBellWalk && AutoBellWalk && who==character && bellSession.CanPrepare(now,who,zone);
        if(!engaged && (bellWalk.Following || bellWalk.Endpoint.Stopped))
        {
            if(!allowBellWalk || !AutoBellWalk || sortDialog || self==null || self.Address==0 ||
               who!=character || !bellSession.CanFollow(now,who,zone))
            {StopBell("找铃超时或角色、地图、设置已改变，已停止寻路。");return;}
            try
            {
                if(PollWalk(bellWalk,now)){bellSession.Walking(bellWalk.Message);return;}
            }
            catch(InvalidOperationException ex){StopBell(ex.Message);return;}
        }
        var reason=engaged?"":BlockingReason(prepare);
        if(!engaged && reason=="" && bellSession.Pending &&
            (UnsafeWindow() || Visible("Request") || Visible("JournalResult") || Visible("InventoryBuddy") || sortDialog))
            reason="请先关闭其他操作窗口";
        if(self==null || self.Address==0 || who==0)reason="等待角色就绪";
        if(!engaged && reason=="" && prepare && WaitForBellMount(now))return;
        var candidates=new List<BellCandidate>();
        var bells=new List<IGameObject>();
        if(!engaged && reason=="" && self!=null && bellSession.Phase!=BellPhase.Opening)
        {
            localBellName??=data.GetExcelSheet<EObjName>().GetRowOrDefault(2000401)?.Singular.ToString().Trim()??"";
            var events=EventFramework.Instance();
            if(events==null) {StopBell("场景交互尚未就绪。");return;}
            var origin=self.Position;
            foreach(var obj in objects)
            {
                if(obj.ObjectKind is not (ObjectKind.EventObj or ObjectKind.HousingEventObject) ||
                   obj.Address==0 || !BellSession.IsBellName(obj.Name.TextValue,localBellName)) continue;
                float distance=Vector3.Distance(origin,obj.Position);
                bool targetable=obj.IsTargetable;
                bool inRange=targetable && events->CheckInteractRange((NativeObject*)self.Address,
                    (NativeObject*)obj.Address,1,false);
                bool approaching=bellWalk.Following && bellSession.RetryTarget==0;
                candidates.Add(new(bells.Count,distance,targetable,InteractionApproach.InReach(distance,inRange,approaching),
                    inRange,obj.GameObjectId,origin));
                bells.Add(obj);
            }
        }
        bool Settled(int i)
        {
            if(walkBellId!=0 && bells[i].GameObjectId!=walkBellId)
            {
                StopBell("雇员铃目标已改变，未发起交互。");return false;
            }
            var target=bells[i];
            var selection=TargetSystem.Instance();
            if(selection==null || target.Address==0){StopBellWalk();return false;}
            var obj=(NativeObject*)target.Address;
            var current=selection->GetTargetObject();
            bool retry=bellSession.RetryTarget!=0;
            if(retry && (!CanStepAtBell || current!=null && current!=obj))
            {
                StopBell("开铃目标或自动寻路设置已改变，已停止重试。");return false;
            }
            if(!retry)StopBellWalk();
            if(!ActionIdle() || retry && (InventoryConflict(false)!="" || now-Interlocked.Read(ref lastInventoryChange)<1000))
            {StopBellWalk();bellWalk.Arrival.Reset();return false;}
            var position=candidates[i].PlayerPosition;
            if(retry && FinishingBellStep(now,position))return false;
            if(retry && OtherRouteActive()){bellWalk.Arrival.Reset();return false;}
            if(!bellWalk.Arrival.Settled(target.GameObjectId,position,now))return false;
            switch(bellSession.Focus.Check(now,target.GameObjectId,current==obj,retry,
                current!=null && current!=obj))
            {
                case FocusStep.Select:selection->SetHardTarget(obj);return false;
                case FocusStep.Wait:return false;
                case FocusStep.Ready:return !retry || !WaitForBellStepCheck(target.GameObjectId,position);
                default:StopBell("未能确认原雇员铃目标或已切换目标，已停止开铃。");return false;
            }
        }
        var before=bellSession.Phase;
        bool occupiedOnly=engaged && bellSession.AwaitingReply && !Visible("RetainerList") &&
            !Visible("InventoryRetainer") && !Visible("InventoryRetainerLarge") && !Visible("Talk") &&
            !Visible("SelectString") && !Visible("RetainerTaskAsk") && !Visible("RetainerTaskResult") &&
            !Visible("RetainerTaskList") && !Visible("RetainerTaskSupply");
        int chosen=bellSession.Step(now,who,zone,engaged,reason,candidates,Settled,CanStepAtBell,occupiedOnly,
            i=>StepAtBell(candidates[i].Id,candidates[i].PlayerPosition,bells[i].Position));
        if(occupiedOnly && bellSession.Searching)
        {
            StopBellWalk();bellWalk.Arrival.Reset();return;
        }
        if(before==BellPhase.Opening && bellSession.Searching)
        {
            bellWalk.Arrival.Reset();bellSession.Focus.Reset();
            log.Warning("CrossSort "+bellSession.Message);
            return;
        }
        if(bellSession.Searching && bellSession.RetryTarget!=0)
        {
            if(bellStepCheck!=null)bellSession.Walking("核对雇员铃附近的落脚点…");
            else if(bellWalk.Walking!=GearNavigation.Manual)bellSession.Walking("正在挪动一步，站稳后重试开铃…");
            return;
        }
        if(before is BellPhase.Opening or BellPhase.Searching && bellSession.Phase==BellPhase.Engaged)
            log.Information($"CrossSort 雇员铃已响应 · 名单={Visible("RetainerList")} · 交互标记={condition[ConditionFlag.OccupiedSummoningBell]} · 读取任务={tour!=null}");
        if(before!=BellPhase.Stopped && bellSession.Phase==BellPhase.Stopped)
            log.Warning("CrossSort 找铃停止 · "+bellSession.Message);
        int index=bellSession.ApproachIndex;
        if(bellSession.Searching && index<0 && bells.Count==0 && walkBellId==0 && allowBellWalk &&
           settings.WalkToBell && settings.GearPath!=GearNavigation.Manual && self!=null)
        {
            SeekBell(now,zone,self.Position);
            return;
        }
        if(bellWaypoint!=null && bells.Count!=0)
        {
            StopBellWalk();bellWaypoint=null;
        }
        if(bellSession.Searching && index>=0)
        {
            bellWalk.Arrival.Reset();
            var target=bells[index];
            float distance=candidates[index].Distance;
            if(!allowBellWalk || !settings.WalkToBell || settings.GearPath==GearNavigation.Manual ||
               distance<=InteractionApproach.StopRadius)
            {
                StopBellWalk();
                return;
            }
            if(walkBellId!=0 && target.GameObjectId!=walkBellId)
            {
                StopBell("雇员铃目标发生变化，已停止移动。");return;
            }
            try
            {
                bellWalk.NativeRange=candidates[index].NativeRange;
                ExtendBellApproach(now,zone);
                ApproachGear(bellWalk,target.Position,"雇员铃",true);
                if(bellWalk.Walking!=GearNavigation.Manual)walkBellId=target.GameObjectId;
                bellSession.Walking($"{bellWalk.Message} · {distance:F1} 米");
            }
            catch(InvalidOperationException ex)
            {
                StopBell($"前往雇员铃失败，距目标 {distance:F1} 米。"+ex.Message);
                log.Warning("CrossSort "+bellSession.Message);
            }
            return;
        }
        if(bellSession.Searching && walkBellId!=0)
        {
            StopBell("目标雇员铃已不可用，已停止移动。");return;
        }
        if(chosen<0) return;
        var bell=bells[chosen];
        var targets=TargetSystem.Instance();
        // Dispatch on this same framework update, after rechecking state. Keep line of sight enabled.
        if(targets==null || !bell.IsTargetable || bell.Address==0 || BellOpen() || BlockingReason()!="" ||
           !ActionIdle() || bell.GameObjectId!=candidates[chosen].Id || UnsafeWindow() ||
           targets->GetTargetObject()!=(NativeObject*)bell.Address)
        {
            StopBell("交互状态已改变，本次未开铃。");return;
        }
        ulong result=targets->InteractWithObject((NativeObject*)bell.Address,true);
        if(CurrentMetrics is {} metrics)metrics.Bells++;
        log.Information($"CrossSort 交互雇员铃 · 距离 {candidates[chosen].Distance:F2} 米 · 返回 {result} · 重试={bellSession.RetryTarget!=0} · 读取任务={tour!=null}");
        nextRead=0;
    }
}
