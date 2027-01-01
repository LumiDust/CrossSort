using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using Inv=Dalamud.Game.Inventory.GameInventoryType;

namespace CrossSort;

public sealed partial class Plugin
{
    // A visible slot can refer to different physical slots after the game sorts it.
    // Keep the original snapshot until the user explicitly selects it again.
    private readonly Dictionary<Cell,Offer> saleCells=[];

    private unsafe string? NativeSaleStore(Inv type)
    {
        if(Bag.Contains(type))return "bag";
        int page=Array.IndexOf(Saddle,type);
        if(page>=0)return Visible("InventoryBuddy") && page*35<CurrentBirdCapacity()?"bird":null;
        if(!RetainerPages.Contains(type) || !condition[ConditionFlag.OccupiedSummoningBell] ||
           Visible("RetainerList") || !(Visible("InventoryRetainer") || Visible("InventoryRetainerLarge")))return null;
        var manager=RetainerManager.Instance();
        if(manager==null || !manager->IsReady)return null;
        var active=manager->GetActiveRetainer();
        if(active==null || !active->Available || active->RetainerId==0)return null;
        string key=active->RetainerId.ToString();
        return RetainerInventoryOwner(manager,key,active->NameString)?key:null;
    }

    private bool CurrentSaleCell(Offer row)
    {
        var p=row.Pick;
        return previewStores.TryGetValue(row.Store,out var store) && (uint)p.Slot<store.Slots.Length &&
            p.Matches(store.Slots[p.Slot]) && (p.Physical.Page<0 ||
            displayOrders.TryGetValue(row.Store,out var order) && order.DisplayAt(p.Physical)==p.Slot);
    }

    private void ClearGridSelection()
    {
        saleCells.Clear();selected.Clear();bagSelection.Clear();
        focus=dragging=0;focusSlot=collapseSlot=-1;dropItems=[];
    }

    private void ToggleSaleCell(int slot,Stack item)
    {
        // Preserve the ordinary first click when Ctrl is pressed on the next bag cell.
        if(saleCells.Count==0 && view=="bag")
            foreach(var pick in bagSelection.Values.Where(ValidPick))
                saleCells[new("bag",pick.Slot)]=new("bag",pick);
        var cell=new Cell(view,slot);
        if(!saleCells.Remove(cell))saleCells[cell]=SnapshotOffer(view,slot,item);
        FocusSaleCells(slot);
    }

    private void FocusSaleCells(int slot)
    {
        // The ordinary item menu and drag-to-deposit only act on the current store.
        selected.Clear();bagSelection.Clear();focus=dragging=0;focusSlot=collapseSlot=-1;dropItems=[];
        showWarnings=false;
        foreach(var row in saleCells.Values)
        {
            if(row.Store!=view || !CurrentSaleCell(row))continue;
            var p=row.Pick;
            selected.Add(p.Item.Id);
            if(view=="bag" && ValidPick(p))bagSelection[p.Slot]=p;
            if(focus==0 || slot==p.Slot)
            {
                focus=p.Item.Id;
                focusSlot=view=="bag"?p.Slot:-1;
            }
        }
    }

    private void OpenSelectedListings()
    {
        if(saleCells.Values.FirstOrDefault(row=>!CurrentSaleCell(row)) is {} changed)
        {
            toasts.ShowNormal($"市场上架 · {Label(changed.Store)} 的「{Name(changed.Pick.Item.Id)}」格位已变化，请重新选择。");
            return;
        }
        OpenListing(saleCells.Values);
    }

    private void SaleSelectionBar()
    {
        if(demo || saleCells.Count==0)return;
        string label=$"上架市场 · {saleCells.Count} 格…";
        Flow(label);
        if(Button(label))OpenSelectedListings();
        if(ImGui.IsItemHovered())
            ImGui.SetTooltip(string.Join("   ",saleCells.Values.GroupBy(row=>row.Store).Select(g=>$"{Label(g.Key)} {g.Count()} 格"))+
                "\nCtrl + 左键反选。确认上架前将核对库存和可用出售栏。");
        Flow("清空多选");
        if(ImGui.SmallButton("清空多选"))ClearGridSelection();
    }

    private void SaleCellMenu(int slot,Stack item,bool batch)
    {
        if(batch)
        {
            if(ImGui.MenuItem($"上架市场 · {saleCells.Count} 格…"))OpenSelectedListings();
            return;
        }
        bool bagMulti=view=="bag" && bagSelection.ContainsKey(slot) && bagSelection.Count>1;
        if(ImGui.MenuItem(bagMulti?$"上架市场 · {bagSelection.Count} 格…":"上架市场…"))
            OpenListing(bagMulti?bagSelection.Values.Select(p=>new Offer("bag",p)):[SnapshotOffer(view,slot,item)]);
    }
}
