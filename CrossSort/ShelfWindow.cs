using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private ShelfAnalysis? shelfReport,previousAnalysis;
    private bool shelfSaved,shelfRequested,moreOffers,showOffers=true;
    private readonly HashSet<int> shelfExpanded=[];
    private string shelfMessage="",analysisResult="",shelfQuery="";
    private int analysisSerial;
    private readonly Dictionary<int,string> shelfEdits=[];
    private long shelfNoticeUntil;

    private void RunShelfAnalysis(bool assisted=false)
    {
        if(Running || sortDialog || native!=null)
        {
            ShelfNotice("当前任务结束后可重新分析。");
            return;
        }
        var prior=assisted && adviceTask==null?advice:null;
        DiscardAdvice();previousAdvice=prior;
        adviceRequested=assisted;
        ChangeBoardTab(0);Navigate(1);
        shelfMessage=analysisResult="";shelfSaved=moreOffers=false;shelfRequested=true;
        previousAnalysis??=shelfReport;
        shelfEdits.Clear();shelfReport=null;distribution=null;
        // Refresh the bag on the next frame, never open a bell for analysis.
        nextRead=0;dirty=true;
    }
    private void ShelfNotice(string message)
    {
        shelfMessage=message;shelfNoticeUntil=Environment.TickCount64+7500;
    }
    private bool StorageTabs()
    {
        int count=settings.ItemHomes.Count+settings.NoBagTargets.Count+BoardData().Pinned.Count(p=>!settings.Recommended(p.Id))+settings.AvoidStores.Sum(p=>p.Value.Count);
        if(count==0)shelfSaved=false;
        bool onBoard=section==1;
        if(ViewTab("仓库分工",onBoard && !shelfSaved) && (!onBoard || shelfSaved))
        {
            if(!onBoard){ChangeBoardTab(0);Navigate(1);}
            shelfSaved=false;return true;
        }
        if(count>0)
        {
            Flow("我的指定  "+count);
            if(ViewTab("我的指定  "+count,onBoard && shelfSaved) && (!onBoard || !shelfSaved))
            {
                ChangeBoardTab(0);Navigate(1);shelfSaved=true;return true;
            }
        }
        Flow("背包常用");
        if(ViewTab("背包常用",section==2 && !InKits) && (section!=2 || InKits)){Navigate(2);return true;}
        Flow("物资清单");
        if(ViewTab("物资清单",InKits) && !InKits){ShowKits();return true;}
        RightButtons("高级分类");
        if(Button("高级分类")){OpenAdvancedRoutes();return true;}
        return false;
    }
    private void PreferencesPage()
    {
        if(dirty){Hint("正在按细分预设核对库存…");return;}
        bool ready=!MissingScope && !requiresRead;
        if(shelfReport==null || !ReferenceEquals(shelfReport.Source,plan) || shelfReport.Ready!=ready)
        {
            var scope=LookupKeys().Prepend("bag").Append("bird").Where(Included)
                .Select(k=>previewStores.GetValueOrDefault(k)??new Store(k,Label(k),[],default)).ToList();
            shelfReport=new(settings,plan,scope,ready,Info);
            if(shelfRequested)
            {
                if(!ready)
                {
                    DiscardAdvice();
                    analysisResult=$"第 {++analysisSerial} 次分析   {shelfReport.Analyzed:HH:mm:ss}    "+shelfReport.Summary(previousAnalysis);
                    shelfRequested=false;
                }
                ImGui.SetScrollY(0);
            }
        }
        var report=shelfReport;
        if(ready && (shelfRequested || shelfProposal!=null)){DrawShelfProposal();return;}
        if(StorageTabs())return;
        if(AdviceBar())return;
        if(analysisResult!="")
        {
            ImGui.PushStyleColor(ImGuiCol.Text,previousAnalysis?.Forecast==true?Aqua:Amber);
            ImGui.TextWrapped(analysisResult);
            ImGui.PopStyleColor();
            Flow("收起");if(ImGui.SmallButton("收起##summary"))analysisResult="";
        }
        if(shelfMessage!="" && Environment.TickCount64<shelfNoticeUntil)
        {ImGui.PushStyleColor(ImGuiCol.Text,Aqua);ImGui.TextWrapped(shelfMessage);ImGui.PopStyleColor();}
        if(shelfSaved){ImGui.Separator();SavedDestinations();return;}
        if(!ready)ImGui.TextWrapped("库存未读全，仍可提前设置分类。点下方「读取库存」补齐。");
        else if(!report.Forecast && plan.Warnings.FirstOrDefault(w=>w.StartsWith("预览未应用")) is {} warning)
        {ImGui.PushStyleColor(ImGuiCol.Text,Amber);ImGui.TextWrapped(warning);ImGui.PopStyleColor();}
        else if(plan.PartialSort)ImGui.TextColored(Amber,"仓位不足 · 本次仅合堆和仓内排序，暂不跨仓重分配。");
        if(quickMode)ImGui.TextDisabled("背包整理保留仓内顺序。要重排仓内物品，请切换全面整理。");
        ClassicBoard(report);
    }

    private void ToggleShelfExclusion(int id,string key,bool avoid)
    {
        if(avoid)settings.RemoveFromStore(id,key);
        else settings.AllowStore(id,key);
        ClearSuggestion();Change();
        ShelfNotice(avoid?$"「{settings.GroupName(id)}」不再放入{SpaceLabel(key)}。单品首选与保护仍优先，可在「我的指定」恢复。":
            $"已允许{SpaceLabel(key)}接收「{settings.GroupName(id)}」。");
    }

    private void EditShelfGroup(int id)
    {
        if(id>=1000 && settings.ParentOf(id)==0)EditSpecial(id);
        else OpenClass(id);
    }

    private void OpenShelf(string key,uint id)
    {
        Navigate(0);
        view=key;page=0;focusSlot=-1;dragging=focus=0;
        selected.Clear();bagSelection.Clear();search="";changesOnly=false;
        if(id==0)return;
        var slots=plan.Result.GetValueOrDefault(key)??previewStores.GetValueOrDefault(key)?.Slots;
        int slot=slots==null?-1:Array.FindIndex(slots,x=>x?.Id==id);
        if(slot>=0){page=slot/35;Select(id,-1);}
    }

    private void DrawBagUsage(ShelfAnalysis.Shelf shelf,bool forecast)
    {
        ImGui.Separator();
        ImGui.TextColored(Aqua,forecast?$"预计占用 {shelf.After} 格":$"当前占用 {shelf.Before} 格");
        Same();ImGui.TextDisabled("展开查看物品");
        foreach(var section in shelf.BagUsage)
        {
            if(!ImGui.CollapsingHeader($"{section.Title}    {section.Items.Length} 格###{section.Title}"))continue;
            ImGui.PushID(section.Title);
            for(int i=0;i<section.Items.Length;i++)
            {
                var item=section.Items[i];
                ImGui.PushID(i);
                StockIcon(item.Id,"bagUsage");
                Text($"{Name(item.Id)}{(item.Hq?" HQ":"")} ×{item.Count}");
                ItemGroupPopup(item.Id,"bagUsage");
                ImGui.PopID();
            }
            ImGui.PopID();
        }
        ImGui.TextDisabled("满仓只留原有余量");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("临时拿到的道具不改变分类去向。\n除常用补充、备料和手动指定外，不从仓库取回物品。");
    }

    private void DrawAutomaticRows(ShelfAnalysis.Shelf shelf,List<DepotRow> pinned,DepotTree tree,bool forecast)
    {
        var key=shelf.Key;
        var auto=shelf.Automatic.Where(r=>settings.Classes.ContainsKey(r.Group) &&
            !pinned.Any(p=>p.Id==r.Group && !p.Summary)).ToArray();
        if(auto.Length>0)
        {
            ImGui.PushID("predicted");
            ImGui.TextDisabled("自动主仓 · 可拖动调整");
            if(ImGui.IsItemHovered())ImGui.SetTooltip("每类自动选择一个主仓。主仓放不下的部分才分到其他仓库。");
            var rows=settings.LocalRows(key,auto.Select(r=>r.Group)).Select(id=>new DepotRow(id,0,false,false,false)).ToList();
            for(int i=0;i<auto.Length;i++)
            {
                var entry=auto.First(r=>r.Group==rows[i].Id);
                DepotGroup(key,rows,i,entry.Starter?"预设":entry.Slots+" 格",tree,entry);
            }
            ImGui.PopID();
        }
        DrawStoredRows(key,"补位存放",shelf.Overflow);
        DrawStoredRows(key,!forecast?"现有库存":plan.PartialSort?"原仓暂留":plan.Inbound!=null?"背包整理后占用":"其他占用",shelf.Occupancy);
        if(shelf.Rows.FirstOrDefault(r=>!settings.Classes.ContainsKey(r.Group)) is {} other)
        {
            StockIcon(other.Sample);
            if(ImGui.Selectable($"未分组    {other.Slots} 格"))OpenShelf(key,other.Sample);
        }
    }

    // Occupied slots are not additional destinations. Clicking these rows
    // shows the stock without selecting or moving the primary assignment.
    private void DrawStoredRows(string key,string heading,ShelfAnalysis.Row[] stock)
    {
        if(stock.Length==0)return;
        ImGui.PushID(heading);
        ImGui.TextDisabled(heading);
        foreach(var entry in stock)
        {
            ImGui.PushID(entry.Group);
            StockIcon(entry.Sample);
            string title=settings.GroupName(entry.Group);
            string home=entry.Home==null?"":!plan.PartialSort?" · 主仓 "+SpaceLabel(entry.Home):
                entry.Home==key?" · 拟主仓":" · 拟存 "+SpaceLabel(entry.Home);
            string amount="  "+entry.Slots+" 格";
            float width=ImGui.GetContentRegionAvail().X-ImGui.CalcTextSize(amount).X;
            string line=home!="" && ImGui.CalcTextSize(title+home).X>width?
                FitDepotLabel(title,width)+amount+"\n"+FitDepotLabel(home,ImGui.GetContentRegionAvail().X):
                FitDepotLabel(title+home,width)+amount;
            ImGui.PushStyleColor(ImGuiCol.Text,Rgb(colors.Muted));
            if(ImGui.Selectable(line+"###stock"))OpenShelf(key,entry.Sample);
            ImGui.PopStyleColor();
            if(ImGui.IsItemHovered())ImGui.SetTooltip(title+home+amount+
                (plan.PartialSort?"\n仓位不足，本次仅合堆和仓内排序，暂不跨仓重分配。":"\n仅显示本仓占用。")+
                "\n点击查看物品格位，右键设置去向。");
            if(ImGui.BeginPopupContextItem("stock-actions"))
            {
                ImGui.TextColored(Gold,settings.GroupPath(entry.Group));
                if(ImGui.MenuItem("设为本仓首选"))SaveGroupHome(entry.Group,key);
                if(ImGui.MenuItem("移出本仓，今后不放入"))ToggleShelfExclusion(entry.Group,key,true);
                GroupMenu(entry.Group);
                if(ImGui.MenuItem("编辑分类组"))EditShelfGroup(entry.Group);
                if(ImGui.MenuItem("查看物品格位"))OpenShelf(key,entry.Sample);
                ImGui.Separator();DestinationMenu(entry.Group);
                ImGui.EndPopup();
            }
            ImGui.PopID();
        }
        ImGui.PopID();
    }

    private void ShelfRestrictions(string key,ShelfAnalysis.Shelf? shelf)
    {
        var blocked=settings.AvoidStores.Where(p=>p.Value.Contains(key)).Select(p=>p.Key).ToArray();
        if(blocked.Length==0)return;
        if(ImGui.SmallButton($"已排除 {blocked.Length} 类 · 管理"))ImGui.OpenPopup("blocked");
        if(ImGui.IsItemHovered())ImGui.SetTooltip("排除后不再自动分配到本仓。已在本仓的物品需执行全面整理才能移出。");
        if(ImGui.BeginPopup("blocked"))
        {
            foreach(int id in blocked)
            {
                ImGui.PushID(id);
                if(ImGui.SmallButton("恢复接收")){ToggleShelfExclusion(id,key,false);ImGui.CloseCurrentPopup();}
                Same();Text(settings.GroupName(id));ImGui.PopID();
            }
            ImGui.EndPopup();
        }
        if(shelf!=null && key!="bag")DrawShelfExclusions(shelf,settings,true);
    }

    private void DrawShelfExclusions(ShelfAnalysis.Shelf shelf,Options rules,bool editable)
    {
        string key=shelf.Key;
        foreach(var entry in shelf.Exclusions)
        {
            if(entry.After==0 && entry.Before==0)continue;
            ImGui.PushID("excluded"+entry.Group);
            string label=$"{rules.GroupName(entry.Group)} · {entry.Status}";
            ImGui.PushStyleColor(ImGuiCol.Text,entry.After>0?Amber:Aqua);
            if(!editable || entry.After==0)ImGui.TextWrapped(label);
            else
            {
                if(ImGui.Selectable(label+"###held"))OpenShelf(key,entry.Sample);
            }
            ImGui.PopStyleColor();
            if(editable && entry.After>0)
            {
                if(ImGui.IsItemHovered())ImGui.SetTooltip(label+"\n本仓已排除此分类。点击查看物品格位，右键管理排除规则。");
                if(ImGui.BeginPopupContextItem("held-actions"))
                {
                    if(ImGui.MenuItem("查看物品格位"))OpenShelf(key,entry.Sample);
                    if(ImGui.MenuItem("编辑分类组"))EditShelfGroup(entry.Group);
                    if(ImGui.MenuItem("恢复本仓接收"))ToggleShelfExclusion(entry.Group,key,false);
                    ImGui.EndPopup();
                }
            }
            if(entry.After>0)ImGui.TextWrapped(entry.Reason);
            ImGui.PopID();
        }
    }

    private void ShelfPicker(string key,ShelfProposal? draft=null)
    {
        var settings=draft?.Rules??this.settings;
        var size=ImGui.GetIO().DisplaySize;
        float width=Math.Min(size.X*0.82f,462*Scale);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Gold,SpaceLabel(key)+" · 选分类");
        RightButtons("新建分类组","完成");
        if(Button("新建分类组")){ImGui.CloseCurrentPopup();EditSpecial(0,key);return;}
        Same();if(Button("完成"))ImGui.CloseCurrentPopup();
        ImGui.SetNextItemWidth(width);
        ImGui.InputTextWithHint("##groupSearch","搜索所有预设与自定义组，含暂无库存的分类",ref shelfQuery,80);
        if(key=="bag")ImGui.TextColored(Amber,"选择后整组优先放入背包。只留单品请用「背包规则」。");
        else ImGui.TextDisabled(draft==null?"加入后设为首选仓，子组可单独指定。":"调整暂存于分配草案，点击「应用所选」后生效。");
        var query=shelfQuery.Trim();
        if(Panel("##library",width,Math.Min(size.Y*0.57f,418*Scale)))
        {
            var children=settings.Priority.ToLookup(settings.ParentOf);
            int shown=0;
            void Draw(int id)
            {
                shown++;
                ImGui.PushID(id);
                bool branch=children.Contains(id) && query=="";
                bool open=shelfExpanded.Contains(id);
                if(branch)
                {
                    if(ImGui.ArrowButton("##expand",open?ImGuiDir.Down:ImGuiDir.Right))
                    {if(open)shelfExpanded.Remove(id);else shelfExpanded.Add(id);}
                    Same();
                }
                string label=query==""?settings.GroupName(id):settings.GroupPath(id);
                string source=settings.PrimaryOf(id);
                bool active=settings.Active(id);
                bool assigned=settings.Assigned(id,key);
                string action=!active?"停用":assigned?"移除":source=="auto"?"加入":"改存";
                float available=ImGui.GetContentRegionAvail().X;
                float actions=ImGui.CalcTextSize("编辑"+action).X+ImGui.GetStyle().FramePadding.X*4+ImGui.GetStyle().ItemSpacing.X*2+5*Scale;
                ImGui.AlignTextToFramePadding();
                string caption=(id>=1000?(settings.Classes[id].AfterPreset?"补位 · ":"自定义 · "):"预设 · ")+label+(assigned?(source==key?"  · 首选":"  · 备用"):
                    settings.Avoids(id,key)?"  · 不放入":source!="auto"?"  → "+SpaceLabel(source):"");
                ImGui.TextColored(assigned?Aqua:Rgb(colors.Ink),FitDepotLabel(caption,available-actions));
                if(ImGui.IsItemHovered())ImGui.SetTooltip(settings.GroupPath(id)+"\n"+(source=="auto"?"自动分配":"首选 "+SpaceLabel(source))+
                    (settings.Avoids(id,key)?" · 本仓已排除":""));
                RightButtons("编辑",action);
                if(Button("编辑")){ImGui.CloseCurrentPopup();EditShelfGroup(id);}
                Same();ImGui.BeginDisabled(!active);
                if(Button(action,assigned))
                {
                    if(draft!=null)
                    {
                        if(assigned)draft.Remove(id,key);else draft.Place(id,key);
                    }
                    else if(assigned)ToggleShelfExclusion(id,key,true);
                    else
                    {
                        SaveGroupHome(id,key);
                        ShelfNotice($"「{settings.GroupName(id)}」已优先放入{SpaceLabel(key)}。");
                    }
                }
                ImGui.EndDisabled();
                if(ImGui.IsItemHovered())ImGui.SetTooltip(assigned?"移出本仓，此后自动分配也不放入。":
                    source=="auto"?"将本仓设为首选。":"把首选从"+SpaceLabel(source)+"改到"+SpaceLabel(key)+"。");
                if(branch && open)
                {
                    ImGui.Indent(14*Scale);
                    foreach(var child in children[id])Draw(child);
                    ImGui.Unindent(14*Scale);
                }
                ImGui.PopID();
            }
            if(query=="")foreach(int id in children[0])Draw(id);
            else foreach(int id in settings.Priority.Where(i=>settings.GroupName(i).Contains(query,StringComparison.OrdinalIgnoreCase)))Draw(id);
            if(shown==0)ImGui.TextDisabled("没有同名分类，可点击上方「新建分类组」。");
        }
        EndPanel();
    }

    private void DrawShelfOffers(ShelfAnalysis report)
    {
        ImGui.TextColored(Gold,"推荐单独收纳");
        if(report.Offers.Length>3)
        {
            Same();
            if(ImGui.SmallButton(moreOffers?"只看前三项":$"全部 {report.Offers.Length} 项"))moreOffers=!moreOffers;
        }
        ImGui.TextDisabled("加入后记住去向，确认整理才搬动");
        ImGui.Separator();
        if(report.Offers.Length==0)
        {
            ImGui.TextWrapped(!report.Ready?"读全库存后，按物品用途和分散情况推荐。":"没有更多需要单独收纳的分类。");
            if(Button("按用途选物品"))EditSpecial(0);
            return;
        }
        foreach(var offer in report.Offers.Take(moreOffers?int.MaxValue:3))
        {
            ImGui.PushID(offer.Group);
            StockIcon(offer.Sample);
            ImGui.AlignTextToFramePadding();
            Text(FitDepotLabel(settings.GroupName(offer.Group),ImGui.GetContentRegionAvail().X-58*Scale));
            Same();ImGui.TextColored(Aqua,offer.Slots+" 格");
            string note=offer.Warehouses>1?$"分布在 {offer.Warehouses} 仓":"现存"+SpaceLabel(offer.At.Keys.Single());
            ImGui.TextDisabled(FitDepotLabel(note+" · "+offer.Reason,ImGui.GetContentRegionAvail().X));
            if(ImGui.IsItemHovered())ImGui.SetTooltip(offer.Reason+"\n"+
                string.Join("    ",offer.At.Select(p=>SpaceLabel(p.Key)+" "+p.Value+" 格")));
            string dest=shelfEdits.GetValueOrDefault(offer.Group)??offer.Targets[0];
            if(!offer.Targets.Contains(dest))dest=offer.Targets[0];
            ImGui.SetNextItemWidth(Math.Max(90*Scale,ImGui.GetContentRegionAvail().X-ImGui.CalcTextSize("加入").X
                -2*ImGui.GetStyle().FramePadding.X-ImGui.GetStyle().ItemSpacing.X-2*Scale));
            if(ImGui.BeginCombo("##target",SpaceLabel(dest)))
            {
                foreach(var key in offer.Targets)
                    if(ImGui.Selectable(SpaceLabel(key)+"    已有 "+offer.At.GetValueOrDefault(key)+" 格"+
                        (settings.Strict.Contains(key)?" · 专用":"")+"###"+key,key==dest))shelfEdits[offer.Group]=dest=key;
                ImGui.EndCombo();
            }
            Same();
            if(Primary("加入"))
            {
                SaveGroupHome(offer.Group,dest);
                ShelfNotice($"已加入「{settings.GroupName(offer.Group)}」 → {SpaceLabel(dest)}。可在「我的指定」修改。");
            }
            ImGui.PopID();
            if(dirty)break;
            ImGui.Spacing();ImGui.Separator();ImGui.Spacing();
        }
        if(!dirty && Button("按用途选物品"))EditSpecial(0);
    }
}
