using Dalamud.Configuration;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Inventory;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using Inv = Dalamud.Game.Inventory.GameInventoryType;

namespace CrossSort;

public sealed class Config : IPluginConfiguration
{
    public Dictionary<ulong,CompanyPermissions> CompanyAccess {get;set;}=new();
    public Dictionary<ulong,CompanyProfile> CompanyProfiles {get;set;}=new();
    public Dictionary<uint,Dictionary<uint,MarketQuote>> MarketPrices {get;set;}=new();
    public AdvisorSettings Advisor {get;set;}=new();
    public int Version { get; set; } = 1;
    public Dictionary<string, Options> Characters { get; set; } = new();
}

public sealed partial class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly ITextureProvider textures;
    private readonly IGameInventory inventory;
    private readonly IDataManager data;
    private readonly IClientState client;
    private readonly IPlayerState player;
    private readonly IGameGui gui;
    private readonly ICondition condition;
    private readonly IContextMenu menu;
    private readonly IPluginLog log;
    private readonly IToastGui toasts;
    private readonly IChatGui chat;
    private readonly Config config;
    private readonly byte[] groupMap;
    private readonly LiveRules liveRules;
    private readonly Dictionary<uint,ItemFacts> metadata = new();
    private readonly Dictionary<string,string> roster = new();
    private readonly Dictionary<string,Store> stores = new();
    private RetainerCache? retainerCache;
    private string cacheIssue="";
    private readonly Dictionary<string,long> cacheRetry=new();
    private IReadOnlyDictionary<string,string> LookupRoster=>!rosterVerified && roster.Count==0 && retainerCache!=null?retainerCache.Roster:roster;
    private InventoryScope InventoryView=>new(stores,retainerCache?.Rows,LookupRoster,
        rosterVerified || roster.Count!=0?RosterSource.Live:
        retainerCache is {InvalidRoster:true}?RosterSource.Invalid:
        retainerCache is {HasRoster:true}?RosterSource.Cached:RosterSource.Legacy,birdCapacity);
    private void RememberRoster()
    {
        if(retainerCache==null || character!=player.ContentId || !rosterVerified && roster.Count==0)return;
        InitializeLayout();
        try {retainerCache.SaveRoster(roster);}
        catch(Exception e)
        {
            if(cacheIssue=="")log.Warning(e,"CrossSort 名单缓存写入失败");
            cacheIssue="雇员名单未能保存到本机";
        }
    }
    private IEnumerable<Store> LookupStores()=>InventoryView.Stores();
    private bool FromDisk(string key)=>InventoryView.Find(key) is {Cached:true};
    private IEnumerable<string> LookupKeys()=>InventoryView.Keys;
    private IEnumerable<string> MissingStock(bool liveOnly=false,bool freshBag=false)=>
        InventoryView.Missing(Included,!settings.NoRetainers,liveOnly,freshBag);
    private ulong character;
    private long nextRead;
    private string status = "等待读取角色背包", detail="", error="";
    private bool opened, revealMain, demo, dirty=true;
    private int pagesRead, slotsRead;
    private Options settings=new();
    private Plan plan=new(new(),new());
    private const string Command="/crosssort";

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, ITextureProvider textures,
        IGameInventory inventory, IDataManager data, IClientState client, IPlayerState player,
        IGameGui gui, ICondition condition, IContextMenu menu, IPluginLog log,
        IFramework framework, IObjectTable objects, IToastGui toasts, IChatGui chat, IGameInteropProvider interop)
    {
        this.pi=pi; this.commands=commands; this.textures=textures; this.inventory=inventory;
        this.data=data; this.client=client; this.player=player; this.gui=gui;
        this.condition=condition; this.menu=menu; this.log=log;
        this.framework=framework; this.objects=objects;
        manual=new(bridgeReadings);
        stableInventory=new(bridgeReadings);
        birdList=LoadBirdList();
        using var resource=typeof(Plugin).Assembly.GetManifestResourceStream("CrossSort.preset")!;
        groupMap=new byte[resource.Length];
        resource.ReadExactly(groupMap);
        liveRules=new(id=>data.GetExcelSheet<ItemFood>().GetRowOrDefault(id),
            ()=>data.GetExcelSheet<Recipe>(),()=>data.GetExcelSheet<SpecialShop>(),
            e=>log.Warning(e,"CrossSort 部分用途表不可用，使用游戏原生分类"));
        config=pi.GetPluginConfig() as Config ?? new();
        config.Advisor??=new();
        config.MarketPrices??=new();
        config.CompanyAccess??=new();
        config.CompanyProfiles??=new();
        commands.AddHandler(Command,new CommandInfo((_,args)=>{
            if((native!=null || listing!=null) && !args.Trim().Equals("stop",StringComparison.OrdinalIgnoreCase))return;
            switch(args.Trim().ToLowerInvariant())
            {
                case "stop": StopManualCompany();EndLoopTask("用户停止。");EndCompanyTask("用户停止。");StopTasks("用户停止。");break;
                case "company": Open();Navigate(CompanyPage);break;
                case "duty": companyWindow=true;break;
                case "scope": if(!Running) OpenScope();break;
                case "preview": EndTour();Open();section=0;break;
                case "": OpenWithBell();break;
                default: Open();break;
            }
        }){HelpMessage="参数 company 军团交装与兑换，duty 设置副本维护，scope 选范围，stop 停止，preview 只看预览"});
        this.chat=chat;
        chat.ChatMessage+=OnCofferMessage;
        this.toasts=toasts;
        toasts.ErrorToast+=OnTransferError;
        inventory.InventoryChangedRaw+=OnInventoryChange;
        framework.Update+=PollManual;
        framework.Update+=PollBells;
        framework.Update+=PollProduction;
        RegisterNative();
        pi.UiBuilder.Draw+=Draw;
        pi.UiBuilder.Draw+=DrawCompanyWindow;
        pi.UiBuilder.OpenMainUi+=Open;
        pi.UiBuilder.OpenConfigUi+=OpenDefaults;
        menu.OnMenuOpened+=OnMenu;
        RegisterStockIpc();
        framework.Update+=PollManualCompany;
        RegisterStockDetail(interop);
    }

    public void Dispose()
    {
        UnregisterNative();
        UnregisterStockDetail();
        SaveJournal();
        StopQuotes();marketHttp.Dispose();
        ResetAdvisor();advisorHttp.Dispose();
        framework.Update-=PollManualCompany;
        UnregisterStockIpc();
        shelfItemReader?.Dispose();
        galleryReader?.Dispose();SaveCollection();
        StopBell();
        EndGear("插件已卸载。");
        chat.ChatMessage-=OnCofferMessage;
        toasts.ErrorToast-=OnTransferError;
        inventory.InventoryChangedRaw-=OnInventoryChange;
        framework.Update-=PollManual;
        framework.Update-=PollBells;
        framework.Update-=PollProduction;
        menu.OnMenuOpened-=OnMenu;
        pi.UiBuilder.Draw-=Draw;
        pi.UiBuilder.Draw-=DrawCompanyWindow;
        EndLoopTask("插件卸载。");
        EndCompanyTask("插件卸载。");
        pi.UiBuilder.OpenMainUi-=Open;
        pi.UiBuilder.OpenConfigUi-=OpenDefaults;
        commands.RemoveHandler(Command);
    }
    private void Open()
    {
        if(!opened)
        {
            dirty=true;
            if(section==ArmoryPage)ResetArmory();
            if(EquipmentPage && ReviewingGear)Navigate(section,gearSelected);
        }
        opened=true;revealMain=true;nextRead=0;error="";
    }
    private void OnMenu(IMenuOpenedArgs args)
    {
        if(args.Target is not MenuTargetInventory {TargetItem: { } item} || item.IsEmpty)return;
        bool backpack=Bag.Contains(item.ContainerType);
        bool storage=backpack || RetainerPages.Contains(item.ContainerType) || Saddle.Contains(item.ContainerType);
        uint id=item.BaseItemId;
        if(id==0 || listing!=null || Running || native!=null || sortDialog || character==0 || character!=player.ContentId)return;
        // Other inventory menus (including the armoury) may classify an item
        // without becoming a storage source. Never infer an ID from a hover.
        if(data.GetExcelSheet<Item>().GetRowOrDefault(id) is not {} row || row.Name.IsEmpty)return;
        ulong owner=character;
        int slot=backpack?((int)item.ContainerType-(int)Inv.Inventory1)*35+(int)item.InventorySlot:0;
        var container=item.ContainerType;
        string? saleKey=NativeSaleStore(container);
        var source=new SourceSlot(saleKey==null?-1:Array.IndexOf(StorePages(saleKey),container),(int)item.InventorySlot);
        var qty=item.Quantity;
        bool hq=item.IsHq;
        bool Ready()
        {
            if(listing!=null || Running || native!=null || sortDialog || ipcRequest?.Active==true || owner!=character || owner!=player.ContentId)return false;
            if(demo)Reset(false);
            return true;
        }
        if(backpack && !demo && id>19 && HasPickupSource(id))
            args.AddMenuItem(new MenuItem{PrefixChar='C',PrefixColor=34,Name="快捷取货…",OnClicked=_=>{
                if(Ready())OpenQuickPickup(id,hq);
            }});
        if(backpack && !demo && !settings.Rules.ContainsKey(id))
            args.AddMenuItem(new MenuItem{PrefixChar='C',PrefixColor=34,Name="设为常用",OnClicked=_=>{
                if(Ready())AddFavorites([id]);
            }});
        args.AddMenuItem(new MenuItem{PrefixChar='C',PrefixColor=34,Name="跨仓整理",IsSubmenu=true,OnClicked=click=>{
            if(!Ready())return;
            List<IMenuItem> choices=[new MenuItem{Name="库存与配方",OnClicked=_=>{if(Ready()){Open();LookUp(id);}}}];
            if(saleKey!=null && source.Page>=0 && Marketable(id))
                choices.Add(new MenuItem{Name="上架市场…",OnClicked=_=>{
                    if(!Ready())return;
                    if(NativeSaleStore(container)!=saleKey){toasts.ShowNormal("市场上架 · 来源仓库已切换，请重新选择。");return;}
                    ListNativeSlot(saleKey,source,id,hq,(int)qty);
                }});
            if(backpack && !settings.TransitOnly)
                choices.Add(new MenuItem{Name="本次存入…",OnClicked=_=>{
                    if(!Ready() || settings.TransitOnly)return;
                    Open();
                    var live=Read(Bag,140);
                    if(live!=null)Remember("bag","背包",live);
                    int pos=live!=null && Ordered("bag")?displayOrders["bag"].DisplayAt(source):-1;
                    if(pos>=0 && stores.TryGetValue("bag",out var bag) && bag.Slots[pos] is {Locked:false} x &&
                       x.Id==id && x.Hq==hq && x.Count==qty)
                    {
                        view="bag";section=0;page=pos/35;Select(id,pos);
                        EditDeposits([WithMark(Snapshot(pos,x))]);
                    }
                    else {OpenDepositList(id);tourNotice="背包物品已变化或受保护，请重新选择。";}
                }});
            choices.Add(NativeCustomGroups(id,Ready));
            if(storage && id>19)choices.Add(NativeKits(id,Ready));
            if(storage)choices.Add(NativePreferences(id,hq,backpack,Ready));
            if(backpack)choices.Add(new MenuItem{Name="整理预览",OnClicked=_=>{
                if(Ready()){Open();Refresh();FocusBagItem(id,slot);}
            }});
            click.OpenSubmenu(choices);
        }});
    }
    private ItemFacts Info(uint id)
    {
        if(metadata.TryGetValue(id,out var result)) return result;
        var row=data.GetExcelSheet<Item>().GetRowOrDefault(id);
        if(row is not {} r)return new(id,$"物品 #{id}",0,1,false,0,0,0,false,0,false,0,0,0);
        return metadata[id]=liveRules.Read(r,groupMap);
    }
    private string Name(uint id)=>Info(id).Name;
    private Stack Make(uint id,bool hq,int count,bool locked=false)
    {
        var info=Info(id);
        return new(id,hq,count,info.Limit,settings.Classify(info,hq),
            locked || sessionLocks.Contains(id) || info.Icon==0 || count>info.Limit,info.Unique);
    }
    private void Reset(bool example)
    {
        listing=null;
        saleBird=null;
        saleCells.Clear();
        markedOffers.Clear();
        EndLoopTask("角色或模式变更。");
        EndCompanyTask("角色或模式变更。");
        ResetManualCompany();
        companyWindow=false;
        requestedDutyTab=null;
        companyEntry=0;
        companyNotice="";
        ResetBridge();
        armorPending=null;ResetArmory();
        ResetJournal(example);
        StopQuotes();
        ResetAdvisor();
        ipcRequest=null;
        ClearSuggestion();
        repairReview=null;checkedBagWear=false;cabinetRepairs.Clear();repairNotice="";repairExpanded=false;repairUntil=0;
        EndTour();ResetCabinet();gearPending=null;leveChoices.Clear();levePreview=null;leveConsent=false;bellFault=false;nextBellPoll=0;
        previewRead=null;recentRuns.Clear();
        sessionLocks.Clear();failedStep=null;requiresRead=false;
        warmRows=null;
        ResetSupplyWindow();
        ResetMergeSelection();
        gearSelected=0;gearRows=[];gearSnapshot=null;
        ResetNotebook();
        native=null;production=null;proposal=null;productionResult="";probeLinks=!example;nextNativeProbe=0;
        bridgeReadings.Clear();
        demo=example; stores.Clear(); roster.Clear(); rosterVerified=false; manual.Clear();ClearDeposits();bagList=BagList.Favorites;onlyHandy=false;favoriteFilter="";manualStatus="";previewStores.Clear(); displayOrders.Clear();orderState.Clear();
        movingGroup=0;search=favoriteFilter=groupFilter="";changesOnly=false;sortDialog=false;
        selected.Clear();bagSelection.Clear();dropItems=[];editingDeposits=[];editRequested=false;collapseSlot=-1;
        focus=0;section=0;view="bag";page=0;nextRead=0;dirty=true;
        dragging=0; saved=""; detail=""; error=""; status="等待角色登录";
        settings=SortingPresets.Automatic();
        if(!example && character!=0 && config.Characters.TryGetValue(character.ToString(),out var current))settings=current;
        settings.Normalize();
        sortChoice.Reset();LoadSpeedDefaults();showWarnings=false;
        CollapseClasses();ResetDepotTree();
        LoadCabinetCache();
        ResetDresser(example);
        ResetCollection(example);
        retainerCache=null;cacheIssue="";cacheRetry.Clear();
        birdCapacity=birdSlotsRead=0;diagnosisCopiedUntil=0;UpdateBirdCapacity();
        if(!example && character!=0)
        {
            try
            {
                retainerCache=new(pi.ConfigDirectory.FullName,character);
                int skipped=retainerCache.Load();
                if(skipped!=0)cacheIssue=$"跳过 {skipped} 份无效库存缓存";
                log.Information($"CrossSort 已载入 {retainerCache.Rows.Count} 份库存缓存，跳过 {skipped} 份。");
            }
            catch(Exception e){cacheIssue="无法读取本地库存缓存";log.Warning(e,cacheIssue);}
        }
        classPicked.Clear();largePreview=false;
        ResetPresetPage();
        // Old, never-initialized profiles also use the new default. Existing
        // named destinations, strict stores and child overrides remain intact.
        settings.PendingLayout=false;
        if(!example)return;
        var time=DateTime.Now;
        stores["bag"]=new("bag","背包",new Stack?[140],time);
        foreach(string key in new[]{"A","B","C","D"})
        {
            roster[key]="雇员 "+key;
            stores[key]=new(key,roster[key],new Stack?[175],time);
        }
        stores["bag"].Slots[0]=Make(4552,true,40);
        stores["bag"].Slots[1]=Make(4552,false,80);
        stores["bag"].Slots[4]=Make(7569,false,5);
        stores["bag"].Slots[7]=Make(5111,false,20);
        stores["bag"].Slots[10]=Make(5159,false,12);
        stores["bag"].Slots[11]=Make(16593,false,1);
        stores["bag"].Slots[12]=Make(13114,false,4);
        stores["bag"].Slots[13]=Make(35676,false,1);
        stores["bag"].Slots[14]=Make(20276,false,1);
        stores["bag"].Slots[15]=Make(43278,true,1);
        settings.UseBird=true;
        stores["bird"]=new("bird","陆行鸟鞍囊",new Stack?[SaddleLayout.Expanded],time);
        stores["bird"].Slots[0]=Make(12117,false,1);
        stores["bird"].Slots[1]=Make(1601,false,1);
        stores["bird"].Slots[2]=Make(5729,false,2);
        stores["bird"].Slots[SaddleLayout.Standard]=Make(5159,false,4);
        stores["bird"].Slots[^1]=Make(5111,false,8);
        stores["A"].Slots[0]=Make(4552,true,32);
        stores["C"].Slots[0]=Make(4552,false,75);
        settings.Rules[4552]=new(99,Quality.HqFirst,true,true);
        Select(4552,0);
        status="示例库存  /  扩展鸟包 140 格，背包 HQ 40、NQ 80，雇员 A 有 HQ 32，雇员 C 有 NQ 75";
    }
    private bool Visible(string name)
    {
        var a=gui.GetAddonByName(name);
        return !a.IsNull && a.IsVisible;
    }
    private static readonly Inv[] Bag=[Inv.Inventory1,Inv.Inventory2,Inv.Inventory3,Inv.Inventory4];
    private static readonly Inv[] RetainerPages=[Inv.RetainerPage1,Inv.RetainerPage2,Inv.RetainerPage3,
        Inv.RetainerPage4,Inv.RetainerPage5,Inv.RetainerPage6,Inv.RetainerPage7];
    private Stack?[]? Read(Inv[] pages,int expected)
    {
        Span<int> lengths=stackalloc int[pages.Length];
        var slots=ReadContents(pages,expected,lengths,out pagesRead,out slotsRead);
        if(slots==null)return null;
        var order=GameOrder(pages[0],lengths[..pagesRead],expected,out var key);
        ReportOrder(key,order);
        if(order==null)
        {
            displayOrders.Remove(key);
            return slots;
        }
        displayOrders[key]=order;
        return order.Apply(slots);
    }
    // Read-only IPC needs quantities, without changing the current display
    // mapping, preview or the scan progress shown in the main window.
    private unsafe Stack?[]? ReadContents(Inv[] pages,int expected,Span<int> lengths,out int loaded,out int count)
    {
        loaded=0;count=0;
        var manager=InventoryManager.Instance();
        if(manager==null) return null;
        var slots=new Stack?[expected];
        int n=0;
        foreach(var type in pages)
        {
            var container=manager->GetInventoryContainer((InventoryType)type);
            if(container==null || !container->IsLoaded) return null;
            var contents=inventory.GetInventoryItems(type);
            if(contents.Length==0 || contents.Length!=container->Size || contents.Length>expected-n) return null;
            foreach(ref readonly var item in contents)
            {
                if(!item.IsEmpty)
                {
                    if(item.BaseItemId==0 || item.Quantity<=0) return null;
                    slots[n]=Make(item.BaseItemId,item.IsHq,(int)item.Quantity,item.IsCollectable || item.IsRelic);
                }
                n++;
            }
            lengths[loaded++]=contents.Length;count=n;
            if(n==expected) break;
        }
        return n==expected?slots:null;
    }
    private void Remember(string key,string name,Stack?[] slots,DateTime? observed=null)
    {
        bool changed=!stores.TryGetValue(key,out var old) || old.Name!=name || !slots.SequenceEqual(old.Slots);
        if(changed){dirty=true;noteRefresh=0;kitNotice="";}
        if(key=="bird" && old==null && slots.Any(s=>s!=null))
            log.Information("CrossSort "+BirdSummary(slots));
        if(key=="bag" && old==null && Ordered(key))
        {
            if(!demo && !Running && character!=0)CheckArmoryReady(slots);
            var local=Planner.BagOnly(slots,settings,Info);
            var last=Array.FindLastIndex(slots,x=>x!=null)+1;
            var end=Array.FindLastIndex(local.Result[key],x=>x!=null)+1;
            log.Information($"CrossSort 仅排背包预估，已用 {slots.Count(x=>x!=null)} 格，最后占用格 {last} → {end}，提示 {local.Warnings.Count} 条。");
        }
        stores[key]=new(key,name,slots,observed??DateTime.Now);
        bridgeReadings.Commit(stores[key]);
        if(Ordered(key) && !Moving)
        {
            if(key!="bag")JournalRead(key,slots,changed);
            else if(changed && !trackBag){trackBag=true;bagDue=Environment.TickCount64+300;}
        }
        if(retainerCache!=null && key!="bag" && Ordered(key) && character==player.ContentId &&
           (changed || !retainerCache.Rows.TryGetValue(key,out var prior) || observed>prior.Time ||
            DateTime.Now-prior.Time>TimeSpan.FromMinutes(5) || cacheRetry.ContainsKey(key)) &&
           Environment.TickCount64>=cacheRetry.GetValueOrDefault(key))
        {
            try
            {
                retainerCache.Save(stores[key]);cacheRetry.Remove(key);
                if(cacheRetry.Count==0)cacheIssue="";
            }
            catch(Exception e)
            {
                cacheRetry[key]=Environment.TickCount64+2000;
                if(cacheIssue=="")log.Warning(e,"CrossSort 库存缓存写入失败");
                cacheIssue="库存缓存未能保存到本机";
            }
        }
    }
    private unsafe void Refresh()
    {
        if(character==0) return;
        var bag=Read(Bag,140);
        if(bag!=null) Remember("bag","背包",bag);
        else { status=$"背包尚未加载完整（{slotsRead}/140 格），暂停采集"; detail="";return; }
        bool list=Visible("RetainerList");
        bool bell=condition[ConditionFlag.OccupiedSummoningBell];
        bool openedInventory=Visible("InventoryRetainer") || Visible("InventoryRetainerLarge");
        detail=$"雇员铃 {(bell?"交互中":"未交互")}    雇员列表 {(list?"打开":"关闭")}    雇员物品栏 {(openedInventory?"打开":"关闭")}";
        status=Visible("InventoryBuddy")?manualStatus:"";
        var manager=RetainerManager.Instance();
        if(list)
        {
            // A partial or ambiguous list must never replace a good roster.
            status=Rows(Ready("RetainerList"),manager)==null?"正在核对雇员名单":
                roster.Count==0?"当前没有可用雇员。":"可直接查看预览或刷新所选库存。";
            return;
        }
        if(ReadRoster(manager) is {} names)PublishRoster(names);
        else if(bell){status="正在等候雇员名单";return;}
        if(!bell)return;
        if(tourFailed && !openedInventory) {status="请返回雇员列表，再重新读取。";return;}
        status=!openedInventory?"手动打开雇员物品栏将自动更新库存":
            manualStatus==""?"正在确认当前雇员身份":manualStatus;
    }
}
