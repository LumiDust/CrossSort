using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Category=FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentSalvage.SalvageItemCategory;

namespace CrossSort;

internal enum DesynthQuality { Ready,Wait,Change,Stop }

// Inventory.V2 的分解选项只保留到本次任务结束。零掩码只能用于指定背包装备。
internal sealed record DesynthOptions(int Mask,bool SkillUp,int SkillUpLimit,bool GuaranteeNq,
    bool ProtectGearsets,bool ProtectGearsetter,bool ProtectRecommended)
{
    internal bool Includes(Category category)=>(int)category is >=0 and <8 &&
        (Mask==0 ? category==Category.InventoryEquipment : (Mask & (1<<(int)category))!=0);

    internal Category? Next(int current)
    {
        for(int i=current+1;i<8;i++)
            if(Includes((Category)i))return (Category)i;
        return null;
    }

    internal bool AllowsSkill(float level,uint itemLevel,uint cap)=>float.IsFinite(level) && level>0 &&
        (!SkillUp || level<cap && level<itemLevel+SkillUpLimit);

    // Gearsetter 可为左右戒指返回同一来源槽，因此同款的另一枚也不能分解。
    internal static bool ProtectCopies(RaptureGearsetModule.GearsetItemIndex part,InventoryType? source)=>
        source==null || part is RaptureGearsetModule.GearsetItemIndex.RingLeft or RaptureGearsetModule.GearsetItemIndex.RingRight;

    internal DesynthQuality Quality(bool visible,bool enabled,bool cached,bool actual,bool sent)
    {
        if(!visible)return GuaranteeNq || sent?DesynthQuality.Stop:DesynthQuality.Ready;
        if(cached!=actual)return DesynthQuality.Wait;
        if(actual==GuaranteeNq)return DesynthQuality.Ready;
        return sent || !enabled?DesynthQuality.Stop:DesynthQuality.Change;
    }

    // 必须同时匹配当前分解列表和物理仓库，禁止职业石、腰带或装备中的主副手。
    internal bool AllowsSource(Category category,InventoryType page,int slot)=>slot>=0 && Includes(category) &&
        category switch
        {
            Category.InventoryEquipment or Category.InventoryHousing=>page is >=InventoryType.Inventory1 and <=InventoryType.Inventory4 && slot<35,
            Category.ArmouryMainOff=>page is InventoryType.ArmoryMainHand or InventoryType.ArmoryOffHand,
            Category.ArmouryHeadBodyHands=>page is InventoryType.ArmoryHead or InventoryType.ArmoryBody or InventoryType.ArmoryHands,
            Category.ArmouryLegsFeet=>page is InventoryType.ArmoryLegs or InventoryType.ArmoryFeets,
            Category.ArmouryNeckEars=>page is InventoryType.ArmoryNeck or InventoryType.ArmoryEar,
            Category.ArmouryWristsRings=>page is InventoryType.ArmoryWrist or InventoryType.ArmoryRings,
            Category.Equipped=>page==InventoryType.EquippedItems && slot is 2 or 3 or 4 or >=6 and <=12,
            _=>false
        };

    internal bool AllowsItem(uint target,LoopItemSlot candidate,bool registered,bool recommended)=>
        (Mask==0?target==candidate.Id:target==0) && candidate.Id is >19 and <1000000 and not 10146 &&
        candidate is {Quantity:1,Modified:false,Bond:0} &&
        !(ProtectGearsets && registered) && !(ProtectGearsetter && recommended);
}
