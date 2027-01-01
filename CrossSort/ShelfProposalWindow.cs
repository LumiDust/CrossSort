using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace CrossSort;

public sealed partial class Plugin
{
    private ShelfProposal? shelfProposal;
    private Plan? proposalSource;

    private void ProposalActions(ShelfProposal draft)
    {
        if(adviceRequested || advice!=null){AdvisorActions(draft);return;}
        ImGui.AlignTextToFramePadding();
        int count=draft.SelectedCount,manual=draft.ManualCount;
        ImGui.TextDisabled(draft.Pending?"正在重算所选方案…":count+manual==0?"勾选推荐或拖动分类后即可应用":
            $"将保存 {count} 项推荐"+(manual==0?"":$"、{manual} 项手动调整")+" · 不移动物品");
        RightButtons("放弃方案","应用所选");
        if(Button("放弃方案"))
        {
            shelfProposal=null;proposalSource=null;analysisResult="";ClearDepotSelection();
            ShelfNotice("已放弃分配草案，保留原来的仓库设置。");return;
        }
        Same();
        ImGui.BeginDisabled(dirty || !draft.CanApply || !ReferenceEquals(proposalSource,plan));
        bool apply=Primary("应用所选");
        ImGui.EndDisabled();
        if(!apply || !draft.CanApply || dirty || !ReferenceEquals(proposalSource,plan))return;
        draft.Apply(settings);
        shelfProposal=null;proposalSource=null;ClearDepotSelection();ClearSuggestion();Change();
        ShelfNotice($"已应用 {count} 项推荐"+(manual==0?"":$"、{manual} 项手动调整")+"。未勾选的推荐沿用原设置，尚未移动物品。");
    }

    private void DrawShelfProposal()
    {
        if(shelfProposal==null || shelfRequested)ClearDepotSelection();
        var draft=shelfProposal??=new();
        if(adviceRequested || advice!=null){DrawAdvisor(draft);return;}
        if(shelfRequested || draft.Pending || !ReferenceEquals(proposalSource,plan))
        {
            var scope=PreviewScope();
            Plan Allocate(Options rules)=>CrossPlan(scope,proposal:rules);
            if(shelfRequested || draft.NeedsAnalysis || !ReferenceEquals(proposalSource,plan))
                draft.Analyze(settings,scope,Allocate,Info);
            else draft.Recalculate(settings,scope,Allocate,Info);
            proposalSource=plan;
            var report=draft.Report;
            if(shelfRequested)
            {
                analysisSerial++;
                analysisResult=report.Summary(previousAnalysis,draft.AutomaticCount);
                previousAnalysis=report;
                log.Information($"CrossSort 第 {analysisSerial} 次分析 · {analysisResult}，生成 {draft.AutomaticCount} 项首选。");
                shelfRequested=false;
            }
            else analysisResult=report.Forecast?"已按勾选和手动调整重算容量，未勾选的推荐沿用原设置。":"当前分配不可执行";
        }
        var data=draft.Report;
        var rules=draft.Rules;
        ImGui.AlignTextToFramePadding();ImGui.TextColored(Gold,"仓库分配草案");
        Same();ImGui.TextColored(Aqua,$"推荐已选 {draft.SelectedCount} / {draft.AutomaticCount}");
        Same();if(ImGui.SmallButton("全选"))draft.CheckAll(true);
        Same();if(ImGui.SmallButton("全不选"))draft.CheckAll(false);
        if(ImGui.IsItemHovered())ImGui.SetTooltip("只取消本次推荐。保留已保存的去向和本次手动调整。");
        string hint=depotSelection.Count>1?$"待拖动 {depotSelection.Count} 组":"勾选采纳 · 拖动改为手动指定";
        Flow(hint);ImGui.TextDisabled(hint);
        if(AdviceBar())return;
        ImGui.TextWrapped($"第 {analysisSerial} 次 · {data.Analyzed:HH:mm:ss}    "+analysisResult);
        if(quickMode)ImGui.TextDisabled("草案按全面整理估算。背包整理不会重排其他仓库。");
        if(!data.Forecast)
        {
            ImGui.PushStyleColor(ImGuiCol.Text,Amber);
            ImGui.TextWrapped(data.Source.Warnings.FirstOrDefault(w=>w.StartsWith("预览未应用"))??"当前分配不可执行");
            ImGui.PopStyleColor();
        }
        if(draft.Excluded.Count>0)
        {
            if(ImGui.SmallButton($"已移出 {draft.Excluded.Count} 项 · 撤销"))ImGui.OpenPopup("exclusions");
            if(ImGui.BeginPopup("exclusions"))
            {
                foreach(var entry in draft.Excluded.ToArray())
                    if(ImGui.MenuItem(rules.GroupName(entry.Group)+" → "+SpaceLabel(entry.Key)+"###undo"+entry))
                        draft.Forget(entry.Group);
                ImGui.EndPopup();
            }
        }
        var cards=data.Shelves;
        if(cards.Length==0){Hint("请先选择参与整理的仓库。");return;}
        int absent=draft.Groups.Count(g=>cards.All(s=>s.Key!=draft.Target(g)));
        if(absent>0)ImGui.TextDisabled($"{absent} 组首选仓未参与，保留原指定。");
        ImGui.Separator();
        var space=ImGui.GetContentRegionAvail();
        var gap=ImGui.GetStyle().ItemSpacing;
        int cols=WorkspaceLayout.Columns(space.X/Scale,cards.Length,255,4);
        int lines=(cards.Length+cols-1)/cols;
        float w=(space.X-gap.X*(cols-1)-1)/cols;
        float h=Math.Max(210*Scale,(space.Y-gap.Y*(lines-1)-2)/lines);
        dropHint="";
        if(movingGroup!=0 && ImGui.GetMouseDragDelta(ImGuiMouseButton.Left,0).Length()>4*Scale)draggingGroup=true;
        for(int i=0;i<cards.Length;i++)
        {
            if(i%cols>0)Same();
            ProposalCard(draft,cards[i],w,h);
        }
        if(movingGroup!=0 && draggingGroup)
            DragCard(rules);
        if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)){movingGroup=0;draggingGroup=false;}
    }

    private void ProposalCard(ShelfProposal draft,ShelfAnalysis.Shelf card,float width,float height)
    {
        string key=card.Key;
        var rules=draft.Rules;
        var at=ImGui.GetCursorScreenPos();
        if(Panel("##proposal"+key,width,height))
        {
            ImGui.TextColored(Gold,SpaceLabel(key)+(rules.Strict.Contains(key)?" · 专用":""));
            string cap=WorkspaceLayout.CapacityLabel(card.Before,card.After,card.Capacity);
            float right=ImGui.GetCursorPosX()+ImGui.GetContentRegionAvail().X-ImGui.CalcTextSize(cap).X;
            if(ImGui.GetItemRectMax().X-ImGui.GetWindowPos().X+5*Scale<right){Same();ImGui.SetCursorPosX(right);}
            ImGui.TextColored(card.After>=card.Capacity?Amber:Rgb(colors.Muted),cap);
            if(draft.Report.Source.Result.TryGetValue(key,out var slots))Capacity(slots);
            if(ImGui.SmallButton("选分类")){shelfExpanded.Clear();shelfQuery="";ImGui.OpenPopup("select");}
            Same();if(ImGui.SmallButton("新建组"))EditSpecial(0,key);
            if(ImGui.BeginPopup("select")){ShelfPicker(key,draft);ImGui.EndPopup();}
            var rows=rules.LocalRows(key,draft.Groups.Where(id=>draft.Target(id)==key))
                .Select(id=>new DepotRow(id,0,false,false,false)).ToList();
            int total=rows.Count(r=>draft.Suggested(r.Id));
            if(total>0)
            {
                bool all=rows.Count(r=>draft.Checked(r.Id))==total;
                string toggle=all?"本仓不选":"本仓全选";
                Flow(toggle);if(ImGui.SmallButton(toggle))draft.CheckAll(!all,key);
                if(ImGui.IsItemHovered())ImGui.SetTooltip("仅切换此仓的 "+total+" 项推荐，不改动手动指定。");
            }
            if(ImGui.BeginChild("##draftRows",Vector2.Zero,false))
            {
                int Used(int id)=>card.Rows.FirstOrDefault(r=>r.Group==id)?.Slots??0;
                if(key=="bag")ImGui.TextDisabled(rows.Count==0?"拖到这里将整组放入背包":"手动指定 · 整组入包");
                else if(rows.Count==0)ImGui.TextDisabled("拖到这里指定首选分类");
                DragScroll();
                for(int j=0;j<rows.Count;j++)ProposalRow(draft,card,rows,j);
                int extra=card.After-rows.Where(r=>!draft.Suggested(r.Id) || draft.Checked(r.Id)).Sum(r=>Used(r.Id));
                if(key=="bag")DrawBagUsage(card,draft.Report.Forecast);
                else
                {
                    if(card.Exclusions.Any(e=>e.Before+e.After>0))
                    {
                        ImGui.TextDisabled("已排除的分类");
                        DrawShelfExclusions(card,rules,false);
                        extra-=card.Exclusions.Sum(e=>e.After);
                    }
                    if(extra>0)ImGui.TextDisabled($"沿用原设置及其他占用    {extra} 格");
                }
            }
            ImGui.EndChild();
        }
        EndPanel();
        if(movingGroup==0 || !draggingGroup || !ImGui.IsMouseHoveringRect(at,at+new Vector2(width,height)))return;
        if(movingFrom==key)return;
        dropHint="首选仓库 → "+SpaceLabel(key);
        ImGui.GetForegroundDrawList().AddRect(at,at+new Vector2(width,height),ImGui.GetColorU32(Aqua),6*Scale,ImDrawFlags.None,2*Scale);
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left) && movingFrom!=key)
        {
            foreach(int id in depotSelection.Ids)draft.Place(id,key);
            ClearDepotSelection();
        }
    }

    private void ProposalRow(ShelfProposal draft,ShelfAnalysis.Shelf card,List<DepotRow> rows,int index)
    {
        int id=rows[index].Id;
        var o=draft.Rules;
        var row=card.Rows.FirstOrDefault(r=>r.Group==id);
        bool auto=draft.Suggested(id);
        bool accepted=draft.Checked(id);
        ImGui.PushID(id);
        if(auto)
        {
            if(ImGui.Checkbox("##accept",ref accepted))draft.Check(id,accepted);
            if(ImGui.IsItemHovered())ImGui.SetTooltip(accepted?"取消后沿用原设置，不会将分类移出此仓。":"勾选后采纳这条推荐。");
            Same();
        }
        string kind=id<1000?"预设":o.Classes[id].AfterPreset?"补位":"自定义";
        var ink=auto?(accepted?Aqua:Rgb(colors.Muted)):Gold;
        var pos=ImGui.GetCursorScreenPos();
        var size=new Vector2(Math.Max(1,ImGui.GetContentRegionAvail().X),Math.Max(ImGui.GetFrameHeight(),ImGui.GetTextLineHeight()+11*Scale));
        ImGui.InvisibleButton("##route",size);
        InsertTarget(card.Key,rows,index,pos,pos+size,draft);
        if(ImGui.IsItemClicked())
        {
            var io=ImGui.GetIO();
            movingGroup=depotSelection.Press(card.Key,rows,index,io.KeyCtrl,io.KeyShift)?id:0;
            movingFrom=card.Key;draggingGroup=false;
        }
        var pen=ImGui.GetWindowDrawList();
        if(ImGui.IsItemHovered() || depotSelection.Contains(id))
            pen.AddRectFilled(pos,pos+size,ImGui.GetColorU32(Rgb(depotSelection.Contains(id)?colors.Active:colors.Field)),4*Scale);
        pen.AddRectFilled(pos+new Vector2(0,2)*Scale,pos+new Vector2(3*Scale,size.Y-2*Scale),ImGui.GetColorU32(ink),2*Scale);
        var point=pos+new Vector2(8,5)*Scale;
        string tag=auto?(accepted?kind:"未选"):"手动 · "+kind;
        pen.AddText(point,ImGui.GetColorU32(ink),tag);
        point.X+=ImGui.CalcTextSize(tag).X+7*Scale;
        if(row is {Sample:>0} && size.X>255*Scale)
        {
            PlacementIcon(row.Sample,new(point.X,pos.Y+2*Scale),size.Y-4*Scale);point.X+=size.Y;
        }
        var actual=auto && accepted && draft.Report.Forecast?draft.Report.Source.AutoHomes?.GetValueOrDefault(id):null;
        bool shifted=actual!=null && actual!=card.Key;
        string amount=auto && !accepted?"沿用":shifted?"腾位调整":(row?.Slots??0)+" 格";
        var tail=pos.X+size.X-ImGui.CalcTextSize(amount).X-2*Scale;
        pen.AddText(point,ImGui.GetColorU32(Rgb(auto && !accepted?colors.Muted:colors.Ink)),FitDepotLabel(o.GroupName(id),tail-point.X-5*Scale));
        pen.AddText(new(tail,point.Y),ImGui.GetColorU32(Rgb(colors.Muted)),amount);
        if(ImGui.IsItemHovered() && !draggingGroup)
            ImGui.SetTooltip(o.GroupPath(id)+"\n"+(auto?"推荐放入 "+SpaceLabel(card.Key):"手动指定")+" · "+KindLabel(id,o.Classes[id])+
                "\n"+(auto && !accepted?"未采纳，沿用":"当前去向")+" "+string.Join(" → ",o.Destinations(id).Select(SpaceLabel).DefaultIfEmpty("自动分配"))+
                (shifted?"\n本次为同类腾位，预计主要存放在 "+SpaceLabel(actual!):"")+
                "\n拖到其他仓库更换首选，右键管理");
        if(ImGui.BeginPopupContextItem("##routeActions"))
        {
            ImGui.TextColored(Gold,o.GroupName(id));
            GroupMenu(id,draft);
            if(ImGui.MenuItem("编辑分类组"))EditShelfGroup(id);
            if(auto && ImGui.MenuItem(accepted?"取消勾选":"勾选此推荐"))draft.Check(id,!accepted);
            if(auto && ImGui.MenuItem("固定到此仓"))draft.Place(id,card.Key);
            if(ImGui.BeginMenu("改存到"))
            {
                foreach(var s in draft.Report.Shelves)
                    if(ImGui.MenuItem(SpaceLabel(s.Key)+"###pick"+s.Key,"",s.Key==card.Key))draft.Place(id,s.Key);
                ImGui.EndMenu();
            }
            if(ImGui.MenuItem("移出本仓，今后不放入"))draft.Remove(id,card.Key);
            if(draft.Picks.ContainsKey(id) && ImGui.MenuItem("撤销本次调整"))draft.Forget(id);
            ImGui.EndPopup();
        }
        ImGui.PopID();
    }
}
