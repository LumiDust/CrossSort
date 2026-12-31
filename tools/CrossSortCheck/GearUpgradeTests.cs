using CrossSort;
using Lumina.Excel.Sheets;
using Page=FFXIVClientStructs.FFXIV.Client.Game.InventoryType;

internal static class GearUpgradeTests
{
    internal static void Run(Action<bool,string> test)
    {
        test(GearUpgradePlan.Accepts("18446744073709551615|43",ulong.MaxValue,43) &&
             !GearUpgradePlan.Accepts("123|27",123,28) && !GearUpgradePlan.Accepts("123|27",125,27) &&
             new string?[]{null,"","0|27","123|0","123|27|","123|+27"," 123|27","123|27.0","123|256",
                 "123\0|27","123|27\0","123|0027","000000000000000000123|27"}
                 .All(s=>!GearUpgradePlan.Accepts(s,123,27)),
             "Gear.V1 validates invariant decimal job and character before reading gear");

        var plan=new GearUpgradePlan();
        plan.Wear(9,1_034_815,10,548);
        plan.Consider(Page.Inventory1,0,11,10,548,false,true);
        plan.Consider(Page.Inventory2,1,12,10,547,false,true);
        test(plan.Next==null && plan.ProtectedIds.Count==0,"Gear.V1 skips sidegrades and downgrades");
        plan.Consider(Page.Inventory3,2,13,10,560,false,true);
        plan.Consider(Page.ArmoryNeck,3,14,10,570,false,true);
        plan.Consider(Page.Inventory4,4,1_000_014,10,570,false,true);
        plan.Consider(Page.ArmoryNeck,5,15,10,580,false,false);
        test(plan.Next?.Encode()=="3|4|9|1000014|1034815|548|570" &&
             plan.ProtectedIds.SetEquals([13,14,15]) && plan.Equipped[9]==1_034_815,
             "Gear.V1 returns one best usable source with HQ IDs, protects all base IDs, leaves snapshot intact");

        var rings=new GearUpgradePlan();
        rings.Wear(11,1_000_021,12,600);
        rings.Wear(12,22,12,500);
        rings.Consider(Page.ArmoryRings,0,21,12,600,true,true);
        test(rings.Next==null,"Gear.V1 checks unique ring against opposite hand by base ID");
        rings.Consider(Page.ArmoryRings,1,21,12,600,false,true);
        test(rings.Next is {Target:12,PreviousId:22,OldLevel:500,NewLevel:600},
            "Gear.V1 permits two non-unique copies and upgrades the lower ring");
        var empty=new GearUpgradePlan();
        empty.Wear(12,23,12,600);
        empty.Consider(Page.Inventory1,0,24,12,550,true,true);
        test(empty.Next?.Encode()=="0|0|11|24|0|0|550","Gear.V1 includes page zero and empty right ring");

        var two=new GearUpgradePlan();
        two.Wear(0,31,13,500);
        two.Consider(Page.ArmoryOffHand,1,32,2,600,false,true);
        two.Consider(Page.ArmoryMainHand,2,33,1,600,false,true);
        test(two.Next==null,"Gear.V1 never puts an offhand under a two-handed weapon or drops half its weight");
        two.Consider(Page.Inventory2,3,34,13,550,false,true);
        test(two.Next is {Target:0,Slot:3,PreviousId:31},"Gear.V1 maps two-handed upgrades to main hand");
        var shield=new GearUpgradePlan();
        shield.Wear(0,41,1,500);
        shield.Wear(1,42,2,520);
        shield.Consider(Page.Inventory1,4,43,13,560,false,true);
        shield.Consider(Page.Inventory1,5,44,17,580,false,true);
        shield.Consider(Page.Inventory1,6,45,6,580,false,true);
        shield.Consider(Page.Inventory1,7,46,15,590,false,true);
        test(shield.Next==null && shield.ProtectedIds.SetEquals([43,46]),
            "Gear.V1 excludes belt, job stone and uncertain replacements that would evict other slots");
        shield.Consider(Page.ArmoryOffHand,0,47,2,550,false,true);
        test(shield.Next is {Target:1,PreviousId:42} && GearUpgradePlan.MatchesPage(Page.ArmoryOffHand,2) &&
             !GearUpgradePlan.MatchesPage(Page.ArmoryMainHand,2) && GearUpgradePlan.MatchesPage(Page.ArmoryRings,12) &&
             !GearUpgradePlan.MatchesPage(Page.EquippedItems,12),"Gear.V1 checks armoury page and shield mapping");
    }

    internal static void Rows(Action<bool,string> test,Lumina.Excel.ExcelSheet<Item> items)
    {
        var earring=items.GetRow(41081);
        var neck=items.GetRow(34815);
        test(GearUpgradePlan.Level(earring,400)==400 && GearUpgradePlan.Level(earring,660)==560 &&
             GearUpgradePlan.Level(neck,400)==548,"CN Gear.V1 caps Azeyma's Earrings only, ordinary gear stays fixed");
        var sword=items.First(i=>i.EquipSlotCategory.RowId==1 && i.ClassJobUse.RowId==1 && !i.Name.IsEmpty);
        test(!GearUpgradePlan.Eligible(neck,19,1,88) && GearUpgradePlan.Eligible(neck,19,1,89) &&
             GearUpgradePlan.Eligible(sword,19,1,100) && !GearUpgradePlan.Eligible(sword,21,3,100),
             "CN Gear.V1 rejects underlevel gear and weapons from another class before native wearability check");
    }
}
