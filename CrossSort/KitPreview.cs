using Dalamud.Bindings.ImGui;
using Dalamud.Game.Inventory;

namespace CrossSort;

public sealed partial class Plugin
{
    private sealed record TripRow(uint Id,string Kind,int Target,int Bag,int Take,int Gap,string Sources,string Action,
        string Minimum="");
    private sealed class KitPreview(RecipeBatch batch,ulong owner,uint zone)
    {
        internal readonly RecipeBatch Batch=batch;
        internal readonly ulong Owner=owner;
        internal readonly uint Zone=zone;
        internal readonly KitApproval Limits=new();
        internal readonly List<TripRow> Rows=[];
        internal bool Uncertain,StockBlocked=true;
        internal int Free,After,FinalShort,MaterialsFree;
        internal int? StockPeak,MaterialPeak;
        internal string Block="",Cost="",Engine="";
        internal bool HasStock=>Rows.Any(r=>r.Kind!="原料" && r.Take>0);
        internal bool CanCraft=>!StockBlocked && Block=="" && Limits.Crafts.Count!=0;
        internal bool SamePlan(KitPreview next)=>Owner==next.Owner && Zone==next.Zone &&
            Batch.FromAdvice==next.Batch.FromAdvice && (Batch.Mix?.Count??0)==(next.Batch.Mix?.Count??0) &&
            (Batch.Mix==null || Batch.Mix.All(p=>next.Batch.Mix?.GetValueOrDefault(p.Key)==p.Value)) &&
            Limits.Scope.SetEquals(next.Limits.Scope) && Limits.Reserve==next.Limits.Reserve &&
            Rows.SequenceEqual(next.Rows) && Block==next.Block && Engine==next.Engine &&
            StockBlocked==next.StockBlocked && Free==next.Free && After==next.After && MaterialsFree==next.MaterialsFree &&
            StockPeak==next.StockPeak && MaterialPeak==next.MaterialPeak &&
            Uncertain==next.Uncertain && Limits.Gather.Count==next.Limits.Gather.Count &&
            Limits.Gather.All(p=>next.Limits.Gather.GetValueOrDefault(p.Key)==p.Value) &&
            Limits.Crafts.Count==next.Limits.Crafts.Count &&
            Limits.Crafts.All(p=>next.Limits.Crafts.GetValueOrDefault(p.Key)==p.Value);
    }
    private KitPreview? kitPreview;

    // Advice is a temporary subset, not another enabled kit. Recompute the
    // same IDs on every rehearsal and confirmation, never expand to all lists.
    private KitPreview? PrepareDeparture(RecipeBatch batch)
    {
        if(!batch.FromAdvice)return PlanDeparture(settings.KitBatch(supplyTree,Info));
        var current=new StockIndex(LookupStores().Where(s=>s.Key!="bag").Prepend(stores["bag"]),Included);
        var supplies=settings.Targets.Count==0?new SupplyTree():SupplyTree.Calculate(current,settings,Recipes);
        var needs=StockAdvice.Needs(settings,current,supplies,Info);
        if(StockAdvice.Refill(needs,batch.Pickup!.Keys.ToHashSet()) is not {} selected)
        {
            kitPreview=null;kitNotice="所选物品已满足目标或不允许补货。";
            return null;
        }
        return PlanDeparture(selected);
    }

    private KitPreview PlanDeparture(RecipeBatch batch)
    {
        var preview=new KitPreview(batch,character,client.TerritoryType);
        try
        {
            var scope=LookupStores().Where(s=>s.Key!="bag" && Included(s.Key))
                .Select(s=>s.ForPreview(x=>Make(x.Id,x.Hq,x.Count,x.Locked))).Prepend(stores["bag"]).ToList();
            var approval=preview.Limits;
            approval.Scope=scope.Select(s=>s.Key).ToHashSet();
            approval.Reserve=settings.Trip?.Space??0;
            preview.Uncertain=MissingScope || requiresRead || scope.Any(s=>s.Cached);
            preview.Free=scope[0].Slots.Count(x=>x==null);
            bool StageStock(SupplyTree tree,bool raw)
            {
                var stock=new StockIndex(scope,_=>true);
                var (plan,peak,issue)=Restock.Rehearse(scope,settings,tree,Name,approval.Reserve);
                var gaps=Restock.ProjectedGaps(plan,settings,tree);
                if(raw)preview.MaterialPeak=peak;else preview.StockPeak=peak;
                if(issue!="")preview.Block=issue;
                else approval.Include(scope,plan);
                foreach(var (id,n) in tree.Needs)
                {
                    var mix=tree.Mix?.GetValueOrDefault(id);
                    var d=Restock.Count(stock,settings,id,n,mix);
                    var sources=new List<string>();
                    int take=0;
                    foreach(var s in scope.Skip(1))
                    {
                        foreach(bool high in new[]{true,false})
                        {
                            int Count(Stack?[] a)=>a.OfType<Stack>().Where(x=>x.Id==id && x.Hq==high).Sum(x=>x.Count);
                            int delta=Count(s.Slots)-Count(plan.Result[s.Key]);
                            if(delta<=0)continue;
                            take+=delta;sources.Add($"{s.Name} {(high?"HQ":"NQ")} ×{delta}");
                        }
                    }
                    int gap=gaps[id];
                    string action=issue!="" && d.Take>0?$"仓库可供 {d.Take} · 暂缓取货":
                        gap==0?take>0?"取货后齐备":"已备齐":!settings.CanRefill(id)?"禁止补货":
                        raw?"需补料":HasKitRecipe(id)?"可制作":"无配方";
                    if(!raw && gap>0)preview.FinalShort++;
                    string grade=raw?"原料":mix is {RequiredHQ:>0,RequiredNQ:>0}?"混合":
                        mix?.RequiredHQ==n?"HQ":mix?.RequiredNQ==n?"NQ":"成品";
                    string minimum=!raw && mix is {} exact && (exact.RequiredHQ>0 || exact.RequiredNQ>0) &&
                       exact.RequiredHQ!=n && exact.RequiredNQ!=n
                        ?$" · 至少 HQ {exact.RequiredHQ} / NQ {exact.RequiredNQ}":"";
                    preview.Rows.Add(new(id,grade,n,d.Bag,take,gap,string.Join("、",sources),action,minimum));
                }
                scope=scope.Select(s=>s with{Slots=plan.Result[s.Key]}).ToList();
                preview.MaterialsFree=scope[0].Slots.Count(x=>x==null);
                if(!raw)preview.After=preview.MaterialsFree;
                return issue=="";
            }
            if(!StageStock(batch.DirectNeeds(),false))return preview;
            preview.StockBlocked=false;
            if(preview.FinalShort==0)return preview;
            var skipped=new Dictionary<uint,string>();
            var orders=ProductionPlan.KitOrders(batch,new([scope[0]],_=>true),settings,Recipes,skipped);
            foreach(var b in orders)
            {
                int i=preview.Rows.FindIndex(r=>r.Id==b.Recipe.Product);
                preview.Rows[i]=preview.Rows[i] with{Action=$"制作 {b.Times} 次 · 产出 {b.Times*b.Recipe.Yield}"};
            }
            if(skipped.Count!=0)preview.Block=string.Join("、",skipped.Take(4).Select(p=>Name(p.Key)+" · "+p.Value));
            if(orders.Length==0)return preview;
            ProductionPlan recipePlan;
            bool linked=false,resolved=false;
            try
            {
                if(Partners(true).Block is {Length:>0} reason)throw new InvalidOperationException(reason);
                linked=ApiReady();
                recipePlan=ResolveKitPlan(orders,linked);
                resolved=true;
            }
            catch(Exception e)
            {
                // Direct material estimates remain useful without a crafting plugin.
                preview.Block=e.GetBaseException().Message;
                preview.Engine="本地配方 · 仅直接材料";
                recipePlan=new(orders[0],new(),new()){Finals=orders};
                foreach(var b in orders)
                {
                    uint product=b.Recipe.Product;
                    recipePlan.Recipes[product]=[b.Recipe];
                    var crystalsForRecipe=recipePlan.Crystals[product]=new();
                    Formula.Read(data.GetExcelSheet<Lumina.Excel.Sheets.Recipe>().GetRow(b.Recipe.Id),crystalsForRecipe);
                }
            }
            var all=new StockIndex(scope,_=>true);
            var materials=recipePlan.Calculate(all,settings);
            CheckKitIngredients(batch,materials);
            if(resolved)
            {
                try{preview.Engine=Executor(recipePlan,materials,linked).ToString();}
                catch(InvalidOperationException e){preview.Engine="无可用执行器";preview.Block=e.Message;}
            }
            foreach(var (id,times) in materials.Crafts.Where(p=>p.Value>0))
                approval.Crafts[materials.Formulas[id].Id]=times;
            preview.Cost=MaterialEstimate.Read(materials,all,settings,Price).Summary(true);
            if(!StageStock(materials,true))return preview;
            var remaining=new StockIndex([scope[0]],_=>true);
            bool gatherReady=settings.GatherMissing && AutoGatherReady() && GbrIdle();
            var (gather,missing)=ProductionPlan.Split(materials,remaining,settings,id=>gatherReady && Gatherable(id));
            foreach(var (id,count) in gather)
            {
                approval.Gather[id]=count;
                approval.GatherAmount[id]=count-remaining.Stock(id);
            }
            for(int i=0;i<preview.Rows.Count;i++)
            {
                var r=preview.Rows[i];
                if(r.Kind=="原料" && r.Gap>0)
                    preview.Rows[i]=r with{Action=gather.ContainsKey(r.Id)?"GatherBuddy 补采":"需另行获取"};
            }
            var crystals=recipePlan.CrystalCost(materials);
            foreach(ref readonly var x in inventory.GetInventoryItems(GameInventoryType.Crystals))
                if(!x.IsEmpty && crystals.ContainsKey(x.BaseItemId))crystals[x.BaseItemId]-=(int)x.Quantity;
            foreach(var (id,count) in crystals.Where(p=>p.Value>0))missing[id]=count;
            if(missing.Count>0)preview.Block+=(preview.Block==""?"":"。")+"无法自动补齐 · "+Describe(missing);
        }
        catch(Exception e){preview.Block=e.GetBaseException().Message;}
        return preview;
    }

    private void DrawKitPreview(KitPreview p)
    {
        ImGui.TextColored(Gold,p.Batch.FromAdvice?"库存建议 · 仅核对所选物品":"出发试算 · "+(settings.Trip?.Name??"已启用清单"));
        Flow(310*Scale);Hint($"背包空格 {p.Free} → 取货后 {p.After} → 取料后 {p.MaterialsFree} · 预留 {p.Limits.Reserve}");
        if(p.StockPeak>0 || p.MaterialPeak>0)
            Hint($"各阶段所需空格（含中转） · 取现货 {p.StockPeak??0} 格"+(p.MaterialPeak is {} n?$" · 取料 {n} 格":""));
        if(p.Uncertain)ImGui.TextColored(Amber,"含缓存或未读仓库。执行前核对，超出确认范围时停止。");
        if(p.Cost!="")ImGui.TextWrapped($"{p.Engine} · 补采 {p.Limits.Gather.Count} 种 · 材料缺口参考 {p.Cost} 金币，未计水晶和传送费。空格仅估算取件阶段，品质以实际产出为准。");
        if(p.Block!="")ImGui.TextWrapped((p.StockBlocked?"暂缓取货 · ":"暂缓制作 · ")+p.Block);
        if(kitNotice!="")ImGui.TextColored(Amber,kitNotice);
        if(!ImGui.BeginTable("##tripForecast",7,ImGuiTableFlags.ScrollY|ImGuiTableFlags.ScrollX|ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerH))return;
        try
        {
            ImGui.TableSetupScrollFreeze(1,1);
            ImGui.TableSetupColumn("物品及品质",ImGuiTableColumnFlags.WidthFixed,208*Scale);
            foreach(var label in new[]{"目标","背包","可取","仍缺"})ImGui.TableSetupColumn(label,ImGuiTableColumnFlags.WidthFixed,57*Scale);
            ImGui.TableSetupColumn("来源",ImGuiTableColumnFlags.WidthFixed,207*Scale);
            ImGui.TableSetupColumn("处理方式",ImGuiTableColumnFlags.WidthFixed,232*Scale);
            ImGui.TableHeadersRow();
            foreach(var r in p.Rows)
            {
                ImGui.TableNextRow();ImGui.TableNextColumn();StockIcon(r.Id);Text($"{r.Kind}  {Name(r.Id)}");
                ImGui.TableNextColumn();NumericCell($"{r.Target:N0}");
                ImGui.TableNextColumn();NumericCell($"{r.Bag:N0}");
                ImGui.TableNextColumn();NumericCell($"{r.Take:N0}",Aqua);
                ImGui.TableNextColumn();NumericCell($"{r.Gap:N0}",r.Gap>0?Amber:Aqua);
                ImGui.TableNextColumn();ImGui.TextWrapped(r.Sources==""?"—":r.Sources);
                ImGui.TableNextColumn();ImGui.TextWrapped(r.Action+r.Minimum);
            }
        }
        finally{ImGui.EndTable();}
    }

    private void KitPreviewActions(KitPreview p)
    {
        if(Button(p.Batch.FromAdvice?"返回库存建议":"返回修改"))
        {
            kitPreview=null;
            if(p.Batch.FromAdvice){Navigate(SpacePage);activityPage=2;adviceTab=0;}
            return;
        }
        Same();if(Button("刷新库存")){kitPreview=null;StartTour();return;}
        Same();if(Button("重新试算")){RefillKits(p.Batch,true);return;}
        RightButtons("只取现货","补齐并制作");
        ImGui.BeginDisabled(!p.HasStock || p.StockBlocked);
        bool pickup=Button("只取现货");ImGui.EndDisabled();
        Same();ImGui.BeginDisabled(!settings.KitAutoCraft || !p.CanCraft);
        bool craft=Primary("补齐并制作");ImGui.EndDisabled();
        if(ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(!settings.KitAutoCraft?"返回清单启用不足时自动制作。":"可能消耗材料、水晶及传送费用。");
        if(!pickup && !craft)return;
        if(Running || sortDialog || demo || native!=null || production!=null || order!=null ||
           ipcRequest?.Active==true || character!=p.Owner || client.TerritoryType!=p.Zone ||
           player.ContentId!=p.Owner || Read(Bag,140) is not {} slots || !Ordered("bag"))
        {kitPreview=null;kitNotice="环境变化，请重新试算。";return;}
        Remember("bag","背包",slots);
        var next=PrepareDeparture(p.Batch);
        if(next==null)return;
        if(!p.SamePlan(next)){kitPreview=next;kitNotice="库存或计划已变化，请核对更新后的试算。";return;}
        LaunchDeparture(next,craft);
    }
}
