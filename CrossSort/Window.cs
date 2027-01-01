using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Textures.TextureWraps;

namespace CrossSort;

public sealed partial class Plugin
{
    private int section, page, focusSlot=-1;
    private uint focus, dragging;
    private string view="bag", saved="";
    private readonly HashSet<uint> selected=new();
    private static readonly string[] Grades=["不限品质","只留 HQ","HQ 优先","只留 NQ","NQ 优先"];
    private float Scale=>ImGuiHelpers.GlobalScale;
    private List<Store> Scope()=>InventoryView.Stores(liveOnly:true).Where(s=>Included(s.Key)).ToList();
    private string Label(string key)=>key switch {ArmoryLayout.Key=>"兵装库","bag"=>"背包","bird"=>"陆行鸟鞍囊","auto"=>"同类集中",_=>LookupRoster.GetValueOrDefault(key)??retainerCache?.Rows.GetValueOrDefault(key)?.Name??"未读取的雇员"};
    private void Select(uint id,int slot,bool multi=false)
    {
        showWarnings=false;bagSelection.Clear();
        if(!multi) selected.Clear();
        if(!selected.Add(id) && multi) selected.Remove(id);
        focus=selected.Contains(id)?id:selected.FirstOrDefault();
        focusSlot=focus==id && view=="bag"?slot:-1;
    }
    private void Change()
    {
        if(retainerBridge!=null)retainerBridge.Snapshot=null;
        analysisResult="";
        noteNeeds=null;
        dirty=true; saved="";
        foreach(var store in stores.Values.ToArray())
        {
            var slots=store.Slots;
            Stack?[]? refreshed=null;
            for(int i=0;i<slots.Length;i++)
            {
                if(slots[i] is not {} item)continue;
                int group=settings.Classify(Info(item.Id),item.Hq);
                if(item.Group==group)continue;
                refreshed??=slots.ToArray();
                refreshed[i]=item with{Group=group};
            }
            if(refreshed!=null)stores[store.Key]=store with{Slots=refreshed};
        }
        if(demo || character==0) return;
        SavePreferences();
        saved="规则已保存";
    }
    private void UpdateRules(Func<Rule,Rule> update)
    {
        var added=selected.Where(id=>!settings.Rules.ContainsKey(id)).ToHashSet();
        ClearConflictingPicks(added,false);
        foreach(var id in selected)
        {
            var value=update(settings.Rules.GetValueOrDefault(id)??new());
            settings.KeepInBag(id,value);
        }
        Change();
    }
    private void AddFavorites(IEnumerable<uint> ids)
    {
        var added=ids.Where(id=>!settings.Rules.ContainsKey(id)).ToHashSet();
        if(added.Count==0)return;
        foreach(var id in added)settings.KeepInBag(id);
        ClearConflictingPicks(added,false);
        Change();
    }
    private void MarkNoBag(IEnumerable<uint> ids,bool enabled,string? target=null)
    {
        var items=ids.ToHashSet();
        foreach(var id in items)settings.SetNoBag(id,enabled,target??settings.HomeFor(id));
        if(enabled)ClearConflictingPicks(items,true);
        Change();
    }
    private string NoBagLabel(string? key)=>key==null?"自动分配":Label(key)+(Included(key)?"":"（未参与）");
    private void NoBagChoices(IEnumerable<uint> ids,bool allowCancel)
    {
        var list=ids.ToArray();
        bool Active(string? key)=>list.All(id=>settings.NoBag.Contains(id) && settings.NoBagTargets.GetValueOrDefault(id)==key);
        if(ImGui.MenuItem("自动分配","",Active(null)))MarkNoBag(list,true,"auto");
        foreach(var key in DepositKeys())
            if(ImGui.MenuItem(NoBagLabel(key)+"###preferred"+key,"",Active(key)))MarkNoBag(list,true,key);
        if(allowCancel && list.Any(settings.NoBag.Contains))
        {
            ImGui.Separator();
            if(ImGui.MenuItem("取消限制，恢复自动"))MarkNoBag(list,false);
        }
    }
    private void NoBagCombo(IEnumerable<uint> ids,string label)
    {
        var keys=ids.Select(id=>settings.NoBagTargets.GetValueOrDefault(id)).Distinct().ToArray();
        ImGui.SetNextItemWidth(180*Scale);
        if(ImGui.BeginCombo(label,keys.Length==1?NoBagLabel(keys[0]):"多个首选仓库"))
        {
            NoBagChoices(ids,false);
            ImGui.EndCombo();
        }
        if(ImGui.IsItemHovered())ImGui.SetTooltip("每次优先存入指定仓库。放不下的部分自动分到其他参与仓库，首选保持不变。");
    }
    private void ClearConflictingPicks(HashSet<uint> ids,bool partialOnly)
    {
        foreach(var p in deposits.Values.Where(p=>ids.Contains(p.Item.Id) && (!partialOnly || p.Partial)).ToArray())
            deposits.Remove(p.Slot);
    }
    private static void Text(string value)=>ImGui.TextUnformatted(value);
    private void Hint(string text)=>ImGui.TextColored(Aqua,text);
    private static void Same()=>ImGui.SameLine();
    private static bool Button(string text,bool on=false)
    {
        if(on) ImGui.PushStyleColor(ImGuiCol.Button,ImGui.GetStyle().Colors[(int)ImGuiCol.ButtonActive]);
        bool pressed=ImGui.Button(text);
        if(on) ImGui.PopStyleColor();
        return pressed;
    }
    private void Draw()
    {
        try
        {
            ulong who=client.IsLoggedIn?player.ContentId:0;
            if(LoadingTransfer(who,Environment.TickCount64))return;
            if(who!=character) {character=who;Reset(false);opened=who!=0 && settings.OpenOnLogin;revealMain=false;}
            PollQuotes(who==0 || demo?0:player.CurrentWorld.RowId);
            UpdateStockDetail();
            if(listing is {} sale)
            {
                if(!SaleOwnerValid(sale)){EndTour("角色或服务器状态改变。");return;}
                if(!gui.GameUiHidden){Style();DrawListing(sale);}
                return;
            }
            if(ipcRequest is {State:"running"} ongoing && !Running)ongoing.Stop();
            if(ipcRequest is {State:"review"} request &&
               request.Check(who,client.TerritoryType,Environment.TickCount64,!IpcReady || IpcConflict))
            {
                if(!gui.GameUiHidden){Style();DrawStockReview(request);}
                return;
            }
            // Both the preferences board and its analysis draft own a drag
            // across frames, just like the two advanced routing views.
            if((!opened || section!=1 && !InRoutes && !InClassic) &&
               (depotSelection.Count!=0 || movingGroup!=0))ClearDepotSelection();
            if(!opened && !Visible("RetainerList"))sortChoice.Reset();
            if(ReviewingExchangeKit && (!opened || section!=GalleryPage || galleryTab!=ExchangePage || !GalleryReady))
                ResetExchangeKitReview();
            if(gearJob is {} gear){Style();DrawGearRun(gear);return;}
            if(native!=null && !Running)
            {
                if(native.Shopping!=null && !gui.GameUiHidden){Style();DrawProcurement(native);return;}
                if(native.Gathering!=null && !gui.GameUiHidden){Style();DrawProduction();}
                return;
            }
            bool notebook=!demo && character!=0 && settings.ShowRecipeNote && !gui.GameUiHidden &&
                !Running && !sortDialog && error=="" && (noteResult || Visible("RecipeNote"));
            if(order!=null && (Running || sortDialog || (orderRecipe!=0?!notebook:!opened)))ClearPartnerOrder();
            if(!notebook){CloseInline();noteExpanded=false;nextLayout=0;}
            if(!Running && (production!=null || productionResult!="") && !gui.GameUiHidden)
            {
                Style();DrawProduction();
                if(production!=null)return;
                Unstyle();
            }
            if(!notebook && !opened && !HasSuggestion && (demo || character==0 || !Visible("RetainerList")))
            {
                dragging=0;sortDialog=false;return;
            }
            Style();
            if(HasSuggestion && !Running && !sortDialog && !gui.GameUiHidden)DrawSuggestion();
            if(!opened && !notebook) {dragging=0;DrawListButtons();return;}
            if(run is {} active && error==""){DrawExecution(active);return;}
            if((tour is {Running:true} || gate!=null) && error==""){DrawTour(tour);return;}
            if(!demo && error=="" && Environment.TickCount64>=nextRead)
            {
                nextRead=Environment.TickCount64+500;
                Refresh();
            }
            if(notebook && SelectedFormula() is {} recipe)
            {
                DrawRecipePanel(recipe);
                if(Running)return;
            }
            OrderDialog();
            if(Running || production!=null)return;
            if(!opened){dragging=0;DrawListButtons();return;}
            if(!sortDialog && !notebook && !demo && character!=0 && Visible("RetainerList"))
            {
                DrawListButtons();
                if(Running)return;
            }
            var available=ImGui.GetIO().DisplaySize-new Vector2(20);
            ImGui.SetNextWindowSizeConstraints(Vector2.Min(available,new Vector2(800,520)*Scale),available);
            ImGui.SetNextWindowSize(Vector2.Min(available,new Vector2(1140,716)*Scale),ImGuiCond.FirstUseEver);
            // A collapsed window is still open, but Begin skips Contents and the
            // pending review. Consume the request here, even after a reading tour.
            if(revealMain)
            {
                ImGui.SetNextWindowCollapsed(false,ImGuiCond.Always);
                ImGui.SetNextWindowFocus();
                revealMain=false;
            }
            if(!ImGui.Begin("跨仓整理###CrossSort04",ref opened)) {ImGui.End();return;}
            try { Contents(); } finally { ImGui.End(); }
        }
        catch(Exception e)
        {
            if(listing!=null)EndTour("市场上架窗口异常，已停止。");
            if(error=="") log.Error(e,"CrossSort 读取或显示失败");
            error="读取暂停，详情见 /xllog。点击重新读取再试。";
        }
        finally { Unstyle(); }
    }
    private void BellBar()
    {
        if(demo || character==0) {ImGui.TextColored(Gold,status);return;}
        if(bellSession.Phase!=BellPhase.Engaged)
        {
            if(bellSession.Searching)
            {
                if(Button(bellWalk.Walking!=GearNavigation.Manual?"停止寻路":"停止找铃")) {StopBell();nextBellPoll=0;}
            }
            else if(bellSession.Phase!=BellPhase.Opening)
            {
                if(Button(settings.WalkToBell && settings.GearPath!=GearNavigation.Manual?"寻路并开铃":"自动开铃")) StartBell();
            }
            if(bellSession.Phase!=BellPhase.Opening) Same();
            ImGui.TextColored(bellSession.Phase==BellPhase.Stopped?Amber:Gold,
                bellSession.Message.Length>0?bellSession.Message:"正在检查附近的雇员铃…");
        }
        if(status.Length>0) ImGui.TextColored(Gold,status);
        if(detail!="" && bellSession.Phase==BellPhase.Engaged) ImGui.TextDisabled(detail);
    }
    private void Grid(Stack?[] slots, Stack?[] other,bool after,float size)
    {
        ImGui.PushID(after?1:0);
        ImGui.BeginGroup();
        var list=ImGui.GetWindowDrawList();
        for(int slot=page*35;slot<Math.Min(slots.Length,page*35+35);slot++)
        {
            if(slot%5!=0) ImGui.SameLine(0,3*Scale);
            ImGui.PushID(slot);
            var pos=ImGui.GetCursorScreenPos();
            var end=pos+new Vector2(size);
            var x=slots[slot];
            bool bagCell=view=="bag" && !after;
            bool saleSource=!demo && !after && section is 0 or 4 or 5 && view!=ArmoryLayout.Key;
            var cell=new Cell(view,slot);
            bool source=bagCell && !BagOnlyPreview && !settings.TransitOnly;
            bool marked=source && deposits.TryGetValue(slot,out var pick) && ValidPick(pick);
            ImGui.InvisibleButton("slot",new Vector2(size));
            bool hover=ImGui.IsItemHovered();
            if(hover && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && saleCells.Count>0 &&
                (!ImGui.GetIO().KeyCtrl || !saleSource || x is not {Locked:false} || view=="bag" && ImGui.GetIO().KeyShift))
            {
                if(x==null)ClearGridSelection();
                else saleCells.Clear();
            }
            list.AddRectFilled(pos,end,ImGui.GetColorU32(Rgb(colors.Edge)),6);
            list.AddRectFilled(pos+Vector2.One,end-Vector2.One,ImGui.GetColorU32(Rgb(colors.Field)),5);
            if(x!=null)
            {
                uint icon=Info(x.Id).Icon;
                if(icon!=0)
                {
                    var wrap=textures.GetFromGameIcon(new GameIconLookup(icon,x.Hq,true)).GetWrapOrEmpty();
                    list.AddImage(wrap.Handle,pos+Vector2.One,end-Vector2.One);
                }
                if(x.Count>1)
                {
                    string count=x.Count.ToString();
                    Vector2 at=end-ImGui.CalcTextSize(count)-new Vector2(2);
                    list.AddText(at+Vector2.One,0xff000000,count);
                    list.AddText(at,0xffffffff,count);
                }
                if(x.Hq) {list.AddText(pos+new Vector2(2),0xff000000,"H");list.AddText(pos+Vector2.One,0xff95ebff,"H");}
                if(hover && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    if(view=="bag" && ImGui.GetIO().KeyShift)
                    {
                        dragging=0;
                        dropItems=[];collapseSlot=-1;
                        AddFavorites([x.Id]);
                        Select(x.Id,after?-1:slot);
                    }
                    else if(saleSource && !x.Locked && ImGui.GetIO().KeyCtrl)
                    {
                        ToggleSaleCell(slot,x);
                        if(source && bagSelection.ContainsKey(slot))dropItems=Sources(slot,x);
                    }
                    else if(bagCell && !x.Locked && Ordered(view))
                    {
                        bool ctrl=ImGui.GetIO().KeyCtrl;
                        if(source && !ctrl && bagSelection.Count>1 && bagSelection.ContainsKey(slot))collapseSlot=slot;
                        else SelectSource(slot,x,ctrl);
                        if(bagSelection.ContainsKey(slot))
                        {
                            dropItems=source?Sources(slot,x):[];
                            dragging=!ctrl && bagSelection.Count==1?x.Id:0;
                        }
                    }
                    else
                    {
                        bool multi=ImGui.GetIO().KeyCtrl;
                        Select(x.Id,after?-1:slot,multi);
                        if(!multi && !x.Locked && view=="bag" && Ordered(view))dragging=x.Id;
                    }
                }
                if(hover && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    if(saleSource && saleCells.TryGetValue(cell,out var picked) && CurrentSaleCell(picked))FocusSaleCells(slot);
                    else if(bagCell && !x.Locked && Ordered(view) && !bagSelection.ContainsKey(slot))SelectSource(slot,x,false);
                    else if(!selected.Contains(x.Id))Select(x.Id,after?-1:slot);
                    else {focus=x.Id;focusSlot=view=="bag" && !after?slot:-1;}
                    ImGui.OpenPopup("keep");
                }
                if(hover && (dropItems.Length==0 || !ImGui.IsMouseDragging(ImGuiMouseButton.Left,4)))
                {
                    ImGui.BeginTooltip();
                    ImGui.TextColored(Gold,$"{Name(x.Id)}   {x.Grade} × {x.Count}   ·   #{x.Id}");
                    if(x.Locked)Hint("本次预览 · 此格受保护，原位保留");
                    else Movement(x.Id,x.Hq);
                    DrawHeldSummary(x);
                    ImGui.Separator();
                    string group=settings.GroupName(x.Group),family=Info(x.Id).FamilyName;
                    ImGui.TextDisabled("分类 · "+group+(family==group || string.IsNullOrWhiteSpace(family)?"":" › "+family));
                    if(settings.ItemGroups.GetValueOrDefault(x.Id)==x.Group && x.Group!=0)Hint("单品指定分类");
                    else if(x.Group>=1000 && !settings.Classes[x.Group].AfterPreset)
                    {
                        int presetMatch=settings.Priority.FirstOrDefault(g=>InitialGroups.Known(g) && settings.MatchesGroup(g,Info(x.Id),x.Hq));
                        Hint(presetMatch==0?"自定义分类":"自定义组优先于预设「"+settings.GroupName(presetMatch)+"」");
                    }
                    var reason=SourceLabel(Info(x.Id));
                    if(Info(x.Id).Evidence is {Length:>0} evidence)ImGui.TextDisabled("识别依据 · "+evidence);
                    if(reason!="")ImGui.TextColored(Aqua,reason);
                    if(settings.ItemHomes.TryGetValue(x.Id,out var home))ImGui.TextDisabled("单品偏好 · 首选 "+DestinationLabel(home));
                    else if(settings.HomeFor(x.Id)==null && settings.Recommended(x.Group) &&
                        plan.AutoHomes?.GetValueOrDefault(settings.RouteOwner(x.Group)) is {} shifted && shifted!=settings.PrimaryOf(x.Group))
                        ImGui.TextDisabled($"自动腾位 · 本次主仓 {DestinationLabel(shifted)}，原推荐 {DestinationLabel(settings.PrimaryOf(x.Group))}");
                    else if(settings.HomeFor(x.Id)==null && settings.PrimaryOf(x.Group) is var destination && destination!="auto")
                        ImGui.TextDisabled($"分类偏好（{(settings.Recommended(x.Group)?"自动推荐":"手动指定")}）· 首选 {DestinationLabel(destination)}");
                    var later=settings.Supplements(x,Info(x.Id)).Distinct().Select(DestinationLabel).ToArray();
                    if(later.Length>0)ImGui.TextDisabled("满仓备选 · "+string.Join("、",later));
                    if(settings.NoBag.Contains(x.Id))ImGui.TextDisabled("背包规则 · 不放入背包，首选 "+NoBagLabel(settings.NoBagTargets.GetValueOrDefault(x.Id)));
                    else
                    {
                        BagSourceHint(x.Id);
                        if(view=="bag" && !settings.Rules.ContainsKey(x.Id))ImGui.TextDisabled("Shift + 左键加入常用");
                    }
                    if(marked)ImGui.TextColored(Gold,"本次存入请求 · "+DepositTarget(slot));
                    if(saleSource && !x.Locked)ImGui.TextDisabled("Ctrl + 左键跨仓多选，右键批量上架");
                    ImGui.EndTooltip();
                }
            }
            if(ImGui.IsMouseHoveringRect(pos,end) && view=="bag" && dragging!=0 && Ordered(view) && ImGui.IsMouseReleased(ImGuiMouseButton.Left)
                && slot!=focusSlot && ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).Length()>4)
            {
                Select(dragging,slot);
                UpdateRules(r=>r with {Pin=slot,Front=false});
                dragging=0;
            }
            bool chosen=x!=null && (saleSource && saleCells.Count>0?
                saleCells.TryGetValue(cell,out var offer) && CurrentSaleCell(offer):
                bagCell && bagSelection.Count>0?
                bagSelection.TryGetValue(slot,out var exact) && ValidPick(exact):
                selected.Contains(x.Id) && (!source || selected.Count>1 || focusSlot<0 || slot==focusSlot));
            bool changed=slots[slot]!=other[slot];
            bool match=section!=2 && search!="" && x!=null && (Name(x.Id).Contains(search,StringComparison.OrdinalIgnoreCase) || x.Id.ToString().Contains(search));
            if(section!=2 && !chosen && !hover && ((changesOnly && !changed) || search!="" && !match))
                list.AddRectFilled(pos,end,ImGui.GetColorU32(Rgb(colors.Base) with{W=0.68f}),5*Scale);
            if(hover || chosen || match)
                list.AddRect(pos,end,ImGui.GetColorU32(Gold),5*Scale,ImDrawFlags.None,2*Scale);
            else if(section==2 && x!=null && settings.Rules.ContainsKey(x.Id))
                list.AddRect(pos,end,ImGui.GetColorU32(Aqua),5,ImDrawFlags.None,2*Scale);
            bool showChange=section!=2 && changed && x!=null && !hover && !chosen && !match;
            if(x!=null && settings.NoBag.Contains(x.Id))
            {
                var at=new Vector2(pos.X+2*Scale,end.Y-ImGui.GetTextLineHeight()-2*Scale);
                list.AddRectFilled(at,at+ImGui.CalcTextSize("仓"),ImGui.GetColorU32(Gold),3*Scale);
                list.AddText(at,ImGui.GetColorU32(Rgb(colors.Panel)),"仓");
            }
            if(marked)
            {
                var corner=new Vector2(end.X-8*Scale,pos.Y+8*Scale);
                list.AddCircleFilled(corner,7*Scale,ImGui.GetColorU32(Aqua));
                uint check=ImGui.GetColorU32(Rgb(colors.Panel));
                list.AddLine(corner+new Vector2(-4,0)*Scale,corner+new Vector2(-1,3)*Scale,check,2*Scale);
                list.AddLine(corner+new Vector2(-1,3)*Scale,corner+new Vector2(4,-3)*Scale,check,2*Scale);
            }
            else if(showChange)
            {
                var mark=after?0xffcce86eu:0xff5ea8ffu;
                var corner=new Vector2(end.X,pos.Y);
                list.AddTriangleFilled(corner,corner-new Vector2(12,0)*Scale,corner+new Vector2(0,12)*Scale,mark);
            }
            if(ImGui.BeginPopup("keep"))
            {
                ImGui.TextColored(Gold,selected.Count>1?$"已选 {selected.Count} 种":Name(focus));
                if(!demo && selected.Count==1 && x!=null && focus==x.Id && focus>19 && HasPickupSource(focus) &&
                    ImGui.MenuItem("快捷取货…"))OpenQuickPickup(focus,x.Hq);
                if(x is {Locked:false} && (saleSource || !demo && bagCell && Ordered(view)))
                    SaleCellMenu(slot,x,saleSource && saleCells.ContainsKey(cell));
                ItemGroupMenu(selected);
                if(x!=null)PreferenceMenu(x);
                bool kept=selected.All(settings.Rules.ContainsKey);
                bool excluded=selected.All(settings.NoBag.Contains);
                if(ImGui.MenuItem("留在背包（常用）",view=="bag" && selected.Count==1?"Shift+左键":"",kept,!kept))
                    AddFavorites(selected);
                if(ImGui.IsItemHovered())ImGui.SetTooltip("保留背包现有数量和品质。可在右侧调整数量、品质和位置。");
                if(ImGui.BeginMenu(excluded?"不放入背包（已启用）":"不放入背包"))
                {
                    ImGui.TextDisabled("长期首选 · 满仓自动转存");
                    NoBagChoices(selected,true);
                    ImGui.EndMenu();
                }
                ImGui.Separator();
                if(source && x is {Locked:false} && Ordered("bag"))DepositMenu(slot,x);
                if(selected.Count==1 && ImGui.MenuItem("查找库存与配方"))LookUp(focus);
                if(selected.Count==1 && x is {Group:>0} && ImGui.MenuItem("高级分类…"))OpenClass(x.Group);
                ImGui.EndPopup();
            }
            ImGui.PopID();
        }
        ImGui.EndGroup();
        ImGui.PopID();
    }
    private void Inspector()
    {
        ImGui.TextColored(Gold,selected.Count>1?$"批量设置 {selected.Count} 种物品":Name(focus));
        if(IsCrossMode && selected.Count==1 && GearIndex.Candidate(Info(focus)) && Included(view))
        {
            if(Button("查看装备用途")){Navigate(GearPage,focus);return;}
        }
        if(RetainerOnlyPreview)
        {
            var info=Info(focus);
            if(info.GearBox)Hint(info.BoxLevel==int.MaxValue?"装备与武器箱":$"装备与武器箱    品级 {info.BoxLevel}");
            ImGui.TextWrapped("只在该雇员仓内换位。右键可调整分类组。");
            return;
        }
        if(!BagOnlyPreview && !settings.TransitOnly && view=="bag" && focusSlot>=0 && stores["bag"].Slots[focusSlot] is {Locked:false} current &&
           current.Id==focus && Ordered("bag"))
        {
            bool marked=deposits.TryGetValue(focusSlot,out var pick) && ValidPick(pick);
            var rows=Sources(focusSlot,current);
            if(Button(rows.Length>1?$"仅本次存入 {rows.Length} 格…":"仅本次存入…"))EditDeposits(rows);
            if(rows.Length==1)
            {
                Same();Text($"{current.Grade}   {DepositPick.Position(focusSlot)}");
                if(marked)Hint("本次入库 "+DepositTarget(focusSlot));
            }
            ImGui.Separator();
        }
        if(selected.Count==1 && settings.ItemHomes.TryGetValue(focus,out var home))
        {
            ImGui.TextColored(Gold,"单品偏好 · 余量首选 "+DestinationLabel(home));
            Flow("取消首选");if(ImGui.SmallButton("取消首选")){SaveHome(selected,null);return;}
        }
        ImGui.TextDisabled("单品规则 · 同时适用于 HQ 和 NQ");
        bool excluded=selected.All(settings.NoBag.Contains);
        bool enabled=selected.All(settings.Rules.ContainsKey);
        bool automatic=selected.All(id=>!settings.NoBag.Contains(id) && !settings.Rules.ContainsKey(id));
        if(ViewTab("跟随整理规则",automatic))
        {
            foreach(var id in selected){settings.SetNoBag(id,false);settings.Rules.Remove(id);}
            Change();return;
        }
        Flow("留在背包");if(ViewTab("留在背包",enabled)){AddFavorites(selected);return;}
        Flow("不放入背包");if(ViewTab("不放入背包",excluded)){MarkNoBag(selected,true);return;}
        if(ImGui.IsItemHovered())ImGui.SetTooltip("替换常用和固定位置设置，取消同种物品的部分存入计划。");
        if(section==2 && PreferenceControls())return;
        if(!enabled)
        {
            if(excluded)NoBagCombo(selected,"首选仓库");
            ImGui.TextWrapped(excluded?"首选仓满了或不可用时，自动转存到其他参与仓库。选「跟随整理规则」可取消禁放。":
                automatic?"已启用清单和备料仍会保留所需物品。选「留在背包」可设置常用数量、品质和位置。":"已选物品的规则不同，点击上方按钮统一设置。");
            return;
        }
        var rule=settings.Rules.GetValueOrDefault(focus)??new();
        if(Button("排在前列",rule.Front)) UpdateRules(r=>r with {Front=!rule.Front,Pin=-1});
        if(selected.Count==1 && Ordered("bag") && (focusSlot>=0 || rule.Pin>=0))
        {
            Same();
            if(Button(rule.Pin>=0?$"取消固定 {rule.Pin+1}":$"固定 {focusSlot+1}",rule.Pin>=0))
                UpdateRules(r=>r with {Pin=rule.Pin>=0?-1:focusSlot,Front=false});
        }
        if(BagOnlyPreview)
        {
            ImGui.TextWrapped("按分类向前排满，固定格和保护格除外。数量、品质补充和转存请在跨仓整理时设置。");
            return;
        }
        int amount=rule.Amount;
        bool compactQuantity=ImGui.GetContentRegionAvail().X<304*Scale;
        ImGui.SetNextItemWidth((compactQuantity?105:125)*Scale);
        if(ImGui.InputInt("保留数量",ref amount))UpdateRules(r=>r with {Amount=Math.Clamp(amount,0,999999)});
        if(!compactQuantity)Same();
        if(Button("99")) UpdateRules(r=>r with {Amount=99});
        Same(); if(Button("全部"))UpdateRules(r=>r with {Amount=0});
        if(rule.Amount==0)ImGui.TextDisabled("0 表示保留背包现有数量与品质。");
        int grade=(int)rule.Quality;
        ImGui.SetNextItemWidth(140*Scale);
        if(ImGui.Combo("品质",ref grade,Grades,Grades.Length))
            UpdateRules(r=>r with {Quality=(Quality)grade});
        bool refill=rule.Refill;
        if(ImGui.Checkbox("不足时从参与仓库补充",ref refill)) UpdateRules(r=>r with {Refill=refill});
        if(rule.Quality is Quality.HqFirst or Quality.NqFirst)
            ImGui.TextDisabled("优先品质不足时才用另一种，分格存放。");
        if(plan.Result.TryGetValue("bag",out var bag))
        {
            int Total(bool hq)=>bag.Where(x=>x?.Id==focus && x.Hq==hq).Sum(x=>x!.Count);
            Hint($"背包预计  HQ {Total(true)}  +  NQ {Total(false)}  =  {Total(true)+Total(false)}");
        }
    }
    private void Movement(uint id,bool? grade=null)
    {
        bool local=BagOnlyPreview || RetainerOnlyPreview || LocalFreePlan;
        string? unavailable=dirty?"预览正在更新":
            !local && (requiresRead || MissingScope)?"库存待核对，暂无完整预览":
            plan.Block!=null || plan.Warnings.FirstOrDefault()?.StartsWith("预览未应用")==true?"预览未应用，保留原布局":
            grade!=null && !plan.Result.ContainsKey(view)?"本仓未参与，原位保留":null;
        if(unavailable!=null){ImGui.TextColored(Amber,unavailable);return;}
        if(grade!=null && view=="bag" && plan.Transit!=null){Hint("本次预览 · 背包仅中转，原有物品和位置不变");return;}
        foreach(bool hq in new[]{false,true})
        {
            if(grade!=null && grade!=hq)continue;
            var rows=PreviewMovement.Compare(id,hq,previewStores.Values,plan).ToArray();
            if(rows.Length==0)continue;
            bool cross=rows.Any(r=>r.Delta!=0);
            string reason=grade!=null && view!="bag"?"":
                rows.FirstOrDefault(r=>r.Key=="bag")?.RetentionReason(plan,previewStores,settings,supplyTree,Info)??"";
            string title=grade==null?(hq?"HQ":"NQ"):plan.PartialSort?"本次预览（部分整理）":"本次预览";
            if(cross)title+=" · 跨仓调动";
            if(grade!=null && !cross && rows.FirstOrDefault(r=>r.Key==view) is {} here)
            {
                Hint(title+" · "+here.Describe());
                if(reason!="")ImGui.TextColored(Gold,"留包原因 · "+reason);
                continue;
            }
            ImGui.TextColored(Gold,title);
            foreach(var row in rows)
            {
                if(grade!=null && row.Key!=view && !row.Changed)continue;
                ImGui.TextColored(row.Delta<0?Amber:row.Delta>0?Aqua:Rgb(colors.Ink),row.Describe());
            }
            if(reason!="")ImGui.TextColored(Gold,"留包原因 · "+reason);
        }
    }
}
