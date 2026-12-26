using Dalamud.Bindings.ImGui;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly Dictionary<int,DepositPick> deposits=new();
    private readonly Dictionary<Cell,Stack> delivered=new();
    private bool onlyMarked;
    private void ClearDeposits()
    {
        deposits.Clear();delivered.Clear();dirty=true;onlyMarked=false;depositNotice="";
    }
    private void OpenDepositList(uint id=0)
    {
        OpenFavorites();bagList=BagList.Once;onlyMarked=false;
        favoriteFilter=id==0?"":id.ToString();
        if(id!=0 && stores.TryGetValue("bag",out var bag))
            page=Math.Max(0,Array.FindIndex(bag.Slots,x=>x?.Id==id))/35;
    }
    private bool ValidPick(DepositPick pick)=>stores.TryGetValue("bag",out var pack) &&
        pick.Matches(pack.Slots[pick.Slot]) && (demo || Ordered("bag") &&
        displayOrders["bag"].PhysicalAt(pick.Slot)==pick.Physical);
    private void ToggleDeposit(int slot,Stack stack)
    {
        if(Running || slot<0 || slot>=140 || !Ordered("bag") || stack.Locked)return;
        depositNotice="";
        if(!deposits.Remove(slot,out var previous) || !ValidPick(previous))
            deposits[slot]=new(slot,demo?new(slot/35,slot%35):displayOrders["bag"].PhysicalAt(slot),stack);
        dirty=true;
        if(section==2)bagList=BagList.Once;
    }
    private string DepositTarget(int slot)
    {
        if(!deposits.TryGetValue(slot,out var pick))return "";
        if(!ValidPick(pick))return "格位已变化，请取消后重选";
        var move=(plan.Inbound??plan.Deposits?.Start)?.FirstOrDefault(m=>m.Pick==pick);
        string destination=move!=null?Label(move.To.Key):pick.Target!=null?Label(pick.Target)+"（待核对）":"等待规划";
        return $"×{pick.Amount} → {destination}"+(pick.Partial?$"   留 {pick.Item.Count-pick.Amount}":"");
    }
    private void DepositList(Stack?[] bag)
    {
        if(settings.TransitOnly)
        {
            ImGui.TextWrapped($"已暂停 {deposits.Count} 格入库。请在「整理预览」重新勾选背包后继续。");
            if(deposits.Count>0 && Button("清除本次入库"))ClearDeposits();
            return;
        }
        ImGui.TextWrapped("勾选格位，点击「数量与仓库」批量修改。也可按住 Ctrl 多选左侧物品，拖到下方仓库。");
        DepositTargets();
        if(deposits.Count==0)onlyMarked=false;
        ImGui.BeginDisabled(deposits.Count==0);
        ImGui.Checkbox("只看已标记",ref onlyMarked);
        Same();if(Button("数量与仓库…"))EditDeposits(deposits.Values.OrderBy(p=>p.Slot).ToArray());
        Same();if(Button("清空标记"))ClearDeposits();
        Same();bool preview=Button("查看整理预览");
        ImGui.EndDisabled();
        if(preview){section=0;view="bag";return;}
        foreach(var stale in deposits.Values.Where(p=>!ValidPick(p)).ToArray())
        {
            ImGui.TextColored(Amber,$"{Name(stale.Item.Id)}   第 {stale.Slot/35+1} 页 {stale.Slot%35+1} 格已变化");
            Same();if(ImGui.SmallButton($"移除##stale{stale.Slot}")){deposits.Remove(stale.Slot);dirty=true;}
        }
        if(plan.Warnings.FirstOrDefault() is {} warning && warning.StartsWith("预览未应用"))ImGui.TextWrapped(warning);
        for(int i=0;i<bag.Length;i++)
        {
            if(bag[i] is not {} x || x.Locked)continue;
            bool active=deposits.TryGetValue(i,out var pick) && ValidPick(pick);
            if(onlyMarked && !active)continue;
            string name=Name(x.Id);
            if(!name.Contains(favoriteFilter,StringComparison.OrdinalIgnoreCase) && !x.Id.ToString().Contains(favoriteFilter))continue;
            ImGui.PushID(i);
            ImGui.BeginDisabled(!Ordered("bag"));
            if(ImGui.Checkbox("##deposit",ref active))ToggleDeposit(i,x);
            Same();StockIcon(x.Id,"deposit");
            if(Button($"{name}  {x.Grade} ×{x.Count}")){page=i/35;SelectSource(i,x,ImGui.GetIO().KeyCtrl);}
            ItemGroupPopup(x.Id);
            Same();ImGui.TextDisabled(DepositPick.Position(i));
            Same();if(ImGui.SmallButton("设置"))EditDeposits([WithMark(Snapshot(i,x))]);
            ImGui.EndDisabled();
            if(active)Hint(DepositTarget(i));
            ImGui.PopID();
        }
    }
}
