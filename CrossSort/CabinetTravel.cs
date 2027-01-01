using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;
using State=FFXIVClientStructs.FFXIV.Client.Game.UI.UIState;
using NativeObject=FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Enums;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record InnVisit(InnStop Stop,GearDestination Clerk);
    private InnVisit? singleInn;

    private unsafe InnVisit? ChooseInn(uint? afterRepairIn=null)
    {
        uint zone=client.TerritoryType;
        if(afterRepairIn==null && (CabinetOpen() || InnStop.All.Any(x=>x.Room==zone) ||
            objects.Any(x=>x.IsTargetable && x.ObjectKind is ObjectKind.EventObj or ObjectKind.HousingEventObject &&
                x.Name.TextValue=="收藏柜")))return null;
        var state=State.Instance();
        if(state==null || !(state->IsUnlockLinkUnlockedOrQuestCompleted(65665) ||
            state->IsUnlockLinkUnlockedOrQuestCompleted(66005) || state->IsUnlockLinkUnlockedOrQuestCompleted(65856)))
            throw new InvalidOperationException("未核实旅馆解锁，请先完成主线或到可用的收藏柜旁。");
        if(afterRepairIn is {} cityId)
            return InnRoute(InnStop.All.Single(x=>x.City==cityId));
        bool network=settings.LeveTravel is GearTravel.Auto or GearTravel.Lifestream &&
            LifeTravelReady() && LifeNetworkReady() && state->IsAetheryteUnlocked(41);
        var zones=data.GetExcelSheet<TerritoryType>();
        uint region=zones.GetRow(zone).PlaceNameRegion.RowId;
        var map=data.GetExcelSheet<TerritoryTypeTelepo>();
        var origin=map.GetRowOrDefault(zone);
        var inn=InnStop.Choose(zone,TravelFares(),network,
            city=>region!=0 && zones.GetRow(city).PlaceNameRegion.RowId==region,settings.TravelGilLimit,
            city=>InnStop.Distance(origin,map.GetRowOrDefault(city)));
        if(inn==null)throw new InvalidOperationException("未找到可用的主城传送点。请到旅馆所在地图后重新规划。");
        return InnRoute(inn);
    }

    private InnVisit InnRoute(InnStop inn)
    {
        if(data.GetExcelSheet<Warp>().GetRow(inn.Warp).TerritoryType.RowId!=inn.Room ||
           !data.GetExcelSheet<ENpcBase>().GetRow(inn.Npc).ENpcData.Any(x=>x.RowId==inn.Warp))
            throw new InvalidOperationException("无法核对旅馆数据。");
        string name=data.GetExcelSheet<ENpcResident>().GetRow(inn.Npc).Singular.ToString();
        return new(inn,new(inn.Npc,name,inn.City,inn.Position));
    }

    private void ShowInn(InnVisit? inn)
    {
        if(inn==null){Hint("就近使用当前地图的收藏柜。");return;}
        ImGui.TextWrapped($"入住路线    {ZoneLabel(inn.Stop.City)} → {inn.Clerk.Name} → {ZoneLabel(inn.Stop.Room)} → 收藏柜");
        Hint("优先本城，再按预算内传送距离选城。坐标不可比时参考同区域和报价。没有可用寻路时需自行靠近。");
    }

    private unsafe void StartInn(GearJob job)
    {
        var inn=job.Inn!;
        var targets=TargetSystem.Instance();
        if(targets==null || !AtGearActor(job,out var actor) || actor==null || actor.BaseId!=inn.Stop.Npc ||
           job.Zone!=inn.Stop.City || gui.GameUiHidden || Ready("Talk")!=null || Ready("SelectString")!=null)
            throw new InvalidOperationException("无法核实旅馆接待人。");
        var npc=(NativeObject*)actor.Address;
        if(targets->GetTargetObject()!=npc)targets->SetHardTarget(npc);
        if(targets->GetTargetObject()!=npc)throw new InvalidOperationException("未选中旅馆接待人。");
        job.Enter(GearStep.Inn,"与"+inn.Clerk.Name+"对话，准备入住",60);
        targets->InteractWithObject(npc,true);
    }

    private unsafe void PollInn(GearJob job,long now)
    {
        var inn=job.Inn!;
        // A fast dialogue handler can select the entry before we see its
        // menu. The planned room is the receipt, regardless of who clicked.
        if(client.TerritoryType==inn.Stop.Room)
        {
            job.InnLoading=true;
            if(BlockingReason()!="" || UnsafeWindow() || BellOpen() || Visible("Request") || Visible("JournalResult"))
            {job.ArrivedAt=0;return;}
            if(job.ArrivedAt==0){job.ArrivedAt=now;return;}
            if(now-job.ArrivedAt<1000)return;
            log.Information($"CrossSort 入住完成 · {inn.Stop.City} → {inn.Stop.Room} · 本插件选择入住 {job.MenuChosen} · 继续寻找收藏柜");
            job.ArrivedAt=0;job.Zone=inn.Stop.Room;job.Actor=0;job.Inn=null;
            job.InnLoading=false;job.Arrival.Reset();
            job.Enter(GearStep.Locate,"已抵达客房，寻找收藏柜",120);
            return;
        }
        if(client.TerritoryType!=inn.Stop.City)
        {EndGear($"当前地图 {client.TerritoryType} 与预定客房 {inn.Stop.Room} 不符。");return;}
        // The loading flag can clear before the territory ID updates.
        if(job.InnLoading)return;
        if(UnsafeWindow() ||
           Visible("Request") || Visible("JournalResult") || BellOpen())
            throw new InvalidOperationException("旅馆地图或交互状态异常。");
        var menu=Ready("SelectString");
        var talk=Ready("Talk");
        // The client can hide the UI before BetweenAreas starts.
        // Wait for the destination without sending another interaction.
        if(gui.GameUiHidden || menu==null && talk==null)return;
        var targets=TargetSystem.Instance();
        var npc=objects.FirstOrDefault(x=>x.GameObjectId==job.Actor && x.BaseId==inn.Stop.Npc);
        if(targets==null || npc==null || npc.Address==0 || targets->GetTargetObject()!=(NativeObject*)npc.Address)
            throw new InvalidOperationException("旅馆对话目标发生变化。");
        if(menu!=null)
        {
            if(job.MenuChosen)return;
            int index=NamedEntry(menu,inn.Stop.Entry);
            if(index<0)throw new InvalidOperationException("未找到唯一的「"+inn.Stop.Entry+"」选项，请核对旅馆解锁状态。");
            job.MenuChosen=true;job.Message="等待进入"+ZoneLabel(inn.Stop.Room);
            SelectEntry(menu,index);job.Next=now+700;
        }
        else if(++job.TalkCount<=8)AdvanceGreeting(talk);
    }
}
