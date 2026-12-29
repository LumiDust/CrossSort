using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private ArmoryContinuation? armorPending;
    private string armorRetryNotice="";
    private void DrawContinuation(ArmoryContinuation pending)
    {
        ImGui.TextColored(Amber,$"中转待存 {pending.Remaining.Length} 件 · 只继续已核实的装备");
        Flow("刷新目标库存");
        if(Button("刷新目标库存")){armorRetryNotice="";StartTour();return;}
        Flow("核对并续存…");
        if(Button("核对并续存…")){armorRetryNotice="";ImGui.OpenPopup("##resumeArmory");}
        Flow("清除待存记录");
        if(ImGui.SmallButton("清除待存记录")){armorPending=null;return;}
        if(!ImGui.BeginPopup("##resumeArmory"))return;
        try
        {
            if(ImGui.BeginChild("##remaining",new System.Numerics.Vector2(420*Scale,Math.Min(9,pending.Remaining.Length+1)*ImGui.GetFrameHeightWithSpacing()),false))
                foreach(var m in pending.Remaining)Text($"{Name(m.Item.Id)} {m.Item.Grade} · 背包第 {m.From.Slot+1} 格 → {Label(m.To.Key)}");
            ImGui.EndChild();
            ImGui.TextWrapped("确认后重新核对背包、套装与原目标仓库。未确认的移动需自行检查。");
            if(armorRetryNotice!="")ImGui.TextWrapped(armorRetryNotice);
            if(Button("取消"))ImGui.CloseCurrentPopup();
            Same();
            if(Primary("确认续存"))
            {
                try
                {
                    if(requiresRead || MissingScope)throw new InvalidOperationException("请先刷新目标库存。");
                    if(Running || sortDialog || demo || native!=null || production!=null || ipcRequest?.Active==true ||
                       character==0 || character!=player.ContentId || BellOpen() || Visible("InventoryBuddy") ||
                       UnsafeWindow() || BlockingReason()!="" || InventoryConflict()!="" || bellSession.Pending ||
                       Read(Bag,140) is not {} bag || !Ordered("bag"))
                        throw new InvalidOperationException("请结束其他交互，等待背包就绪。");
                    var scope=Scope().Where(s=>s.Key!="bag").Prepend(new Store("bag","背包",bag,DateTime.Now)).ToList();
                    var path=pending.Recheck(character,client.TerritoryType,scope,settings,Info,GuardArmoryPiece);
                    ImGui.CloseCurrentPopup();ConfirmSort(path);
                }
                catch(InvalidOperationException e){armorRetryNotice=e.Message;}
            }
        }
        finally{ImGui.EndPopup();}
    }

    private ArmoryLayout? armory;
    private Schedule? armoryPlan;
    private readonly HashSet<uint> armorSelected=[];
    private Dictionary<uint,string> armorSkipped=[];
    private bool armorDeposit,armorReview,armorMovable;
    private string armorSearch="",armorNotice="";
    private int armorPart;
    private long armorRefresh;
    private uint armorZone;

    private void ResetArmory()
    {
        armory=null;armoryPlan=null;armorRefresh=0;armorNotice=armorSearch="";
        armorDeposit=armorReview=armorMovable=false;armorPart=0;
        armorSelected.Clear();armorSkipped.Clear();
    }

    private Schedule ArmoryPreview(ArmoryLayout snapshot,Stack?[] bag)
    {
        armorSkipped.Clear();
        if(!armorDeposit)return snapshot.Arrange(bag,Info);
        var scope=PreviewScope().Where(s=>s.Key!="bag").Prepend(new Store("bag","背包",bag,DateTime.Now)).ToList();
        return snapshot.Deposit(scope,settings,armorSelected,Info,out armorSkipped);
    }

    private void RefreshArmory()
    {
        armory=null;armoryPlan=null;armorReview=false;armorNotice="";
        armorRefresh=Environment.TickCount64+2500;
        try
        {
            if(Read(Bag,140) is not {} bag || !Ordered("bag"))throw new InvalidOperationException("等待背包格位就绪。");
            var snapshot=ReadArmory(bag);
            armorSelected.IntersectWith(snapshot.Items.OfType<Stack>().Where(x=>!x.Locked).Select(x=>x.Id));
            armoryPlan=ArmoryPreview(snapshot,bag);
            armory=snapshot;armorZone=client.TerritoryType;
        }
        catch(InvalidOperationException ex){armorNotice=ex.Message;}
    }

    private void StartArmory(Schedule path)
    {
        if(Running || sortDialog || demo || native!=null || production!=null || character==0 ||
            player.ContentId!=character || armorZone!=client.TerritoryType || bellSession.Pending ||
            BellOpen() || Visible("InventoryBuddy") || UnsafeWindow() || BlockingReason()!="" || InventoryConflict()!="")
        {armorNotice="请结束其他操作，关闭雇员和鸟包窗口后重新确认。";return;}
        try
        {
            if(Read(Bag,140) is not {} bag || !Ordered("bag") || dirty || path.Count==0 ||
               !path.Before["bag"].SequenceEqual(bag) || armorDeposit && (requiresRead || MissingScope))
                throw new InvalidOperationException("库存或整理范围发生变化。");
            var live=ReadArmory(bag);
            if(!live.Items.SequenceEqual(path.Before[ArmoryLayout.Key]) ||
               !live.Parts.SequenceEqual(path.Armory!.Parts) ||
               !ArmoryPreview(live,bag).Visits.SelectMany(v=>v.Moves).SequenceEqual(path.Visits.SelectMany(v=>v.Moves)))
                throw new InvalidOperationException("装备、保护状态或预计去向发生变化。");
            armorReview=false;armorSelected.Clear();armoryPlan=null;armory=null;armorRefresh=0;
            ConfirmSort(path);
        }
        catch(InvalidOperationException ex)
        {
            RefreshArmory();armorNotice=ex.Message+" 已取消本次确认，请重新预览。";
        }
    }

    private void DrawArmory()
    {
        if(demo){ImGui.TextDisabled("兵装库需要登录角色后读取。");return;}
        if(armorPending is {} pending)
        {
            DrawContinuation(pending);
            if(Running)return;
            ImGui.Separator();
        }
        if(!tourFailed && noticePage==ArmoryPage && tourNotice!="")Hint(tourNotice);
        if(!armorReview)
        {
            if(ViewTab("仅排内部顺序",!armorDeposit) && armorDeposit)ResetArmory();
            Same();
            if(ViewTab("存入仓库",armorDeposit) && !armorDeposit){ResetArmory();armorDeposit=true;}
            Same();if(Button("重读兵装库"))RefreshArmory();
            if(armorDeposit)
            {
                Flow("刷新仓库库存");
                if(Button("刷新仓库库存")){StartTour();return;}
            }
            if(Environment.TickCount64>=armorRefresh && !dirty)RefreshArmory();
        }
        if(armorNotice!="")ImGui.TextColored(Amber,armorNotice);
        if(armory is not {} snapshot || armoryPlan is not {} path)
        {
            if(armorNotice=="")ImGui.TextDisabled("正在读取兵装库和保护规则…");
            return;
        }
        int total=snapshot.Items.Count(x=>x!=null),locked=snapshot.Items.Count(x=>x?.Locked==true);
        var transfers=path.Visits.Skip(1).SelectMany(v=>v.Moves).ToDictionary(m=>m.Item.Id);
        var arranged=path.Goal[ArmoryLayout.Key].Select((x,i)=>(x,i)).Where(p=>p.x is {Locked:false})
            .ToDictionary(p=>p.x!.Id,p=>p.i);
        bool missing=armorDeposit && (MissingScope || requiresRead);
        if(!armorReview)
        {
            ImGui.TextDisabled(armorDeposit?"按现有存放偏好和分类入库。只借背包空格中转，已勾选的仓库将在执行时核对。":
                "各部位按品级从高到低排列，再按职业类别和物品编号排序。保护装备固定原位。筛选只影响显示，整理范围为全部部位。");
            ImGui.SetNextItemWidth(130*Scale);
            if(ImGui.BeginCombo("##armorPart",armorPart==0?"全部部位":snapshot.Parts[armorPart-1].Name))
            {
                if(ImGui.Selectable("全部部位",armorPart==0))armorPart=0;
                for(int j=0;j<snapshot.Parts.Length;j++)
                    if(ImGui.Selectable(snapshot.Parts[j].Name,armorPart==j+1))armorPart=j+1;
                ImGui.EndCombo();
            }
            Same();ImGui.SetNextItemWidth(175*Scale);
            ImGui.InputTextWithHint("##armorSearch","装备名或 ID",ref armorSearch,80);
            Same();ImGui.Checkbox("只看可移动",ref armorMovable);
        }
        var range=armorPart==0?null:snapshot.Parts[armorPart-1];
        bool Changed(int i,Stack x)=>armorDeposit?transfers.ContainsKey(x.Id):arranged.GetValueOrDefault(x.Id,i)!=i;
        var rows=Enumerable.Range(0,snapshot.Items.Length).Where(i=>snapshot.Items[i] is {} x &&
            (armorReview?Changed(i,x):(!armorMovable || !x.Locked) &&
             (range==null || i>=range.Start && i<range.Start+range.Length) &&
             (armorSearch=="" || Name(x.Id).Contains(armorSearch,StringComparison.OrdinalIgnoreCase) ||
                x.Id.ToString().Contains(armorSearch)))).ToArray();
        if(armorDeposit && !armorReview)
        {
            Flow("勾选可移动项");
            if(Button("勾选可移动项"))
            {
                foreach(var i in rows)if(snapshot.Items[i] is {Locked:false} x)armorSelected.Add(x.Id);
                armorRefresh=0;
            }
            Same();if(Button("清空选择")){armorSelected.Clear();armorRefresh=0;}
        }
        ImGui.Separator();
        if(missing)ImGui.TextColored(Amber,"请先刷新所选仓库库存。");
        string summary=$"保护 {locked} 件   可移动 {total-locked} 件   "+(armorDeposit?
            $"已选 {armorSelected.Count}   可入库 {transfers.Count}   留原位 {armorSkipped.Count}":
            path.Count>0?$"计划移动 {path.Count} 步":"无需调整");
        ImGui.AlignTextToFramePadding();ImGui.TextColored(Gold,summary);
        if(armorReview)
        {
            Flow("返回修改");if(Button("返回修改")){armorReview=false;armorRefresh=0;return;}
            Same();ImGui.BeginDisabled(armorPending!=null && armorDeposit);
            bool startArmor=Primary(armorDeposit?"确认存入仓库":"确认仅排内部");
            ImGui.EndDisabled();
            if(startArmor){StartArmory(path);return;}
            if(armorDeposit)ImGui.TextWrapped($"本次借用 {transfers.Count} 个背包空格。只移出下列装备，若中途停止，尚未入库的装备会保留在背包。"+
                (path.RetainerVisits>0?"请在有雇员铃的地图确认，中转开始后不会跨图。":""));
        }
        else if(!missing && path.Count>0 && armorRefresh!=0)
        {
            Flow("核对并整理");if(Primary("核对并整理")){armorReview=true;armorNotice="";return;}
        }
        if(!ImGui.BeginTable("##armory",5,ImGuiTableFlags.ScrollY|ImGuiTableFlags.ScrollX|
            ImGuiTableFlags.RowBg|ImGuiTableFlags.BordersInnerV))return;
        try
        {
            foreach(var (label,width) in new[]{("原位置",115),("装备",255),("品级",55),("预计去向",192),("保护或保留原因",186)})
                ImGui.TableSetupColumn(label,ImGuiTableColumnFlags.WidthFixed,width*Scale);
            ImGui.TableSetupScrollFreeze(1,1);ImGui.TableHeadersRow();
            foreach(int i in rows)
            {
                var x=snapshot.Items[i]!;
                ImGui.PushID(i);ImGui.TableNextRow();ImGui.TableNextColumn();
                Text(snapshot.Position(i));ImGui.TableNextColumn();
                if(armorDeposit && !armorReview && !x.Locked)
                {
                    bool selected=armorSelected.Contains(x.Id);
                    if(ImGui.Checkbox("##deposit",ref selected))
                    {if(selected)armorSelected.Add(x.Id);else armorSelected.Remove(x.Id);armorRefresh=0;}
                    Same();
                }
                StockIcon(x.Id);Text(Name(x.Id)+(x.Hq?" HQ":""));
                ImGui.TableNextColumn();Text(Info(x.Id).ItemLevel.ToString());
                ImGui.TableNextColumn();
                if(!Changed(i,x))ImGui.TextDisabled("原位");
                else if(armorDeposit)Hint(Label(transfers[x.Id].To.Key));
                else Hint(snapshot.Position(arranged[x.Id]));
                ImGui.TableNextColumn();
                if(armorSkipped.TryGetValue(x.Id,out var why))ImGui.TextColored(Amber,why);
                else if(x.Locked)ImGui.TextDisabled(snapshot.Reasons[i]);
                else ImGui.TextDisabled(armorReview?"—":"可移动");
                if(!armorReview && (!x.Locked || settings.ProtectedGear.Contains(x.Id)))
                {
                    bool wasProtected=settings.ProtectedGear.Contains(x.Id);
                    GearProtection(x.Id);
                    if(wasProtected!=settings.ProtectedGear.Contains(x.Id))armorRefresh=0;
                }
                ImGui.PopID();
            }
        }
        finally{ImGui.EndTable();}
    }
}
