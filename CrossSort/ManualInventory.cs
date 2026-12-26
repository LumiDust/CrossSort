using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly ManualWatch manual=new();
    private int inventoryPulse;
    private long lastInventoryChange;
    private long manualRetry;
    private string manualStatus="";

    private void OnInventoryChange(IReadOnlyCollection<InventoryEventArgs> events)
    {
        Interlocked.Exchange(ref lastInventoryChange,Environment.TickCount64);
        Interlocked.Exchange(ref inventoryPulse,1);
    }

    private void PollManual(IFramework _)
    {
        bool changed=Interlocked.Exchange(ref inventoryPulse,0)!=0;
        ObserveCabinet(changed);
        if(Running || demo || character==0 || !client.IsLoggedIn || character!=player.ContentId ||
            condition.Any(ConditionFlag.BetweenAreas,ConditionFlag.BetweenAreas51,ConditionFlag.LoggingOut))
        {
            manual.Clear();manualStatus="";
            return;
        }
        long now=Environment.TickCount64;
        if(now<manualRetry)return;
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
        if(manager==null || SorterBusy(key)){manual.Observe(now,null);return;}
        foreach(ref var op in manager->PendingOperations)
            if(!op.IsEmpty){manual.Observe(now,null);return;}
        var slots=saddle?Read(Saddle,70):Read(RetainerPages,175);
        if(!Ordered(key) || !saddle && (rm->LastSelectedRetainerId.ToString()!=key ||
            active->RetainerId.ToString()!=key || slots?.Count(x=>x!=null)!=active->ItemCount))
            slots=null;
        if(!manual.Observe(now,slots) || slots==null){manualStatus="正在核对"+name+"的库存";return;}

        if(!saddle && roster.GetValueOrDefault(key)!=name)
        {
            var names=AvailableNames(rm);
            if(names.GetValueOrDefault(key)!=name){manual.Clear();return;}
            roster.Clear();
            foreach(var entry in names)roster.Add(entry.Key,entry.Value);
            RememberRoster();dirty=true;
        }
        bool update=!stores.TryGetValue(key,out var old) || !old.Slots.SequenceEqual(slots) || old.Name!=name;
        if(update){previewRead=null;nextRead=0;}
        Remember(key,name,slots,manual.First?DateTime.Now:null);
        if(update || manual.First || manualStatus.StartsWith("正在核对"))
        {
            manualStatus=$"已同步 {name}    {slots.Count(x=>x!=null)}/{slots.Length} 格    {DateTime.Now:HH:mm:ss}";
            if(update || manual.First)log.Debug("CrossSort 手动存取 "+manualStatus);
        }
        manual.Published();
    }
}
