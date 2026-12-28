using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory;
using Lumina.Excel.Sheets;
using Note=FFXIVClientStructs.FFXIV.Client.Game.UI.RecipeNote;

namespace CrossSort;

public sealed partial class Plugin
{
    private Formula? noteFormula;
    private readonly Dictionary<uint,int> noteCrystals=new();
    private readonly Dictionary<uint,int> crystalBag=new();
    private StockIndex noteIndex=new([], _=>false);
    private int noteTimes=1;
    private bool noteMissing,artisanLoaded,restoreNote,draggingNote;
    private long nextArtisanCheck;
    private static readonly string[] NotePositions=["自动贴边","左侧","下方","上方","右侧","自由拖动","仅摘要","笔记内嵌"];

    private void SaveNotePlacement()
    {
        if(demo || character==0 || player.ContentId!=character)return;
        config.Characters[character.ToString()]=settings;
        pi.SavePluginConfig(config);
    }
    private long noteRefresh;
    private string noteMessage="";
    private sealed record NoteRequest(RecipeBatch Batch,bool Refill,ulong Owner,uint Zone)
    {
        internal long Started {get;}=Environment.TickCount64;
        internal RunMetrics Metrics {get;}=new();
        internal Dictionary<uint,int> EstimatedShort {get;}=new();
        internal Dictionary<string,Store> Verified {get;set;}=new();
        internal HashSet<string>? Check {get;set;}
    }
    private NoteRequest? pendingNote;
    private bool returnToNote,noteResult;

    private void BeginNotebook(RecipeBatch batch,bool refill)
    {
        if(Running || demo || sortDialog || character==0 || character!=player.ContentId ||
           native==null && !batch.External && SelectedFormula()?.Id!=batch.Recipe.Id)return;
        if(condition[ConditionFlag.Crafting]){noteMessage="请先结束制作状态，再访问仓库。";return;}
        if(InventoryConflict() is {Length:>0} conflict){noteMessage=conflict;return;}
        if(BlockingReason() is {Length:>0} reason){noteMessage=reason;return;}
        if(UnsafeWindow()){noteMessage="请先关闭其他物品操作窗口。";return;}
        returnToNote=!opened && !batch.External;
        Open();section=6;noteMessage="";noteRefresh=0;
        var request=new NoteRequest(batch,refill,character,client.TerritoryType);
        if(batch.External || !refill || requiresRead || MissingLive || Scope().Any(s=>!Ordered(s.Key)) ||
           previewRead==null || Environment.TickCount64-previewRead.At>PreviewRead.Minutes*60000 ||
           Scope().Any(s=>!previewRead.Keys.Contains(s.Key)))
        {
            if(refill && InventoryView.Find("bag") is {} bag && (settings.NoRetainers || InventoryView.HasRoster && LookupKeys().Any()))
            {
                request.Check=NextChecks(request,bag);
                if(request.Check.Count==0 && !(production?.Kit!=null && Visible("RetainerList")))
                {
                    FinishNotebook(batch.FromKit?KitResult(batch,bag):"当前没有可取材料。",batch.FromKit);return;
                }
            }
            pendingNote=request;
            StartTour();
        }
        else RunNotebook(request);
    }
    private HashSet<string> NextChecks(NoteRequest request,Store bag)
    {
        var available=LookupKeys().Where(Included).ToHashSet();
        if(Included("bird"))available.Add("bird");
        request.Verified=InventoryScope.VerifiedSources(request.Verified,available,birdCapacity);
        var hints=LookupStores().Where(s=>available.Contains(s.Key) && !request.Verified.ContainsKey(s.Key)).ToList();
        var batch=PickupBatch(request,hints.Concat(request.Verified.Values).Prepend(bag));
        var checks=Restock.CheckSources(batch,settings,bag,hints,request.Verified,available,request.EstimatedShort);
        if(production?.Kit!=null)
        {
            var known=new StockIndex(request.Verified.Values.Concat(hints).Prepend(bag),_=>true);
            if(batch.DirectNeeds().Needs.Any(p=>settings.CanRefill(p.Key) &&
                Restock.Count(known,settings,p.Key,p.Value,batch.Mix?.GetValueOrDefault(p.Key)).Short>0))
                checks.UnionWith(available.Except(request.Verified.Keys));
        }
        return checks;
    }
    private RecipeBatch PickupBatch(NoteRequest request,IEnumerable<Store> scope)
    {
        if(request.Batch.FromKit || production is not {Phase:Stage.Pickup} task)return request.Batch;
        var tree=task.Plan.Calculate(new(scope,Included),settings);
        return request.Batch with{Pickup=tree.Needs};
    }
    private bool NoteValid(NoteRequest request)=>opened && !demo && client.IsLoggedIn &&
        request.Owner==player.ContentId && request.Owner==character && request.Zone==client.TerritoryType &&
        (request.Batch.External || native is {Picking:true} || !Visible("RecipeNote") || SelectedFormula()?.Id==request.Batch.Recipe.Id);
    private bool TryRestockInPlace(RetainerTour job,NoteRequest request,long now)
    {
        if(request.Check==null || request.Verified.Count!=0 || !request.Check.SetEquals(staged.Keys) ||
           staged.Keys.Any(k=>!Ordered(k)))return false;
        if(!NoteValid(request)){EndTour("配方或角色改变，已取消补货。");return true;}
        var slots=Read(Bag,140);
        if(slots==null || !Ordered("bag"))return false;
        var bag=new Store("bag","背包",slots,DateTime.Now);
        foreach(var (key,store) in staged)
        {
            Remember(key,store.Name,store.Slots,store.Time);
            request.Verified[key]=store;
        }
        if(NextChecks(request,bag).Count!=0 || request.Verified.Count!=staged.Count)return false;
        var source=staged.Values.Prepend(bag).ToList();
        var batch=PickupBatch(request,source);
        var path=Restock.ForNotebook(source,settings,batch,Name,out _);
        if(path.FirstRetainer!=job.Current?.Key || path.Before.Count!=staged.Count+1)return false;
        var next=NewRun(path,batch,request.Metrics);
        next.UsingPreview=next.Path.OnDemand;
        if(!job.ContinueInPlace(now,next.NextRetainers()))return false;
        pendingNote=null;failedStep=null;run=next;
        BeginTransfers(slots,next,true);
        return true;
    }
    private void RunNotebook(NoteRequest request)
    {
        var batch=request.Batch;
        if(!NoteValid(request) || !stores.TryGetValue("bag",out var bag) || !Ordered("bag"))
        {EndTour("制作配方、角色或整理范围改变，已取消本次补货。");return;}
        try
        {
            var source=Scope();
            if(request.Check!=null)
            {
                request.Check=NextChecks(request,bag);
                if(request.Check.Count>0)
                {
                    pendingNote=request;
                    log.Information($"CrossSort 备料仍有缺口，追加核对 {request.Check.Count} 个仓库。");
                    StartTour();return;
                }
                source=request.Verified.Values.Where(s=>Included(s.Key) && (s.Key=="bird" || roster.ContainsKey(s.Key)))
                    .Prepend(bag).ToList();
                // Several short read tours can belong to a single click. Keep
                // the age of the oldest check, never the archive timestamp.
                previewRead=new(request.Owner,request.Zone,request.Started,source.Select(s=>s.Key).ToHashSet());
            }
            else if(MissingLive){EndTour("雇员库存未读全，已取消补货。");return;}
            batch=PickupBatch(request,source);
            var path=Restock.ForNotebook(source,settings,batch,Name,out var warnings);
            if(path.Count==0)
            {
                FinishNotebook(batch.FromKit?KitResult(batch,bag):
                    warnings.Count==0?"背包材料已齐，无需补货。":"当前无可取材料。"+warnings[0],batch.FromKit);
                return;
            }
            log.Information(batch.Withdrawal!=null?$"CrossSort 快捷取货，{path.Count} 步。":
                batch.FromKit?$"CrossSort 物资清单补货，{path.Count} 步。":
                batch.External?$"CrossSort IPC 清单补货，{path.Count} 步。":
                native!=null?$"CrossSort {native.Partner} 清单补货，{path.Count} 步。":
                $"CrossSort 制作笔记补货，配方 #{batch.Recipe.Id}，制作 {batch.Times} 次，{path.Count} 步。");
            ConfirmSort(path,batch,request.Metrics);
        }
        catch(InvalidOperationException ex){EndTour(ex.Message);}
    }
    private string KitResult(RecipeBatch batch,Store bag)
    {
        var index=new StockIndex([bag],_=>true);
        int missing=batch.ShortKinds(index,settings);
        return missing==0?"物资清单已补齐":$"物资清单仍缺 {missing} 种，请检查品质、库存或补货限制";
    }
    private void FinishNotebook(string message,bool kit=false)
    {
        if(kit)
        {
            noteResult=returnToNote=false;noteRefresh=nextRead=0;
            ReturnToKits(message);
            if(production is {Phase:Stage.Pickup,Kit:not null} pending)pending.Verify(Environment.TickCount64);
            return;
        }
        bool external=ipcRequest is {State:"running"};
        if(external && ipcRequest is {} request && stores.TryGetValue("bag",out var bag))
        {
            request.Finish(bag,settings);
            if(request.Quick is {} quick)
            {
                var pick=quick.Selected;
                int taken=Math.Max(0,pick.Count(bag)-pick.Before);
                message=$"{Name(pick.Id)} {pick.Grade} · 背包增加 {taken} / {quick.Quantity} 个";
                if(taken<quick.Quantity)message+="，可取库存不足";
                noteResult=returnToNote=false;noteRefresh=nextRead=0;
                if(quick.ReturnClosed)opened=false;
                else {section=0;view="bag";page=0;tourNotice=message;}
                toasts.ShowNormal(message);
                return;
            }
            if(request.State=="fulfilled")message=request.Local?"已达到背包目标。":"外部清单所需材料已在背包。";
        }
        if(native is {Picking:true} list)
        {
            list.Recheck();noteRefresh=nextRead=0;returnToNote=false;return;
        }
        if(production is {Phase:Stage.Pickup} task)task.Verify(Environment.TickCount64);
        noteRefresh=0;noteMessage=message;nextRead=0;
        // The game can close RecipeNote when a bell is used. Keep this
        // specific result visible until dismissed or another recipe opens.
        noteResult=!external && production==null && !Visible("RecipeNote");
        if(returnToNote)opened=false;
        else {section=0;view="bag";page=0;tourNotice=message;}
        returnToNote=false;
    }

    private unsafe Formula? SelectedFormula()
    {
        if(!Visible("RecipeNote"))return noteResult?noteFormula:null;
        noteResult=false;
        if(Ready("RecipeNote")==null)return null;
        var book=Note.Instance();
        if(book==null || !book->IsRecipeListReady || book->RecipeList==null || book->RecipeList->Recipes==null)
            return null;
        var entry=book->RecipeList->SelectedRecipe;
        if(entry==null || entry->RecipeId==0 || entry->ItemId==0)return null;
        if(noteFormula?.Id!=entry->RecipeId)
        {
            var row=data.GetExcelSheet<Recipe>().GetRowOrDefault(entry->RecipeId);
            if(row==null || row.Value.ItemResult.RowId!=entry->ItemId)return null;
            noteCrystals.Clear();
            noteFormula=Formula.Read(row.Value,noteCrystals);
            noteRefresh=0;noteMessage="";noteTimes=1;
        }
        return noteFormula?.Product==entry->ItemId?noteFormula:null;
    }
    private void ResetNotebook()
    {
        ClearPartnerOrder();nextPartnerCheck=0;noteNeeds=null;
        CloseInline();nextArtisanCheck=nextLayout=0;noteExpanded=false;restoreNote=true;draggingNote=false;
        noteFormula=null;noteRefresh=0;noteMessage="";noteTimes=1;pendingNote=null;returnToNote=noteResult=false;
        noteIndex=new([], _=>false);noteCrystals.Clear();crystalBag.Clear();
    }
    private RecipeNeeds? noteNeeds;
    private (uint Recipe,int Times,long Stamp) needsKey;
    private RecipeNeeds CurrentNeeds(Formula formula,bool force=false)
    {
        var key=(formula.Id,noteTimes,nextRead);
        if(!force && noteNeeds!=null && needsKey==key && noteRefresh==nextRead)return noteNeeds;
        if(force || noteRefresh!=nextRead || noteNeeds==null)
        {
            if(force)
            {
                var current=Read(Bag,140)??throw new InvalidOperationException("背包未读全");
                Remember("bag","背包",current);
            }
            noteIndex=new StockIndex(LookupStores(),Included);
            crystalBag.Clear();
            foreach(ref readonly var item in inventory.GetInventoryItems(GameInventoryType.Crystals))
                if(!item.IsEmpty)crystalBag[item.BaseItemId]=(int)item.Quantity;
            noteRefresh=nextRead;
        }
        needsKey=key;
        return noteNeeds=RecipeNeeds.Read(new(formula,noteTimes),noteIndex,settings,noteCrystals,crystalBag);
    }
    private void DrawRecipePanel(Formula formula)
    {
        var addon=gui.GetAddonByName("RecipeNote");
        if(!noteResult && (addon.IsNull || !addon.IsVisible))return;
        var overview=CurrentNeeds(formula);
        var size=ImGui.GetIO().DisplaySize;
        float width=Math.Min(644*Scale,Math.Max(1,size.X-12));
        float height=Math.Min(size.Y-12,(308+formula.Materials.Count*36)*Scale);
        var mode=settings.NotebookPosition;
        bool inline=mode==NotePosition.Inline && !noteResult;
        bool expanded=noteExpanded && !noteResult && mode is NotePosition.Auto or NotePosition.Summary;
        bool dock=mode!=NotePosition.Free && !noteResult && !expanded;
        if(inline)
        {
            if(!InlineBadge(overview,size,new(width,height)))return;
        }
        else if(dock)
        {
            var layout=DockNote(size,new(addon.X,addon.Y),new(addon.ScaledWidth,addon.ScaledHeight),
                new(width,height),mode);
            if(layout.Compact){DrawNoteSummary(formula,layout);return;}
            ImGui.SetNextWindowPos(layout.At);
            ImGui.SetNextWindowSize(layout.Size);
        }
        else
        {
            var extent=new Vector2(width,height);
            if(expanded)
            {
                var center=new Vector2(addon.X+addon.ScaledWidth/2f,addon.Y+addon.ScaledHeight/2f);
                ImGui.SetNextWindowPos(Vector2.Clamp(center-extent/2,Vector2.Zero,Vector2.Max(Vector2.Zero,size-extent)),ImGuiCond.Appearing);
            }
            else if(!noteResult && settings.NotebookX>=0 && settings.NotebookY>=0)
                ImGui.SetNextWindowPos(Vector2.Clamp(new(settings.NotebookX,settings.NotebookY),Vector2.Zero,
                    Vector2.Max(Vector2.Zero,size-extent)),restoreNote?ImGuiCond.Always:ImGuiCond.Appearing);
            ImGui.SetNextWindowSize(extent,noteResult?ImGuiCond.FirstUseEver:ImGuiCond.Appearing);
        }
        var flags=ImGuiWindowFlags.NoFocusOnAppearing|ImGuiWindowFlags.NoSavedSettings;
        if(dock)flags|=ImGuiWindowFlags.NoMove|ImGuiWindowFlags.NoResize;
        if(inline)flags|=ImGuiWindowFlags.NoCollapse;
        string title=$"{Name(formula.Product)}    ·    背包可做 {overview.Craftable} 次###CrossSortNotebook";
        bool visible=noteResult?ImGui.Begin(title,ref noteResult,flags):ImGui.Begin(title,flags);
        noteWindowId=ImGui.GetCurrentContext().CurrentWindow.ID;
        ImGui.PushID((int)formula.Id);
        try
        {
            if(!visible)return;
            ImGui.AlignTextToFramePadding();Text("制作次数");Same();ImGui.SetNextItemWidth(104*Scale);
            if(ImGui.InputInt("##noteTimes",ref noteTimes))
            {noteTimes=Math.Clamp(noteTimes,1,RecipeBatch.Limit);noteMessage="";overview=CurrentNeeds(formula);}
            Same();Hint($"产出 {formula.Yield*noteTimes} 个");
            if(inline)
            {
                Same();
                if(Button(peek.Pinned?"取消固定":"固定详情",peek.Pinned))peek.Update(Environment.TickCount64,false,true,true);
                if(ImGui.IsItemHovered())ImGui.SetTooltip($"预计产出 {formula.Yield*noteTimes} 个。点击笔记标题旁的摘要也可切换固定。");
            }
            else if(expanded){Same();if(Button("收起")){noteExpanded=false;nextLayout=0;return;}}
            Same();ImGui.Checkbox("只看待补",ref noteMissing);
            if(!noteResult)
            {
                if(mode==NotePosition.Free && settings.NotebookPosition==mode)
                {
                    restoreNote=false;
                    if(ImGui.IsMouseDragging(ImGuiMouseButton.Left) && ImGui.IsWindowFocused())draggingNote=true;
                    if(draggingNote && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
                    {
                        draggingNote=false;
                        var pos=ImGui.GetWindowPos();
                        settings.NotebookX=Math.Max(0,pos.X);settings.NotebookY=Math.Max(0,pos.Y);
                        SaveNotePlacement();
                    }
                }
            }
            var batch=new RecipeBatch(formula,noteTimes);
            var keys=LookupKeys().Where(Included).ToArray();
            var read=LookupStores().Where(s=>s.Key!="bag" && Included(s.Key)).ToList();
            int cached=read.Count(s=>s.Cached);
            bool incomplete=requiresRead || MissingScope;
            int missing=overview.Short,take=overview.Take,ready=overview.Ready;
            var direct=batch.DirectNeeds();
            var needs=direct.Needs;
            DrawCost(direct,noteIndex,formula.Product,formula.Yield*noteTimes,true);
            if(ImGui.BeginTable("##noteMaterials",7,ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerH|
                ImGuiTableFlags.ScrollY,new Vector2(0,Math.Max(76*Scale,ImGui.GetContentRegionAvail().Y-196*Scale))))
            {
                try
                {
                    ImGui.TableSetupScrollFreeze(0,1);
                    ImGui.TableSetupColumn("材料",ImGuiTableColumnFlags.WidthStretch,1.2f);
                    foreach(string label in new[]{"需","包内"}) ImGui.TableSetupColumn(label,ImGuiTableColumnFlags.WidthFixed,42*Scale);
                    ImGui.TableSetupColumn("雇员 / 鸟包",ImGuiTableColumnFlags.WidthStretch,1.45f);
                    foreach(string label in new[]{"待取","仍缺"}) ImGui.TableSetupColumn(label,ImGuiTableColumnFlags.WidthFixed,42*Scale);
                    ImGui.TableSetupColumn("获取",ImGuiTableColumnFlags.WidthFixed,67*Scale);
                    LedgerHeaders(7,1,2,4,5);
                    foreach(var (id,quantity) in needs.OrderBy(p=>overview.Items[p.Key].Short>0?0:overview.Items[p.Key].Take>0?1:2))
                    {
                        var d=overview.Items[id];
                        if(d.Bag>=quantity && noteMissing)continue;
                        DrawIngredient(id,quantity,d,incomplete);
                        ImGui.TableNextColumn();
                        if(incomplete && d.Short>0)ImGui.TextDisabled("待核对");
                        else if(d.Take>0 && d.Short==0)Hint("仓库");
                        else if(!noteResult)IngredientAction(id,d.Short,formula.Id);
                    }
                    if(ready==needs.Count && noteMissing)
                    {ImGui.TableNextRow();ImGui.TableNextColumn();Hint("材料已齐");}
                }
                finally {ImGui.EndTable();}
            }
            if(noteCrystals.Count>0)
            {
                ImGui.TextDisabled("水晶栏 · 仅提示");Same();
                foreach(var (id,n) in noteCrystals)
                {
                    int count=crystalBag.GetValueOrDefault(id);
                    ImGui.TextColored(count<n*noteTimes?Amber:Aqua,$"{Name(id)}  {count} / {n*noteTimes}");
                    Same();
                }
                ImGui.NewLine();
            }
            int total=keys.Length;
            int employees=read.Count(s=>s.Key!="bird");
            string stamp=read.Count==0?"":$"   最早 {read.Min(s=>s.Time):MM-dd HH:mm}";
            ImGui.TextColored(incomplete?Amber:Gold,$"雇员 {employees}/{total}"+
                (cached==0?"":$"  缓存 {cached}")+
                (Included("bird")?stores.ContainsKey("bird")?"  含鸟包":FromDisk("bird")?"  鸟包缓存":"  鸟包未读":"")+stamp+
                (incomplete?"   待读取":$"   待取 {take} 种   缺 {missing} 种"));
            if(!noteResult)
            {
                ImGui.Separator();
                PartnerBar(batch,overview,incomplete);
                ShowLinkNotice();
            }
            if(Button("刷新库存")){BeginNotebook(batch,false);return;}
            Same();
            if(Button("整理范围")){OpenScope();return;}
            Same();
            if(ready==needs.Count)Hint("普通材料已齐");
            else if(!incomplete && take==0 && cached==0)ImGui.TextColored(Amber,"所选仓库没有可取材料");
            else if(Primary(cached>0?"核对并补货":incomplete?"读取并一键补货":"一键补货")){BeginNotebook(batch,true);return;}
            if(cacheIssue!="")ImGui.TextColored(Amber,cacheIssue);
            if(noteMessage!="")ImGui.TextWrapped(noteMessage);
            if(ready<needs.Count)ImGui.TextDisabled("补货只取现有库存，点击即执行。联动制作和采集需单独确认。");
        }
        finally
        {
            if(inline)noteDetailHovered=ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) ||
                ImGui.IsPopupOpen("",ImGuiPopupFlags.AnyPopupId|ImGuiPopupFlags.AnyPopupLevel);
            ImGui.PopID();ImGui.End();
        }
    }
    private void DrawIngredient(uint id,int need,Restock.Demand d,bool incomplete)
    {
        var rows=noteIndex.Find(id).Where(r=>r.Store.Key!="bag").GroupBy(r=>r.Store.Key).ToList();
        var rule=settings.Rules.GetValueOrDefault(id);
        var sources=rows.Select(g=>(g.Key=="bird"?"鸟包":Label(g.Key))+" ×"+g.Sum(x=>x.Item.Count)+(g.First().Store.Cached?" (缓存)":"")+
            (g.First().Included?"":" (范围外)"));
        ImGui.TableNextRow();ImGui.TableNextColumn();
        ImGui.PushID((int)id);
        StockIcon(id,"note");
        if(ImGui.Selectable(Name(id)+"###part")){Open();LookUp(id);}
        if(ImGui.IsItemHovered())ImGui.SetTooltip($"{Name(id)}    点击查找库存\n"+
            $"{(rule==null?"不限品质":Grades[(int)rule.Quality])}    预计取 HQ {d.Hq} / NQ {d.Nq}"+
            (!settings.CanRefill(id)?"    禁止补充":""));
        ItemGroupPopup(id,"note");
        ImGui.PopID();
        ImGui.TableNextColumn();NumericCell(need.ToString());
        ImGui.TableNextColumn();NumericCell(d.Bag.ToString(),d.Bag>=need?Aqua:Gold);
        ImGui.TableNextColumn();ImGui.TextWrapped(string.Join("  ",sources.DefaultIfEmpty(incomplete?"未读全":"—")));
        if(ImGui.IsItemHovered() && rows.Count!=0)
            ImGui.SetTooltip(string.Join("\n",rows.SelectMany(g=>g.Select(x=>
                $"{Label(g.Key)}  {WorkspaceLayout.SlotLabel(g.Key,x.Store.Slots.Length,x.Slot)}  {x.Item.Grade} ×{x.Item.Count}"+
                (x.Store.Cached?$"  缓存于 {x.Store.Time:yyyy-MM-dd HH:mm}":"")+
                (x.Item.Locked?" 已保护":"")+(!StockIndex.Allowed(x.Item,rule?.Quality??Quality.Any)?" 品质不符":"")))));
        ImGui.TableNextColumn();NumericCell(d.Take.ToString(),d.Take>0?Gold:Aqua);
        ImGui.TableNextColumn();NumericCell(incomplete && d.Short>0?"?":d.Short.ToString(),d.Short>0?Amber:Aqua);
    }
}
