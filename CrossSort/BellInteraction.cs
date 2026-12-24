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

    private void StartBell()
    {
        if(demo || !opened || error!="" || BellOpen()) return;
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
        else StartTour();
    }

    private string BlockingReason()
    {
        if(condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))
            return "正在切换场景";
        if(client.IsGPosing || gui.GameUiHidden || client.IsPvP ||
           condition.Any(ConditionFlag.InCombat,ConditionFlag.Unconscious,ConditionFlag.WatchingCutscene,
               ConditionFlag.WatchingCutscene78,ConditionFlag.OccupiedInCutSceneEvent,
               ConditionFlag.Occupied,ConditionFlag.Occupied30,ConditionFlag.Occupied33,
               ConditionFlag.Occupied38,ConditionFlag.Occupied39,ConditionFlag.OccupiedInEvent,
               ConditionFlag.OccupiedInQuestEvent,ConditionFlag.TradeOpen,ConditionFlag.Casting,
               ConditionFlag.Crafting,ConditionFlag.Gathering,ConditionFlag.Fishing,ConditionFlag.Jumping,
               ConditionFlag.UsingHousingFunctions,ConditionFlag.Mounted,ConditionFlag.InFlight,
               ConditionFlag.MountOrOrnamentTransition,ConditionFlag.Performing,ConditionFlag.MeldingMateria))
            return "角色忙碌，请先结束当前操作";
        if(Visible("SelectYesno") || Visible("SelectString") || Visible("Talk") || Visible("SelectIconString"))
            return "请先关闭当前对话";
        return "";
    }

    private bool BellOpen()=>condition[ConditionFlag.OccupiedSummoningBell] ||
        Visible("RetainerList") || Visible("InventoryRetainer") || Visible("InventoryRetainerLarge");

    private void PollBells(IFramework _)
    {
        if(previewRead is {} read && (!client.IsLoggedIn || player.ContentId!=read.Owner ||
           client.TerritoryType!=read.Zone || condition.Any(ConditionFlag.BetweenAreas,
               ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut)))previewRead=null;
        if(!opened || demo || !client.IsLoggedIn || error!="")
        {
            if(Running) EndTour("读取已停止。");
            bellSession.Stop();return;
        }
        var now=Environment.TickCount64;
        try
        {
            if(run is {Recovering:true} recovering && PollRecovery(recovering,now))return;
            if(gate!=null){PollWindow(now,gate);return;}
            if(run is {Executing:true} job && tour==null){LocalTransfers(now,job);return;}
            if(!Running)WarmBagRows(now);
            if(now>=nextBellPoll && !bellFault)
            {
                nextBellPoll=now+(bellSession.Pending || Running?200:750);
                CheckBells(now);
            }
            if(Running) PollTour(now);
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
            if(gate!=null || tour!=null) EndTour(ex is InvalidOperationException?ex.Message:"自动读取失败，请查看 /xllog 中的 CrossSort 记录。");
            else bellSession.Stop("检测雇员铃失败，请查看 /xllog 中的 CrossSort 记录。");
            log.Error(ex,"CrossSort 雇员铃交互失败");
        }
    }

    private unsafe void CheckBells(long now)
    {
        ulong who=player.ContentId;
        var zone=client.TerritoryType;
        bool engaged=BellOpen();
        var self=objects.LocalPlayer;
        var reason=engaged?"":BlockingReason();
        if(self==null || self.Address==0 || who==0) reason="等待角色就绪";
        var candidates=new List<BellCandidate>();
        var bells=new List<IGameObject>();
        if(!engaged && reason=="" && self!=null && bellSession.Phase!=BellPhase.Opening)
        {
            localBellName??=data.GetExcelSheet<EObjName>().GetRowOrDefault(2000401)?.Singular.ExtractText().Trim()??"";
            var events=EventFramework.Instance();
            if(events==null) {bellSession.Stop("场景交互尚未就绪。");return;}
            var origin=self.Position;
            foreach(var obj in objects)
            {
                if(obj.ObjectKind is not (ObjectKind.EventObj or ObjectKind.HousingEventObject) ||
                   obj.Address==0 || !BellSession.IsBellName(obj.Name.TextValue,localBellName)) continue;
                float distance=Vector3.Distance(origin,obj.Position);
                bool targetable=obj.IsTargetable;
                bool inRange=targetable && events->CheckInteractRange((NativeObject*)self.Address,
                    (NativeObject*)obj.Address,1,false);
                candidates.Add(new(bells.Count,distance,targetable,inRange));
                bells.Add(obj);
            }
        }
        int chosen=bellSession.Step(now,who,zone,engaged,reason,candidates);
        if(chosen<0) return;
        var bell=bells[chosen];
        var targets=TargetSystem.Instance();
        // Dispatch on this same framework update, after rechecking state. Keep line of sight enabled.
        if(targets==null || !bell.IsTargetable || bell.Address==0 || BellOpen() || BlockingReason()!="")
        {
            bellSession.Stop("交互状态已改变，本次未开铃。");return;
        }
        targets->InteractWithObject((NativeObject*)bell.Address,true);
        nextRead=0;
    }
}
