using FFXIVClientStructs.FFXIV.Client.Game.UI;
using InventoryType=FFXIVClientStructs.FFXIV.Client.Game.InventoryType;
using Inv=Dalamud.Game.Inventory.GameInventoryType;

namespace CrossSort;

public sealed partial class Plugin
{
    private static readonly Inv[] NormalSaddle=[Inv.SaddleBag1,Inv.SaddleBag2];
    private static readonly Inv[] Saddle=[..NormalSaddle,Inv.PremiumSaddleBag1,Inv.PremiumSaddleBag2];
    // A future client may add containers without supplying us with a new
    // permission flag and sorter yet. Do not infer a page from a numeric ID.
    private static readonly bool UnknownSaddlePages=Enum.GetValues<InventoryType>().Any(type=>
        type.ToString().Contains("SaddleBag",StringComparison.OrdinalIgnoreCase) && !Saddle.Contains((Inv)type));
    private string SaddleNotice=>!demo && UnknownSaddlePages?"  检测到未知鸟包容器，仅处理已适配的页。":"";
    private int birdSlotsRead;
    private int birdCapacity;
    private unsafe int CurrentBirdCapacity()
    {
        if(demo)return SaddleLayout.Expanded;
        if(character==0 || player.ContentId!=character || !client.IsLoggedIn)return 0;
        var state=PlayerState.Instance();
        return state==null?0:SaddleLayout.Capacity(state->IsLoaded,state->ContentId,character,state->HasPremiumSaddlebag);
    }
    private void UpdateBirdCapacity()
    {
        int capacity=CurrentBirdCapacity();
        if(capacity==birdCapacity)return;
        birdCapacity=capacity;birdSlotsRead=0;
        // A cached full bag and an expired expansion can have identical occupied
        // counts. Discard the stale mapping, not the user's routing preferences.
        if(stores.TryGetValue("bird",out var current) && !SaddleLayout.Matches(current.Slots.Length,capacity))
            stores.Remove("bird");
        displayOrders.Remove("bird");orderState.Remove("bird");
        if(manual.Key=="bird"){manual.Clear();ClearSuggestion();}
        previewRead=null;dirty=true;noteRefresh=0;
        if(!demo && capacity>0)log.Information($"CrossSort 鸟包容量 {capacity} 格，按角色扩展权限核对。"+SaddleNotice);
    }
    private Stack?[]? ReadSaddle()
    {
        int capacity=CurrentBirdCapacity();
        // ReadContents stops at the expected capacity. A partial 140-slot read
        // never degrades into a publishable 70-slot snapshot.
        var pages=capacity==SaddleLayout.Expanded?Saddle:NormalSaddle;
        birdSlotsRead=0;
        if(capacity>0 && capacity==birdCapacity)
        {
            var slots=Read(pages,capacity);
            birdSlotsRead=slotsRead;
            if(slots!=null && Ordered("bird") && CurrentBirdCapacity()==capacity)return slots;
        }
        displayOrders.Remove("bird");
        return null;
    }
    private string BirdWaiting=>birdCapacity==0?"正在核对角色的鸟包权限。":
        birdSlotsRead==birdCapacity?$"正在核对鸟包 {birdCapacity} 格的显示顺序和库存。":
        $"正在核对鸟包，已读 {birdSlotsRead}/{birdCapacity} 格。"+
        (birdCapacity==SaddleLayout.Expanded && birdSlotsRead>=SaddleLayout.Standard?"正在等待扩展页。":"");
}
