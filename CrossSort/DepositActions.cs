using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    // Ctrl selects physical bag cells. The existing permanent rules still use item IDs.
    private readonly Dictionary<int,DepositPick> bagSelection=new();
    private DepositPick[] dropItems=[],editingDeposits=[];
    private bool editRequested;
    private string? editTarget;
    private bool keepDestinations;
    private int perSlot=1;
    private int collapseSlot=-1;
    private bool dropHovered;
    private string depositNotice="";
    private IEnumerable<string> DepositKeys()=>LookupKeys().Append("bird");
    private string TargetName(string? key)=>key==null?"自动分配":Label(key);
    private DepositPick Snapshot(int slot,Stack item)=>new(slot,demo?new(slot/35,slot%35):
        displayOrders["bag"].PhysicalAt(slot),item);
    private DepositPick WithMark(DepositPick p)=>deposits.TryGetValue(p.Slot,out var prior) &&
        prior.Physical==p.Physical && prior.Matches(p.Item)?p with{Quantity=prior.Quantity,Target=prior.Target}:p;
    private void SelectSource(int slot,Stack x,bool ctrl)
    {
        if(!ctrl)bagSelection.Clear();
        if(!ctrl || !bagSelection.Remove(slot))bagSelection[slot]=Snapshot(slot,x);
        selected.Clear();
        foreach(var p in bagSelection.Values)selected.Add(p.Item.Id);
        focusSlot=bagSelection.ContainsKey(slot)?slot:bagSelection.Keys.LastOrDefault(-1);
        focus=focusSlot<0?0:bagSelection[focusSlot].Item.Id;
    }
    private DepositPick[] Sources(int slot,Stack x)
    {
        if(bagSelection.ContainsKey(slot))
            return bagSelection.Values.OrderBy(p=>p.Slot).Select(WithMark).ToArray();
        return [WithMark(Snapshot(slot,x))];
    }
    private string? DepositIssue(DepositPick[] rows)
    {
        if(settings.TransitOnly)return "背包仅中转。请在「整理预览」勾选背包后再指定入库。";
        if(rows.Length==0 || Running)return "请先选择背包格位。";
        foreach(var p in rows)
        {
            if(!ValidPick(p))return $"{DepositPick.Position(p.Slot)}发生变化，请重新选择。";
            if(!p.ValidAmount)return $"{Name(p.Item.Id)} 的存入数量应为 1 至 {p.Item.Count}。";
            if(p.Partial && settings.NoBag.Contains(p.Item.Id))
                return $"「{Name(p.Item.Id)}」已设为不放入背包。请全部存入，或先取消该规则。";
            if(p.Target is not {} key)continue;
            if(!Included(key) || key!="bird" && !LookupKeys().Contains(key))
                return $"请先在整理预览中勾选「{Label(key)}」。";
            var live=stores["bag"].Slots[p.Slot]!;
            if(settings.Avoids(live.Group,key) && !settings.Accepts(live,key,Info(live.Id)))
                return $"「{Label(key)}」已排除该分类。请先到「我的指定」允许放入。";
            if(!settings.Accepts(live,key,Info(live.Id)))
                return $"「{Label(key)}」只收指定分类，无法存入「{Name(live.Id)}」。";
        }
        return null;
    }
    private void MarkDeposits(DepositPick[] rows)
    {
        if(section==2)bagList=BagList.Once;
        if(DepositIssue(rows) is {} problem){depositNotice=problem;return;}
        foreach(var p in rows)deposits[p.Slot]=p;
        dirty=true;depositNotice="";
    }
    private void EditDeposits(DepositPick[] rows)
    {
        if(rows.Length==0)return;
        editingDeposits=rows.ToArray();editRequested=true;
        editTarget=rows[0].Target;
        keepDestinations=rows.Any(p=>p.Target!=editTarget);
        perSlot=1;
    }
    private void DrawDepositEditor()
    {
        const string title="仅本次存入 · 数量与仓库###editDeposit";
        if(editRequested){editRequested=false;ImGui.OpenPopup(title);}
        if(editingDeposits.Length==0)return;
        ImGui.SetNextWindowSize(new Vector2(Math.Min(550*Scale,ImGui.GetIO().DisplaySize.X-20),0));
        if(!ImGui.BeginPopupModal(title,ImGuiWindowFlags.AlwaysAutoResize))return;
        try
        {
            int count=editingDeposits.Length;
            Text("存入仓库");Same();ImGui.SetNextItemWidth(215*Scale);
            if(ImGui.BeginCombo("##dest",keepDestinations?"保留各自去向":TargetName(editTarget)))
            {
                if(count>1 && ImGui.Selectable("保留各自去向",keepDestinations))keepDestinations=true;
                if(ImGui.Selectable("自动分配",!keepDestinations && editTarget==null)){editTarget=null;keepDestinations=false;}
                foreach(string k in DepositKeys())
                {
                    ImGui.BeginDisabled(!Included(k));
                    if(ImGui.Selectable(Label(k)+(Included(k)?"":" · 未参与")+"###target"+k,!keepDestinations && editTarget==k))
                    {editTarget=k;keepDestinations=false;}
                    ImGui.EndDisabled();
                }
                ImGui.EndCombo();
            }
            if(count>1)
            {
                Text("每格最多");Same();ImGui.SetNextItemWidth(110*Scale);
                ImGui.InputInt("##perSlot",ref perSlot);perSlot=Math.Clamp(perSlot,1,99999);
                Same();if(Button("批量填写"))
                    for(int i=0;i<count;i++)editingDeposits[i]=editingDeposits[i] with{Quantity=Math.Min(perSlot,editingDeposits[i].Item.Count)};
                Same();if(Button("全部存入"))
                    for(int i=0;i<count;i++)editingDeposits[i]=editingDeposits[i] with{Quantity=null};
            }
            ImGui.Separator();
            var height=Math.Min(ImGui.GetIO().DisplaySize.Y*0.45f,(ImGui.GetFrameHeightWithSpacing()*2+12*Scale)*Math.Min(5,count));
            if(ImGui.BeginChild("##depositRows",new Vector2(0,height),false))
            for(int i=0;i<count;i++)
            {
                var p=editingDeposits[i];
                ImGui.PushID(p.Slot);
                StockIcon(p.Item.Id);
                Text($"{Name(p.Item.Id)} {p.Item.Grade} ×{p.Item.Count}    {DepositPick.Position(p.Slot)}");
                Text("存入");Same();ImGui.SetNextItemWidth(125*Scale);
                int n=p.Amount;
                if(ImGui.InputInt("##qty",ref n))p=p with{Quantity=n};
                Same();if(Button("全部"))p=p with{Quantity=null};
                editingDeposits[i]=p;
                Same();
                if(p.ValidAmount)Hint($"留 {p.Item.Count-p.Amount}    → {TargetName(keepDestinations?p.Target:editTarget)}");
                else ImGui.TextColored(Amber,$"可填 1 至 {p.Item.Count}");
                ImGui.Separator();ImGui.PopID();
            }
            ImGui.EndChild();
            var result=keepDestinations?editingDeposits:editingDeposits.Select(p=>p with{Target=editTarget}).ToArray();
            string? problem=DepositIssue(result);
            if(problem!=null)ImGui.TextColored(Amber,problem);
            else ImGui.TextWrapped("只更新本次预览。指定数量以外的部分留在背包，确认整理后执行。");
            ImGui.BeginDisabled(problem!=null);
            bool apply=Primary($"应用到预览  {count} 格");
            ImGui.EndDisabled();Same();
            if(Button("取消") || apply)
            {
                if(apply)MarkDeposits(result);
                editingDeposits=[];ImGui.CloseCurrentPopup();
            }
        }
        finally{ImGui.EndPopup();}
    }
    private void DepositMenu(int slot,Stack x)
    {
        var rows=Sources(slot,x);
        bool all=rows.All(p=>deposits.TryGetValue(p.Slot,out var mark) && ValidPick(mark));
        if(ImGui.BeginMenu(rows.Length==1?"仅本次存入":$"仅本次存入 {rows.Length} 格"))
        {
            if(all && rows.Length==1)ImGui.TextDisabled(DepositTarget(slot));
            if(ImGui.MenuItem("设置数量与仓库…"))EditDeposits(rows);
            if(all && ImGui.MenuItem("取消本次存入"))
            {
                foreach(var p in rows)deposits.Remove(p.Slot);
                dirty=true;depositNotice="";
            }
            ImGui.Separator();
            ImGui.TextDisabled(rows.Length==1?$"本次计划 ×{rows[0].Amount}":"按各格数量存入");
            if(ImGui.MenuItem("自动分配"))MarkDeposits(rows.Select(p=>p with{Target=null}).ToArray());
            foreach(string key in DepositKeys())
            {
                bool enabled=Included(key);
                if(ImGui.MenuItem(Label(key)+(enabled?"":" · 未参与")+"###store"+key,"",all && rows.All(p=>p.Target==key),enabled))
                    MarkDeposits(rows.Select(p=>p with{Target=key}).ToArray());
            }
            ImGui.EndMenu();
        }
    }
    private void DepositTargets()
    {
        var chosen=bagSelection.Count>0 ? bagSelection.Values.Select(WithMark).ToArray() : deposits.Values.ToArray();
        if(chosen.Length>0)Text(bagSelection.Count>0?$"仅本次存入 · 已选 {chosen.Length} 格，点击仓库指定去向":$"点击仓库调整已标记的 {chosen.Length} 格");
        foreach(string key in DepositKeys())
        {
            string label=Label(key);
            if(ImGui.GetCursorPosX()>15*Scale && ImGui.GetContentRegionAvail().X<ImGui.CalcTextSize(label).X+38*Scale)
                ImGui.NewLine();
            if(Button(label+"###deposit"+key))
            {
                if(chosen.Length==0)depositNotice="请先点选左侧物品，或将物品拖到仓库名称上。";
                else MarkDeposits(chosen.Select(p=>p with{Target=key}).ToArray());
            }
            DropTarget(key);
            if(ImGui.IsItemHovered())ImGui.SetTooltip(!Included(key)?"未参与整理，请先在整理预览中勾选":"把左侧物品拖到这里，或选中后点击指定去向");
            Same();
        }
        ImGui.NewLine();
        if(depositNotice!="")ImGui.TextColored(Amber,depositNotice);
    }
    private void DropTarget(string key)
    {
        if(dropItems.Length==0 || key=="bag" || ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).Length()<4)return;
        var a=ImGui.GetItemRectMin();var b=ImGui.GetItemRectMax();
        if(!ImGui.IsMouseHoveringRect(a,b))return;
        dropHovered=true;
        var rows=dropItems.Select(p=>p with{Target=key}).ToArray();
        var issue=DepositIssue(rows);
        ImGui.GetWindowDrawList().AddRect(a,b,ImGui.GetColorU32(issue==null?Aqua:Amber),4,ImDrawFlags.None,2*Scale);
        ImGui.SetTooltip(issue??$"松开标记 {rows.Length} 格 → {Label(key)}，确认整理后执行");
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            MarkDeposits(rows);dragging=0;dropItems=[];collapseSlot=-1;
        }
    }
    private void EndDepositDrag()
    {
        if(!dropHovered && dropItems.Length>0 && ImGui.IsMouseDragging(ImGuiMouseButton.Left,4))
        {
            ImGui.BeginTooltip();
            var first=dropItems[0];
            StockIcon(first.Item.Id);
            Text(dropItems.Length==1?$"{Name(first.Item.Id)} {first.Item.Grade} ×{first.Amount}":$"已选 {dropItems.Length} 格");
            Hint("拖到仓库名称指定去向");
            ImGui.EndTooltip();
        }
        dropHovered=false;
        if(ImGui.IsMouseReleased(ImGuiMouseButton.Left) && collapseSlot>=0 &&
            ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).Length()<4 &&
            bagSelection.TryGetValue(collapseSlot,out var p) && ValidPick(p))
            SelectSource(p.Slot,p.Item,false);
        if(!ImGui.IsMouseDown(ImGuiMouseButton.Left)){dropItems=[];collapseSlot=-1;dragging=0;}
    }
}
