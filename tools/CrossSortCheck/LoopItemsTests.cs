using CrossSort;

internal static class LoopItemsTests
{
    internal static void Run(Action<bool,string> test)
    {
        var clean=new LoopItemSlot(26825,1,34,1,0,0,0,false);
        test(clean.Allowed(26825,false,false,false) && !clean.Allowed(26824,false,false,false) &&
             !clean.Allowed(26825,true,false,false) && !clean.Allowed(26825,false,true,false) &&
             !clean.Allowed(26825,false,false,true),"循环物品仅匹配目标编号，锁定留存、套装与同款已穿装备");
        LoopItemSlot[] invalid=[clean with{Bag=4},clean with{Bag=-1},clean with{Slot=35},clean with{Slot=-1},
                    clean with{Quantity=2},clean with{Modified=true},clean with{Bond=1}];
        test(invalid.All(slot=>!slot.Allowed(clean.Id,false,false,false)),"循环物品拒绝非背包格、越界、堆叠、绑定和改造");
        test(LoopItemsRules.Equipment(1,false,false,false) && LoopItemsRules.Equipment(2,true,true,true) &&
             LoopItemsRules.Equipment(3,true,true,true) && !LoopItemsRules.Equipment(3,false,true,true) &&
             !LoopItemsRules.Equipment(4,true,true,true) && !LoopItemsRules.Equipment(2,true,false,true),
             "普通装备与受限掉落规则分离，禁止特殊蓝装、古武品级及缺少掉落标记的装备");
        var before=new Dictionary<uint,int>{{26825,2},{200,3}};
        var changed=new Dictionary<uint,int>{{26825,1},{200,3},{300,1}};
        test(LoopItemsRules.Delta(before,changed,26825,new(){{300,1}}) &&
             !LoopItemsRules.Delta(before,before,26825,new(){{300,1}}) &&
             !LoopItemsRules.Delta(before,changed,26825,new(){{300,2}}) &&
             !LoopItemsRules.Delta(before,changed,26825,new(){{301,1}}),
             "必须只消耗一件且产物编号和数量完全符合");
        changed[200]=2;
        test(!LoopItemsRules.Delta(before,changed,26825,new(){{300,1}}),"同时发生其他库存变化时停止");
        test(LoopItemsRules.Delta(new(){{38478,1}},new(){{1,1},{2,1}},38478,new(){{1,1},{2,1}}) &&
             !LoopItemsRules.Delta(new(){{38478,1}},new(){{1,1}},38478,new(){{1,1},{2,1}}) &&
             !LoopItemsRules.Delta(new(){{38478,1}},new(),38478,new()),
             "箱子消失与剑盾两件均需核实，禁止仅凭空格变化继续");
        test(LoopItemsRules.BoxSlot("白橡木头部装备箱（品级385）")==3 &&
             LoopItemsRules.BoxSlot("白橡木指环装备箱（品级385）")==12 &&
             LoopItemsRules.BoxLevel("可装备等级：15（装备品级：17）")==17 &&
             LoopItemsRules.BoxLevel("可装备等级：15")==0 &&
             LoopItemsRules.BoxSlot("雇员的宝箱")==0 && LoopItemsRules.BoxSlot("礼物盒")==0,
             "按国服箱名核实部位，排除共享物品动作的非装备箱");
    }
}
