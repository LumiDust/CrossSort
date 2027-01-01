using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Lumina.Excel.Sheets;

namespace CrossSort;

public sealed partial class Plugin
{
    private Dictionary<uint,List<Formula>>? formulas;
    private Dictionary<uint,List<Formula>> Recipes=>formulas??=Formula.Index(data.GetExcelSheet<Recipe>());
    private StockIndex stockIndex=new([], _=>false);
    private string stockQuery="";
    private int stockFilter,stockPage,productTarget,recipeChoice;
    private uint stockItem,backProduct;
    private bool refreshResults=true,missingOnly,showAllSupplies,treeMode=true;
    private SupplyTree supplyTree=new();
    private readonly HashSet<uint> folded=[];
    private (StockIndex Stock,uint Id,int Goal,int Choice)? treeKey;
    private SupplyTree draft=new();
    private uint[] stockMatches=[];
    private uint[]? productNames;
    private int indexedNames;
    private Plan CrossPlan(List<Store> source,Stack?[]? original=null,bool applyingPicks=true,bool quick=false,Options? proposal=null,QuickGoal? goal=null)
    {
        var settings=proposal??this.settings;
        if(goal is {OnlySpace:true} && (deposits.Count!=0 || delivered.Count!=0 || settings.TransitOnly))
            return new(source.ToDictionary(s=>s.Key,s=>s.Slots),["预览未应用，请先清除「本次入库」并勾选背包。"]);
        if(settings.TransitOnly)return Planner.Build(source,settings,Name,Info);
        if(goal!=null && (goal.Returns!=null || deposits.Count==0 && delivered.Count==0))
        {
            var before=source.ToDictionary(s=>s.Key,s=>s.Slots);
            if(goal.Limits!=null && (!before.TryGetValue("bag",out var pack) || journal?.CanReturn(goal,pack)!=true))
                return new(before,["预览未应用，取货记录或同品质库存已变化，请重新选择归还余量。"]);
            if(deposits.Count!=0 || delivered.Count!=0)
                return new(before,["预览未应用，请先完成或清除「本次入库」，再腾空或归还清单。"]);
            return QuickStorage.Build(source,settings,Name,Schedule.Copy(before),[],[],
                settings.Targets.Count==0?null:Recipes,Info,goal);
        }
        Plan Allocate(List<Store> input)=>Planner.Build(input,settings,Name,Info,original,
            settings.Targets.Count==0?null:Recipes);
        if(!applyingPicks || deposits.Count==0 && delivered.Count==0)
            return quick?Deposits.Build(source,settings,Name,[],new Dictionary<Cell,Stack>(),facts:Info,recipes:settings.Targets.Count==0?null:Recipes,quick:true):Allocate(source);
        if(!demo && deposits.Values.Any(p=>!Ordered("bag") || displayOrders["bag"].PhysicalAt(p.Slot)!=p.Physical))
            return new(source.ToDictionary(s=>s.Key,s=>s.Slots),["预览未应用，入库格位已变化，请重新选择。"]);
        return Deposits.Build(source,settings,Name,deposits.Values,delivered,Info,original,settings.Targets.Count==0?null:Recipes,quick,goal);
    }

    private void ResetSupplyWindow()
    {
        kitIndex=0;kitNotice="";kitCopy=null;kitPreview=null;tripEditor=null;returnDraft=null;tripIdsSaved=false;
        stockQuery="";stockPage=stockFilter=0;treeKey=null;showAllSupplies=false;
        supplyTree=new();draft=new();folded.Clear();stockItem=backProduct=0;
        stockMatches=[];refreshResults=true;stockIndex=new([], _=>false);
    }
    private void PickProduct(uint id)
    {
        stockItem=id;showAllSupplies=false;
        var setting=settings.Targets.GetValueOrDefault(id);
        var choices=Recipes.GetValueOrDefault(id);
        recipeChoice=Math.Max(0,choices?.FindIndex(x=>x.Id==(setting?.RecipeId??settings.RecipeChoices.GetValueOrDefault(id)))??0);
        int keep=settings.Rules.GetValueOrDefault(id)?.Amount??0;
        productTarget=setting?.Amount??(keep>0?Math.Min(keep,9999):choices?[0].Yield??1);
    }
    private void LookUp(uint id)
    {
        section=6;stockFilter=1;stockPage=0;backProduct=0;
        stockQuery=id.ToString();refreshResults=true;PickProduct(id);
    }
    private bool LowStock(uint id)
    {
        var rule=settings.Rules.GetValueOrDefault(id);
        int amount=settings.Targets.GetValueOrDefault(id)?.Amount??rule?.Amount??0;
        return amount>0 && stockIndex.Stock(id,rule)<amount;
    }
    private void SupplyShortcut()
    {
        bool ready=!MissingScope && !requiresRead;
        var low=ready?settings.Targets.Keys.Concat(settings.Rules.Keys.Where(id=>Info(id).Category is 44 or 46))
            .Distinct().Where(LowStock).ToArray():[];
        if(low.Length==0)return;
        Flow(134*Scale);
        if(Button($"成品不足  {low.Length} 种",true))LookUp(low[0]);
        if(low.Length>0 && ImGui.IsItemHovered())ImGui.SetTooltip("整理范围内库存不足\n"+string.Join("、",low.Select(Name)));
    }
    private void StockIcon(uint id,string? groupScope=null,bool useSelection=false)
    {
        var at=ImGui.GetCursorScreenPos();
        var size=new Vector2(ImGui.GetFrameHeight());
        ImGui.Dummy(size);
        if(ImGui.IsItemVisible() && Info(id).Icon>0)
        {
            var icon=textures.GetFromGameIcon(new GameIconLookup(Info(id).Icon,false,true)).GetWrapOrEmpty();
            ImGui.GetWindowDrawList().AddImage(icon.Handle,at,at+size);
        }
        if(groupScope!=null)ItemGroupPopup(id,"icon"+groupScope,useSelection);
        Same();
    }
    private void SupplyStatus()
    {
        var missing=MissingStock().Select(k=>k=="roster"?"雇员名单":Label(k)).ToList();
        int cached=LookupStores().Count(s=>s.Cached);
        if(cached!=0)ImGui.TextColored(Gold,$"含 {cached} 份本机库存缓存，格位和数量以上次读取为准。执行前需核对。");
        if(cacheIssue!="")ImGui.TextColored(Amber,cacheIssue);
        if(missing.Count>0 || requiresRead)
            ImGui.TextColored(Amber,(requiresRead?"需重新读取   ":"")+(missing.Count>0?"未读  "+string.Join("、",missing)+"    ":"")+"下方按钮更新勾选范围，未读不代表没有");
        else if(!InKits)Hint("查找包含范围外的已读库存    备料只计算勾选范围    点击仓库格位定位");
    }
    private void SupplyWindow()
    {
        var collection=GalleryInventory();
        ImGui.SetNextItemWidth(246*Scale);
        if(ImGui.InputTextWithHint("##stock","搜全部已读库存和配方 · 物品名或 ID",ref stockQuery,80))
        {
            showAllSupplies=false;refreshResults=true;stockPage=0;stockItem=backProduct=0;
        }
        if(stockQuery!=""){Same();if(Button("清除搜索")){stockQuery="";showAllSupplies=false;stockItem=backProduct=0;stockPage=0;refreshResults=true;}}
        if(stockFilter==0)stockFilter=1;
        string[] filters=["","全部库存",$"备料中  {settings.Targets.Count}"];
        for(int i=1;i<filters.Length;i++)
        {
            Flow(filters[i]);
            if(ViewTab(filters[i],stockQuery=="" && stockFilter==i))
            {
                stockQuery="";stockFilter=i;stockPage=0;showAllSupplies=i==2;stockItem=backProduct=0;refreshResults=true;
            }
        }
        Flow("物资清单");if(Button("物资清单")){ShowKits();return;}
        if(ImGui.IsItemHovered())ImGui.SetTooltip("前往存放偏好，管理背包常用和清单。");
        SupplyStatus();
        var panes=Panes(265,450,490,0.34f);
        if(Panel("##supplyItems",panes.Width,panes.Height))StockResults(collection);
        EndPanel();if(!panes.Stacked)Same();
        if(Panel("##supplyDetail",0,panes.Detail))
        {
            if(showAllSupplies && settings.Targets.Count>0)SupplySummary();
            else if(stockItem!=0)SupplyDetail(stockItem,collection);
            else ImGui.TextWrapped("选择左侧物品查看库存。也可以直接搜索成品名称，在没有库存时查看制作配方。");
        }
        EndPanel();
    }
    private void StockResults(CollectionIndex collection)
    {
        const int perPage=25;
        string query=stockQuery.Trim();
        bool numeric=uint.TryParse(query,out var number);
        if(query!="")
            productNames??=Recipes.Keys.Concat(Recipes.Values.SelectMany(v=>v).SelectMany(f=>f.Materials.Keys)).Distinct().ToArray();
        if(query!="" && !numeric && productNames!=null)
        {
            // Warm names in small slices on the framework thread, only on demand.
            int end=Math.Min(indexedNames+180,productNames.Length);
            if(indexedNames<end)
            {
                while(indexedNames<end)Name(productNames[indexedNames++]);
                refreshResults=true;
            }
            if(indexedNames<productNames.Length)ImGui.TextDisabled("正在索引成品名称…");
        }
        if(refreshResults)
        {
            var known=collection.Ids.Concat(settings.Rules.Keys).Concat(settings.Targets.Keys).Concat(settings.Handy);
            IEnumerable<uint> candidates=query!=""?known.Concat((productNames??[]).Take(numeric?int.MaxValue:indexedNames))
                .Where(i=>numeric?i==number:Name(i).Contains(query,StringComparison.OrdinalIgnoreCase)):
                stockFilter switch
                {
                    2=>settings.Targets.Keys,_=>collection.Ids
                };
            stockMatches=candidates.Distinct().OrderByDescending(i=>LowStock(i))
                .ThenByDescending(stockIndex.ById.ContainsKey).ThenBy(Name).ToArray();
            refreshResults=false;
            if(!showAllSupplies && stockItem==0 && stockMatches.Length>0)PickProduct(stockMatches[0]);
        }
        int pages=Math.Max(1,(stockMatches.Length+perPage-1)/perPage);
        stockPage=Math.Min(stockPage,pages-1);
        if(settings.Targets.Count>0 && Button("全部备料汇总",showAllSupplies))showAllSupplies=true;
        Text($"{stockMatches.Length} 种   {stockPage+1} / {pages}");
        if(pages>1)
        {
            Same();if(Button("上一页") && stockPage>0)stockPage--;
            Same();if(Button("下一页") && stockPage+1<pages)stockPage++;
        }
        ImGui.Separator();
        if(stockMatches.Length==0)ImGui.TextWrapped(query!=""?"已读仓库和配方中暂无匹配。":
            "暂无物品。");
        foreach(uint id in stockMatches.Skip(stockPage*perPage).Take(perPage))
        {
            ImGui.PushID((int)id);
            StockIcon(id,"stock");
            string suffix=LowStock(id) && !MissingScope && !requiresRead?
                settings.Targets.ContainsKey(id)?"  · 成品不足":"  · 常用不足":"";
            int total=stockIndex.Find(id).Sum(x=>x.Item.Count);
            string count=total==0 && collection.Find(id) is [var found,..]?found.Label:$"×{total}";
            if(ImGui.Selectable($"{Name(id)}   {count}{suffix}###result",!showAllSupplies && stockItem==id,ImGuiSelectableFlags.None,
                new Vector2(0,ImGui.GetFrameHeight())))
            {backProduct=0;PickProduct(id);}
            if(ImGui.IsItemHovered())
            {
                string goal=settings.Targets.TryGetValue(id,out var t)?$"\n备料成品目标 {t.Amount}，不改变背包保留量":"";
                ImGui.SetTooltip($"{Name(id)}  #{id}    普通仓库 {total} 个{goal}\n右键加入物资清单或自定义分组");
            }
            ItemGroupPopup(id,"stock");
            ImGui.PopID();
        }
    }
    private void SupplyDetail(uint id,CollectionIndex collection)
    {
        if(backProduct!=0 && Button("返回  "+Name(backProduct))){PickProduct(backProduct);backProduct=0;return;}
        StockIcon(id,"detail");ImGui.TextColored(Gold,$"{Name(id)}   #{id}");
        ItemGroupPopup(id,"detail");
        var rule=settings.Rules.GetValueOrDefault(id);
        Flow("背包设置");if(Button("背包设置")){EditBagPreference(id);return;}
        if(liveRules.Exchanges.ForToken(id).Count!=0)
        {
            Flow("可兑换装备");
            if(Button("可兑换装备")){OpenExchangeToken(id);return;}
        }
        if(!demo && id>19 && stockIndex.Find(id).Any(x=>x.Store.Key!="bag"))
        {
            Flow("快捷取货…");
            if(Button("快捷取货…")){OpenQuickPickup(id,null);return;}
        }
        BagSourceHint(id);
        bool noBag=settings.NoBag.Contains(id);
        if(ImGui.Checkbox("不放入背包",ref noBag))MarkNoBag([id],noBag);
        if(stores["bag"].Slots.Any(s=>s?.Id==id)){Same();if(Button("仅本次存入…"))OpenDepositList(id);}
        if(noBag)NoBagCombo([id],"首选仓库");
        DrawItemMarket(id);
        DrawStockBand(id);
        foreach(var g in stockIndex.Find(id).GroupBy(x=>x.Store.Key))
        {
            var first=g.First();
            int nq=g.Where(x=>!x.Item.Hq).Sum(x=>x.Item.Count),hq=g.Sum(x=>x.Item.Count)-nq;
            ImGui.PushID(g.Key);
            string place=first.Store.Cached || Ordered(g.Key)?WorkspaceLayout.SlotLabel(g.Key,first.Store.Slots.Length,first.Slot):"原槽 "+(first.Slot+1);
            string location=$"{Label(g.Key)}  ·  {place}"+(g.Count()>1?$" 等 {g.Count()} 格":"");
            if(Button(location))
            {
                view=g.Key;page=first.Slot/35;section=0;search=id.ToString();changesOnly=false;
                Select(id,first.Slot);
            }
            if(ImGui.IsItemHovered())ImGui.SetTooltip(string.Join("\n",g.Select(x=>
                $"{WorkspaceLayout.SlotLabel(g.Key,x.Store.Slots.Length,x.Slot)}   {x.Item.Grade} ×{x.Item.Count}"+(x.Item.Locked?"  已保护":""))));
            Same();Text($"HQ {hq}    NQ {nq}");
            Same();ImGui.TextDisabled((first.Store.Cached?$"缓存 {first.Store.Time:MM-dd HH:mm}":$"{stores[g.Key].Time:HH:mm:ss}")+(first.Included?"":"   未参与"));
            ImGui.PopID();
        }
        var locations=collection.Find(id);
        if(locations.Count==0)ImGui.TextDisabled("已读库存未找到该物品");
        if(locations.Any(x=>x.Source!=ExhibitSource.Storage))
        {
            ImGui.TextDisabled("装备与收藏位置 · 不计入可取库存和备料");
            DrawCollectionPlaces(id,locations,true);
            if(section!=6)return;
        }
        if(!MissingLive && !requiresRead && settings.Targets.Count>0 && plan.Result.Count!=0)
        {
            var destinations=plan.Result.Select(p=>(p.Key,Qty:p.Value.Where(x=>x?.Id==id).Sum(x=>x!.Count))).Where(x=>x.Qty>0);
            ImGui.TextWrapped("只补材料后 · 所选范围    "+string.Join("    ",destinations.Select(x=>$"{Label(x.Key)} ×{x.Qty}").DefaultIfEmpty("无库存")));
        }
        ImGui.Separator();
        var target=settings.Targets.GetValueOrDefault(id);
        if(!Recipes.TryGetValue(id,out var choices))
        {
            ImGui.TextDisabled("没有可用的制作配方。");
            if(target!=null && Button("移除备料目标")){settings.Targets.Remove(id);Change();}
            return;
        }
        var formula=choices[recipeChoice];
        if(choices.Count>1)
        {
            ImGui.SetNextItemWidth(210*Scale);
            if(ImGui.BeginCombo("制作方式",$"配方 #{formula.Id}   产出 {formula.Yield}"))
            {
                for(int i=0;i<choices.Count;i++)
                    if(ImGui.Selectable($"配方 #{choices[i].Id}   产出 {choices[i].Yield}",recipeChoice==i))
                        formula=choices[recipeChoice=i];
                ImGui.EndCombo();
            }
        }
        if(choices.Count>1 && target==null && Button("用作半成品配方"))
        {settings.RecipeChoices[id]=formula.Id;Change();}
        Text("成品目标");Same();ImGui.SetNextItemWidth(115*Scale);
        if(ImGui.InputInt("##goal",ref productTarget))productTarget=Math.Clamp(productTarget,1,9999);
        Same();
        if(target==null || target.Amount!=productTarget || target.RecipeId!=formula.Id)
        {
            if(Primary(target==null?"加入自动备料":"更新目标"))
            {settings.Targets[id]=new(formula.Id,productTarget);Change();}
        }
        else Hint("已启用自动备料");
        if(target!=null)
        {
            Same();if(Button("停止备料")){settings.Targets.Remove(id);Change();}
        }
        int available=stockIndex.Stock(id,rule);
        int crafts=formula.Crafts(productTarget,available);
        string grade=rule?.Quality switch{Quality.HqOnly=>"仅 HQ",Quality.NqOnly=>"仅 NQ",_=>"HQ + NQ"};
        ImGui.TextColored(MissingScope || requiresRead?Amber:Aqua,
            $"{(MissingScope || requiresRead?"已读估算":"所选库存")} {available}（{grade}）  ·  每次 {formula.Yield} 个  ·  "+
            (crafts==0?"成品已够，不补材料":$"还需制作 {crafts} 次"));
        var key=(stockIndex,id,productTarget,recipeChoice);
        if(treeKey!=key)
        {
            draft=SupplyTree.Calculate(stockIndex,settings,Recipes,new(){{id,new(formula.Id,productTarget)}});
            treeKey=key;
        }
        SupplyControls();
        if(draft.Error!=""){ImGui.TextWrapped(draft.Error);return;}
        if(crafts==0)
        {
            ImGui.TextDisabled("成本试算 · 单次制作的直接材料，不改变备料目标");
            DrawCost(new RecipeBatch(formula,1).DirectNeeds(),stockIndex,formula.Product,formula.Yield);
            return;
        }
        DrawCost(draft,stockIndex,formula.Product,crafts*formula.Yield);
        ImGui.TextDisabled("单品试算 · 不含水晶    点击材料查位置    多个目标共用库存请看汇总");
        if(treeMode)DrawBranch(draft,id,new());
        else MaterialTable(draft);
    }

    private void SupplyControls()
    {
        ImGui.Separator();
        ShowLinkNotice();
        if(ViewTab("配方树",treeMode))treeMode=true;Same();
        if(ViewTab("材料表",!treeMode))treeMode=false;Same();
        ImGui.Checkbox("只看待补",ref missingOnly);
    }

    private void SupplySummary()
    {
        ImGui.TextColored(Gold,$"全部备料目标    {settings.Targets.Count} 种    共用材料合并计算");
        if(MissingScope || requiresRead)ImGui.TextColored(Amber,"库存未读全，数量仅供参考");
        if(supplyTree.Error!=""){ImGui.TextWrapped(supplyTree.Error);return;}
        if(settings.Targets.Count>0)DrawCost(supplyTree,stockIndex);
        foreach(var (id,goal) in settings.Targets)
        {
            ImGui.PushID((int)id);
            StockIcon(id,"goal");if(Button(Name(id))){backProduct=0;PickProduct(id);}
            ItemGroupPopup(id,"goal");
            Same();Text($"库存 {stockIndex.Stock(id,settings.Rules.GetValueOrDefault(id))} / {goal.Amount}");
            Same();Hint($"制作 {supplyTree.Crafts.GetValueOrDefault(id)} 次");
            ImGui.PopID();
        }
        SupplyControls();
        ImGui.TextDisabled("只补材料会处理全部目标，保留现有布局。共用节点只展开一次。");
        if(plan.Warnings.FirstOrDefault() is {} note)ImGui.TextWrapped(note);
        if(treeMode)
        {
            var shown=new HashSet<uint>();
            foreach(uint id in settings.Targets.Keys)
            {
                ImGui.TextColored(Gold,Name(id));ImGui.PushID((int)id);
                DrawBranch(supplyTree,id,shown);
                ImGui.PopID();
            }
        }
        else MaterialTable(supplyTree);
    }

    private void DrawBranch(SupplyTree tree,uint product,HashSet<uint> shown)
    {
        if(!tree.Formulas.TryGetValue(product,out var formula) || !shown.Add(product))return;
        foreach(var (id,each) in formula.Materials)
        {
            int total=tree.Required.GetValueOrDefault(id);
            var rule=settings.Rules.GetValueOrDefault(id);
            int bag=stockIndex.Stock(id,rule,true);
            int canUse=stockIndex.Stock(id,rule,!settings.CanRefill(id));
            if(missingOnly && total<=bag)continue;
            ImGui.PushID((int)id);
            bool branch=tree.Formulas.ContainsKey(id);
            if(branch)
            {
                if(ImGui.SmallButton(folded.Contains(id)?"+":"-") && !folded.Remove(id))folded.Add(id);
            }
            else ImGui.Dummy(new Vector2(17*Scale,1));
            Same();StockIcon(id,"branch");
            if(Button(Name(id))){backProduct=product;PickProduct(id);}
            if(ImGui.IsItemHovered())ImGui.SetTooltip($"上级每次需 {each} 个，所有分支合计 {total} 个。"+
                (branch?$"\n配方 #{tree.Formulas[id].Id}，每次产出 {tree.Formulas[id].Yield} 个。":""));
            ItemGroupPopup(id,"branch");
            Same();Text($"×{each}   合需 {total}   包内 {bag}");
            int make=tree.Crafts.GetValueOrDefault(id);
            int take=Math.Max(0,Math.Min(total,canUse)-bag);
            Same();
            if(make>0)ImGui.TextColored(Gold,$"取 {take} · 制作 {make} 次");
            else if(total>canUse)ImGui.TextColored(Amber,$"取 {take} · 缺 {total-canUse}");
            else Hint(take>0?$"取 {take}":total==0?"无需补":"已齐");
            if(make==0 && total>canUse && !MissingScope && !requiresRead)
            {Same();IngredientAction(id,total-canUse,0);}
            if(total>bag || stockIndex.Find(id).Any(x=>x.Store.Key!="bag"))
            {
                var origins=stockIndex.Find(id).Where(x=>x.Store.Key!="bag").GroupBy(x=>x.Store.Key)
                    .Select(g=>$"{Label(g.Key)} ×{g.Sum(x=>x.Item.Count)}"+(g.First().Included?"":"（未参与）"));
                ImGui.TextWrapped("      "+string.Join("   ",origins.DefaultIfEmpty("其他已读仓库未找到"))+(!settings.CanRefill(id)?"  禁止补充":""));
            }
            if(branch && !folded.Contains(id))
            {
                ImGui.Indent(17*Scale);DrawBranch(tree,id,shown);ImGui.Unindent(17*Scale);
            }
            ImGui.PopID();
        }
    }

    private void MaterialTable(SupplyTree tree)
    {
        if(tree.Needs.Count==0){Hint("成品已够，无需取料。");return;}
        if(missingOnly && tree.Needs.All(e=>e.Value<=stockIndex.Stock(e.Key,settings.Rules.GetValueOrDefault(e.Key),true)))
        {Hint("所需材料已在背包。");return;}
        if(!ImGui.BeginTable("##materials",7,ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerH))return;
        ImGui.TableSetupColumn("材料 · 点击定位",ImGuiTableColumnFlags.WidthStretch);
        foreach(string title in new[]{"需要","背包","鸟包","雇员","取 / 缺"})
            ImGui.TableSetupColumn(title,ImGuiTableColumnFlags.WidthFixed,(title=="取 / 缺"?91:53)*Scale);
        ImGui.TableSetupColumn("获取",ImGuiTableColumnFlags.WidthFixed,63*Scale);
        LedgerHeaders(7,1,2,3,4,5);
        foreach(var (id,quantity) in tree.Needs)
        {
            var r=settings.Rules.GetValueOrDefault(id);
            int bag=stockIndex.Stock(id,r,true);
            if(missingOnly && quantity<=bag)continue;
            var remote=stockIndex.Find(id).Where(x=>x.Included && x.Store.Key!="bag" && !x.Item.Locked &&
                StockIndex.Allowed(x.Item,r?.Quality??Quality.Any)).ToArray();
            int bird=remote.Where(x=>x.Store.Key=="bird").Sum(x=>x.Item.Count);
            int other=remote.Sum(x=>x.Item.Count)-bird;
            int take=!settings.CanRefill(id)?0:Math.Min(Math.Max(quantity-bag,0),bird+other);
            int shortage=Math.Max(0,quantity-bag-take);
            ImGui.TableNextRow();ImGui.TableNextColumn();
            ImGui.PushID((int)id);StockIcon(id,"need");
            if(ImGui.Selectable(Name(id)+"###material")){backProduct=showAllSupplies?0:stockItem;PickProduct(id);}
            if(ImGui.IsItemHovered())ImGui.SetTooltip(Name(id)+"\n"+string.Join("\n",remote.GroupBy(x=>x.Store.Key)
                .Select(g=>$"{Label(g.Key)}  ×{g.Sum(x=>x.Item.Count)}"))+(!settings.CanRefill(id)?"\n禁止补充":""));
            ItemGroupPopup(id,"need");
            ImGui.PopID();
            ImGui.TableNextColumn();NumericCell(quantity.ToString());
            ImGui.TableNextColumn();NumericCell(bag.ToString());
            ImGui.TableNextColumn();NumericCell(bird.ToString());
            ImGui.TableNextColumn();NumericCell(other.ToString());
            ImGui.TableNextColumn();
            NumericCell(quantity<=bag?"已齐":$"{take} / {shortage}",shortage>0?Amber:take>0?Gold:Aqua);
            ImGui.TableNextColumn();
            if(shortage>0 && (requiresRead || MissingScope))ImGui.TextDisabled("待核对");
            else IngredientAction(id,shortage,0);
        }
        ImGui.EndTable();
    }
}
