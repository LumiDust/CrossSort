using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private void DrawProcurement(NativeList task)
    {
        if(task.Shopping is not {} snapshot)return;
        bool show=true;
        ImGui.SetNextWindowSize(Vector2.Min(ImGui.GetIO().DisplaySize-new Vector2(16),new Vector2(640,400)*Scale),ImGuiCond.Appearing);
        bool visible=ImGui.Begin($"跨仓整理 · {task.Partner} 缺料核对###CrossSortProcurement",ref show,ImGuiWindowFlags.NoCollapse);
        try
        {
            if(!visible)return;
            var cost=MaterialEstimate.Read(snapshot.Tree,snapshot.Stock,settings,Price);
            var missing=cost.Rows.Where(x=>x.Short>0).OrderByDescending(x=>x.Budget).ToArray();
            ImGui.TextColored(Gold,$"原料缺口 {missing.Length} 项    补缺预算 {cost.Summary(true)} 金币");
            Flow(124*Scale);QueryButton(missing.Select(x=>x.Id),"更新缺料报价");
            if(marketStatus!="")ImGui.TextWrapped(marketStatus);
            ImGui.TextWrapped("按取料后的快照估算，不含水晶与税费。继续会重新核对并按原设置采集或制作。不会自动购买。");
            if(ImGui.BeginTable("##shopping",4,ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg,
                new Vector2(0,Math.Max(70*Scale,ImGui.GetContentRegionAvail().Y-2.5f*ImGui.GetFrameHeightWithSpacing()))))
            {
                ImGui.TableSetupColumn("原料");
                foreach(var title in new[]{"仍缺","参考单价","采购预算"})ImGui.TableSetupColumn(title,ImGuiTableColumnFlags.WidthFixed,102*Scale);
                ImGui.TableSetupScrollFreeze(0,1);LedgerHeaders(4,1,2,3);
                foreach(var r in missing)
                {
                    ImGui.TableNextRow();ImGui.TableNextColumn();StockIcon(r.Id);Text($"{Name(r.Id)}  {r.Grade}");
                    ImGui.TableNextColumn();NumericCell(r.Short.ToString(),Amber);
                    ImGui.TableNextColumn();NumericCell(Coins(r.Unit));
                    ImGui.TableNextColumn();NumericCell(Coins(r.Budget));
                }
                ImGui.EndTable();
            }
            if(Button("复制缺料并停止"))
            {
                ImGui.SetClipboardText(string.Join("\n",missing.Select(x=>$"{Name(x.Id)} {x.Grade} ×{x.Short}    预算 {Coins(x.Budget)}")));
                show=false;
            }
            Flow("继续原流程");
            if(Primary("继续原流程") && show){task.Shopping=null;task.Reviewed=true;task.Recheck();}
            Flow(150*Scale);ImGui.TextDisabled($"剩余 {Math.Max(0,(task.Deadline-Environment.TickCount64)/1000)} 秒，超时停止");
        }
        finally
        {
            ImGui.End();
            if(!show && task==native)StopNative("已停止，已取物品留在背包。");
        }
    }

    private void DrawCost(SupplyTree tree,StockIndex stock,uint product=0,int output=0,bool compact=false)
    {
        if(tree.Needs.Count==0)return;
        ImGui.PushID($"cost{product}");
        try
        {
            var cost=MaterialEstimate.Read(tree,stock,settings,Price);
            string total=cost.Summary(false),budget=cost.Summary(true);
            if(ImGui.SmallButton("材料成本"))ImGui.OpenPopup("##costDetails");
            if(ImGui.IsItemHovered())ImGui.SetTooltip("查看材料明细、更新市场报价或复制采购清单");
            Same();Text($"材料 {total}    补缺 {budget}");
            if(!compact){Flow(90*Scale);QueryButton(tree.Needs.Keys.Append(product),"更新材料价");}
            if(!compact && cost.PerItem(output) is {} each){Flow(164*Scale);Hint($"每件材料成本 {each:N2}");}
            if(!ImGui.BeginPopup("##costDetails"))return;
            try
            {
                ImGui.TextColored(Gold,product==0?"全部备料目标 · 共用材料合并":$"{Name(product)}  ·  产出 {output} 个");
                QueryButton(tree.Needs.Keys.Append(product),product==0?"更新材料价":"查询材料和成品");
                if(cost.Rows.Any(r=>r.Short>0))
                {
                    Same();
                    if(ImGui.SmallButton("复制采购清单"))
                        ImGui.SetClipboardText(string.Join("\n",cost.Rows.Where(r=>r.Short>0).Select(r=>
                            $"{Name(r.Id)} {r.Grade} ×{r.Short}    单价 {Coins(r.Unit)}    预算 {Coins(r.Budget)}")));
                }
                if(marketStatus!="")ImGui.TextDisabled(marketStatus);
                var goals=tree.Needs.Where(p=>settings.CanRefill(p.Key) && p.Value>0)
                    .Select(p=>new StockIpc.Goal(p.Key,p.Value){Exact=tree.Mix?.GetValueOrDefault(p.Key)}).ToArray();
                if(goals.Length>0 && !demo && !IpcConflict && ipcRequest?.Active!=true)
                {
                    if(ImGui.SmallButton("按需求预览取料"))
                    {
                        ReviewLocal(goals);
                        if(ipcRequest?.Active==true)ImGui.CloseCurrentPopup();
                    }
                    if(ImGui.IsItemHovered())ImGui.SetTooltip("按本表所需总量重新核对背包和仓库，跳过禁止补货的物品，确认后取料。");
                    if(journalNotice!="")ImGui.TextWrapped(journalNotice);
                }
                ImGui.TextColored(Aqua,$"材料估值 {total}    补缺预算 {budget} 金币");
                if(cost.PerItem(output) is {} unit)
                {
                    Text($"每件材料成本 {unit:N2} 金币");
                    foreach(bool high in new[]{false,true})
                        if(Price(product,high) is {} sell)
                        {
                            decimal difference=sell-unit;
                            string decision=difference>0?"自制材料成本低":difference<0?"直接购买便宜":"成本相同";
                            ImGui.TextColored(difference>=0?Aqua:Gold,$"{(high?"HQ":"NQ")} {(Quote(product).Manual(high)?"手动价":"挂价")} {sell:N0}   {decision}   每件税前差额 {difference:+#,0.00;-#,0.00;0}");
                        }
                    if(product!=0 && Marketable(product))
                    {
                        Text("成品");Same();MarketAction(product);
                        Flow("查看配方与备料");if(ImGui.SmallButton("查看配方与备料")){Open();LookUp(product);ImGui.CloseCurrentPopup();}
                    }
                }
                else if(product!=0)ImGui.TextDisabled("材料缺价，暂不计算单位成本和差额。");
                ImGui.TextDisabled("按本服参考价估算，不含水晶和税费。补缺已扣除可用库存。");
                ImGui.TextDisabled("遵循品质规则，品质不限时采用较低报价。点击材料查看库存和定价。");
                if(MissingScope || requiresRead)ImGui.TextColored(Amber,"库存未读全，请核对后再采购。");
                var screen=ImGui.GetIO().DisplaySize;
                var extent=new Vector2(Math.Min(675*Scale,screen.X*0.88f),
                    Math.Min((48+cost.Rows.Length*30)*Scale,screen.Y*0.43f));
                if(ImGui.BeginTable("##costRows",6,ImGuiTableFlags.ScrollY|ImGuiTableFlags.RowBg,extent))
                {
                    try
                    {
                        ImGui.TableSetupScrollFreeze(0,1);
                        ImGui.TableSetupColumn("材料",ImGuiTableColumnFlags.WidthStretch);
                        foreach(var (title,width) in new[]{("需求",56),("仍缺",56),("单价",82),("材料估值",92),("采购",142)})
                            ImGui.TableSetupColumn(title,ImGuiTableColumnFlags.WidthFixed,width*Scale);
                        LedgerHeaders(6,1,2,3,4);
                        int index=0;
                        foreach(var line in cost.Rows.OrderByDescending(x=>x.Short>0))
                        {
                            ImGui.PushID(index++);
                            ImGui.TableNextRow();ImGui.TableNextColumn();
                            if(ImGui.Selectable($"{Name(line.Id)} {line.Grade}"))
                            {Open();LookUp(line.Id);ImGui.CloseCurrentPopup();}
                            ImGui.TableNextColumn();NumericCell(line.Count.ToString());
                            ImGui.TableNextColumn();NumericCell(line.Short.ToString(),line.Short==0?Aqua:Amber);
                            ImGui.TableNextColumn();NumericCell(Coins(line.Unit));
                            if(ImGui.IsItemHovered())ImGui.SetTooltip(PriceSource(line.Id,line.Grade=="HQ"));
                            ImGui.TableNextColumn();NumericCell(Coins(line.Cost),line.Cost==null?Amber:Aqua);
                            ImGui.TableNextColumn();
                            if(line.Short>0)MarketAction(line.Id);
                            ImGui.PopID();
                        }
                    }
                    finally{ImGui.EndTable();}
                }
            }
            finally{ImGui.EndPopup();}
        }
        finally{ImGui.PopID();}
    }
}
