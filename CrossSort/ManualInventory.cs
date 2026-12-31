using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin.Services;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly ManualWatch manual;
    private int inventoryPulse;
    private long lastInventoryChange;
    private long manualRetry;
    private string manualStatus="";
    private Stack?[]? priorManualBag;
    private sealed record DepositSuggestion(ulong Owner,uint Id,bool Hq,string Key,long Until);
    private DepositSuggestion? suggestion;
    private void ClearSuggestion(){suggestion=null;priorManualBag=null;}
    private bool HasSuggestion=>suggestion is {} s && settings.SuggestPreferences && !demo &&
        s.Owner==character && character==player.ContentId && Environment.TickCount64<s.Until;

    private void DrawSuggestion()
    {
        if(suggestion is not {} s)return;
        int group=HomeGroup(settings.Classify(Info(s.Id),s.Hq));
        bool show=ImGui.Begin("跨仓整理 · 记住去向###CrossSortRemember",ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoCollapse);
        try
        {
            if(!show)return;
            ImGui.TextColored(Gold,Name(s.Id)+"  →  "+SpaceLabel(s.Key));
            ImGui.TextDisabled("以后优先存到这里？");
            if(Button("仅此物品"))SaveHome([s.Id],s.Key);
            if(settings.HomeFor(s.Id)==null && settings.Classes.ContainsKey(group) && settings.PrimaryOf(group)!=s.Key)
            {
                Same();if(Button("同类 · "+settings.GroupName(group)))SaveGroupHome(group,s.Key);
            }
            Same();if(Button("忽略"))suggestion=null;
        }
        finally{ImGui.End();}
    }

    private void OnInventoryChange(IReadOnlyCollection<InventoryEventArgs> events)
    {
        Interlocked.Exchange(ref lastInventoryChange,Environment.TickCount64);
        Interlocked.Exchange(ref inventoryPulse,1);
    }

    private void PollManual(IFramework _)
    {
        bool changed=Interlocked.Exchange(ref inventoryPulse,0)!=0;
        ObserveCabinet(changed);
        ObserveDresser();
        if(!demo && character!=0 && character==player.ContentId && client.IsLoggedIn &&
           !condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))
            UpdateBirdCapacity();
        if(Running || demo || character==0 || !client.IsLoggedIn || character!=player.ContentId ||
            condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))
        {
            journalBag.Clear();manual.Clear();manualStatus="";ClearSuggestion();
            if(collectionEquipment.Observe(null,null))galleryIndex=null;
            dutyObservation.Reset();
            nextCollectionPoll=0;
            return;
        }
        long now=Environment.TickCount64;
        if(now<manualRetry)return;
        JournalPulse(changed,now);
        CollectionPulse(now);
        try {ObserveWarehouse(now,changed);}
        catch(Exception ex)
        {
            manual.Clear();manualStatus="";
            manualRetry=now+5000;
            log.Warning(ex,"CrossSort 手动存取同步暂缓，保留上次库存。");
        }
    }

    private unsafe void ObserveWarehouse(long now,bool changed)
    {
        bool bird=Visible("InventoryBuddy");
        bool employee=Visible("InventoryRetainer") || Visible("InventoryRetainerLarge");
        if(!bird && !employee && manual.Key==null)return;
        if(bird && employee){manual.Clear();manualStatus="";return;}
        bool saddle=bird || !employee && manual.Key=="bird";
        string key="bird",name="陆行鸟鞍囊";
        var rm=RetainerManager.Instance();
        var active=saddle || rm==null || !rm->IsReady?null:rm->GetActiveRetainer();
        if(!saddle)
        {
            if(!condition[ConditionFlag.OccupiedSummoningBell] || Visible("RetainerList") ||
               active==null || !active->Available || active->RetainerId==0 ||
               rm->LastSelectedRetainerId!=active->RetainerId || string.IsNullOrWhiteSpace(active->NameString))
            {manual.Clear();manualStatus="";return;}
            key=active->RetainerId.ToString();name=active->NameString;
        }
        if(!manual.Due(bird || employee?key:null,now,changed))
        {
            if(manual.Key==null)manualStatus="";
            return;
        }
        if(manual.Key!=key){manual.Clear();manualStatus="";return;}
        var manager=InventoryManager.Instance();
        if(manager==null || SorterBusy(key)){manual.Observe(now,null);if(saddle)manualStatus=BirdWaiting;return;}
        foreach(ref var op in manager->PendingOperations)
            if(!op.IsEmpty){manual.Observe(now,null);return;}
        var slots=saddle?ReadSaddle():Read(RetainerPages,175);
        if(!Ordered(key) || !saddle && (!RetainerInventoryOwner(rm,key,name) ||
            slots?.Count(x=>x!=null)!=active->ItemCount))
            slots=null;
        if(!manual.Observe(now,slots,saddle?null:displayOrders.GetValueOrDefault(key)) || slots==null)
        {manualStatus=saddle?BirdWaiting:"正在核对"+name+"的库存";return;}

        if(!saddle)
        {
            var names=ReadRoster(rm);
            if(names==null || names.GetValueOrDefault(key)!=name){manual.Clear();return;}
            PublishRoster(names);
        }
        bool update=!stores.TryGetValue(key,out var old) || !old.Slots.SequenceEqual(slots) || old.Name!=name;
        if(!settings.SuggestPreferences || native!=null || sortDialog || !bird && !employee)
            priorManualBag=null;
        else if(manual.First || update || priorManualBag==null)
        {
            var bag=Read(Bag,140);
            if(manual.First || update)suggestion=null;
            if(!manual.First && update && old!=null && priorManualBag!=null && bag!=null &&
               ManualWatch.Deposited(priorManualBag,bag,old.Slots,slots) is {} item &&
               !settings.NoBag.Contains(item.Id) && !settings.Rules.ContainsKey(item.Id) &&
               settings.HomeFor(item.Id)!=key && (settings.HomeFor(item.Id)!=null ||
               !settings.Assigned(settings.Classify(Info(item.Id),item.Hq),key)))
                suggestion=new(character,item.Id,item.Hq,key,now+15000);
            priorManualBag=bag;
        }
        if(update){previewRead=null;nextRead=0;}
        Remember(key,name,slots,manual.First?DateTime.Now:null);
        if(update || manual.First || manualStatus.StartsWith("正在核对"))
        {
            manualStatus=$"已同步 {name}    {slots.Count(x=>x!=null)}/{slots.Length} 格    {DateTime.Now:HH:mm:ss}"+
                (saddle?SaddleNotice:"");
            if(update || manual.First)log.Debug("CrossSort 手动存取 "+manualStatus);
        }
        manual.Published();
    }
}
