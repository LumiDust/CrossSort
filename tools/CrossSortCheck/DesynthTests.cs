using CrossSort;
using FFXIVClientStructs.FFXIV.Client.Game;
using Part=FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule.GearsetItemIndex;
using Category=FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentSalvage.SalvageItemCategory;

internal static class DesynthTests
{
    internal static void Run(Action<bool,string> test)
    {
        string id=Guid.NewGuid().ToString("N");
        string Raw(string body)=>$"{id}|123|{body}";
        LoopRequest? Read(string body)=>LoopRequest.ParseInventory(Raw(body),123,true);
        const string gear="4|34815|2|400|548|0|0|1|50|1|1|1|1";
        const string all="4|0|0|1|9999|0|255|0|50|0|1|0|0";
        var fixedItem=Read(gear)!;
        var classified=Read(all)!;
        test(fixedItem is {Action:4,Access:{DesynthId:34815,DesynthLimit:2,DesynthMinLevel:400,DesynthMaxLevel:548},
            Desynth:{Mask:0,SkillUp:true,SkillUpLimit:50,GuaranteeNq:true,ProtectGearsets:true,ProtectGearsetter:true,ProtectRecommended:true}} &&
            classified is {Action:4,Access:{DesynthId:0,DesynthLimit:0},Desynth:{Mask:255,ProtectRecommended:false}},
            "Inventory.V2 desynth preserves fixed rules and explicit category-all request");
        test(fixedItem.Accepts(id,LoopChannel.Desynth) && !fixedItem.Accepts(id,LoopChannel.Inventory) &&
            !fixedItem.Accepts(id,LoopChannel.Duty) && fixedItem.Matches(123,null) && !fixedItem.Matches(124,null) &&
            !LoopRequest.ParseInventory(Raw("4|34815|2|400|548|0"),123)!.Accepts(id,LoopChannel.Desynth) &&
            LoopRequest.ParseInventory(Raw(gear),123)==null && LoopRequest.Parse(Raw(gear),123,null)==null,
            "desynth protocol disallows legacy crossover in both directions, requires original owner");
        string[] invalid=["4","5|0|4552:1:0:0","4|34815|2|400|548|0",gear+"|1",gear[..^2],
            gear.Replace("34815","0"),gear.Replace("34815","19"),gear.Replace("34815","1000000"),
            gear.Replace("|2|","|0|"),gear.Replace("|2|","|100|"),gear.Replace("400","549"),
            gear.Replace("|50|","|51|"),gear.Replace("|50|","|-1|"),gear.Replace("|50|","|+1|"),
            gear[..^5]+"0|1|0",gear[..^1]+"2",gear.Replace("|0|0|1|50","|0|1|1|50"),
            all.Replace("255","0"),all.Replace("255","256"),all.Replace("255","-1"),all.Replace("255","257"),
            all.Replace("4|0|0|","4|0|100|"),all.Replace("4|0|0|","4|34815|0|")];
        test(invalid.All(x=>Read(x)==null) && Read("4|0|99|1|9999|1|128|1|0|1|0|0|1")?.Desynth is
            {ProtectRecommended:true,ProtectGearsets:false,ProtectGearsetter:false},
            "desynth rejects empty or mixed scopes, fixed unlimited, invalid ranges, mask, flags and Gearsetter dependency");
        var target=fixedItem.Desynth!;
        test(target.Next(-1)==Category.InventoryEquipment && target.Next(0)==null &&
            !target.AllowsSource(Category.InventoryEquipment,InventoryType.ArmoryMainHand,1) &&
            !target.AllowsSource(Category.InventoryHousing,InventoryType.Inventory1,1) &&
            !target.AllowsSource(Category.InventoryEquipment,InventoryType.Inventory1,35),
            "fixed desynth never leaves the physical main bag equipment list");
        var categories=Enum.GetValues<Category>();
        InventoryType[][] pages=[
            [InventoryType.Inventory1,InventoryType.Inventory2,InventoryType.Inventory3,InventoryType.Inventory4],
            [InventoryType.Inventory1,InventoryType.Inventory2,InventoryType.Inventory3,InventoryType.Inventory4],
            [InventoryType.ArmoryMainHand,InventoryType.ArmoryOffHand],
            [InventoryType.ArmoryHead,InventoryType.ArmoryBody,InventoryType.ArmoryHands],
            [InventoryType.ArmoryLegs,InventoryType.ArmoryFeets],
            [InventoryType.ArmoryEar,InventoryType.ArmoryNeck],
            [InventoryType.ArmoryWrist,InventoryType.ArmoryRings],
            [InventoryType.EquippedItems]];
        test(categories.Length==8 && Enumerable.Range(1,255).All(mask=>
        {
            var options=Read($"4|0|1|1|9999|0|{mask}|1|50|0|1|0|0")!.Desynth!;
            var selected=categories.Where(x=>(mask & (1<<(int)x))!=0).ToArray();
            int previous=-1;
            foreach(var c in selected)
            {
                if(options.Next(previous)!=c)return false;
                previous=(int)c;
            }
            return options.Next(previous)==null && categories.All(c=>Enum.GetValues<InventoryType>().All(page=>
                options.AllowsSource(c,page,4)==(selected.Contains(c) && pages[(int)c].Contains(page))));
        }),"all 255 masks restrict each game list to its exact physical pages, scanned in ascending order");
        var every=classified.Desynth!;
        test(Enumerable.Range(0,16).All(slot=>every.AllowsSource(Category.Equipped,InventoryType.EquippedItems,slot)
            ==new[]{2,3,4,6,7,8,9,10,11,12}.Contains(slot)),
            "equipped items exclude main/off hands, belts, soul crystals and invalid slots");
        test(target.AllowsSkill(597.99f,548,780) && !target.AllowsSkill(598,548,780) &&
            !target.AllowsSkill(780,780,780) && !(target with {SkillUpLimit=0}).AllowsSkill(548,548,780) &&
            every.AllowsSkill(780,548,780) && !every.AllowsSkill(0,548,780) && !every.AllowsSkill(float.NaN,548,780),
            "desynth requires a trained job and uses strict skill margin and expansion cap");
        var physical=new LoopItemSlot(34815,1,1,1,99,0,3,false);
        test(DesynthOptions.ProtectCopies(Part.RingLeft,InventoryType.ArmoryRings) &&
            DesynthOptions.ProtectCopies(Part.RingRight,InventoryType.Inventory1) &&
            DesynthOptions.ProtectCopies(Part.Head,null) && !DesynthOptions.ProtectCopies(Part.Head,InventoryType.Inventory2),
            "Gearsetter protects both identical rings even when the two recommendations share a single source slot");
        test(target.AllowsItem(34815,physical,false,false) && !target.AllowsItem(34814,physical,false,false) &&
            !target.AllowsItem(34815,physical,true,false) && !target.AllowsItem(34815,physical,false,true) &&
            !every.AllowsItem(0,physical with{Modified=true},false,false) &&
            !every.AllowsItem(0,physical with{Quantity=2},false,false) &&
            !every.AllowsItem(0,physical with{Bond=1},false,false) &&
            !every.AllowsItem(0,physical with{Id=10146},false,false) &&
            (every with {ProtectGearsets=false}).AllowsItem(0,physical,true,false),
            "fixed and category desynth protect modified, stacked, bonded, registered and recommended items");
        test(target.Quality(false,false,false,false,false)==DesynthQuality.Stop &&
            target.Quality(true,true,false,false,false)==DesynthQuality.Change &&
            target.Quality(true,true,false,true,true)==DesynthQuality.Wait &&
            target.Quality(true,true,true,true,true)==DesynthQuality.Ready &&
            target.Quality(true,true,false,false,true)==DesynthQuality.Stop &&
            every.Quality(true,true,true,true,false)==DesynthQuality.Change &&
            every.Quality(true,true,false,false,true)==DesynthQuality.Ready,
            "desynth changes NQ results both ways and verifies cache plus checkbox before confirmation");
        CheckRecommendations(test);
    }

    private static void CheckRecommendations(Action<bool,string> test)
    {
        var snapshot=new DesynthRecommendation();
        var worn=new uint[DesynthRecommendation.Slots];
        test(!snapshot.Begin(worn,100) && snapshot.Protects(34815),
            "recommendation blocks all targets when main hand or results are unavailable");
        worn[0]=1601;
        worn[3]=2958;
        uint[] upgrade=[..worn];
        upgrade[11]=1004299;
        upgrade[12]=4299;
        test(snapshot.Begin(worn,100) && !snapshot.Begin(worn,100) && !snapshot.Ready &&
            !snapshot.Verify(19,19,worn,upgrade,100,null) &&
            !snapshot.Verify(19,19,worn,upgrade,100,new HashSet<uint>{0,34420}) &&
            !snapshot.Verify(19,19,worn,upgrade,100,new HashSet<uint>{1034821}) && snapshot.Protects(34815),
            "missing bag or armory scan and bad upgrade ids block every target");
        HashSet<uint> candidates=[34420,34821];
        test(snapshot.Verify(19,19,worn,upgrade,100,candidates) && snapshot.Protects(4299) && snapshot.Protects(1004299) &&
            snapshot.Protects(2958) && !snapshot.Protects(34815),
            "game recommendation waits once and protects both ring copies and all HQ variants by base id");
        candidates.Clear();
        test(snapshot.Verify(19,19,worn,upgrade,100,null) && snapshot.Protects(34420) && snapshot.Protects(1034821) &&
            !snapshot.Protects(34815),"bag and armory upgrades stay protected together with the native recommendation");
        uint[] changed=[..worn];changed[3]=2959;
        uint[] missing=[..upgrade];missing[0]=0;
        test(!snapshot.Verify(19,20,worn,upgrade,100,null) && !snapshot.Verify(19,19,worn,upgrade,101,null) &&
            !snapshot.Verify(19,19,changed,upgrade,100,null) && !snapshot.Verify(19,19,worn,missing,100,null) &&
            !snapshot.Verify(19,19,worn,worn,100,null) && !snapshot.Verify(19,19,worn,upgrade[..10],100,null),
            "game recommendation rejects changed job, gear, inventory, incomplete slots and changed results");
        snapshot.Reset();
        test(!snapshot.Begin(changed,100,true) && !snapshot.Begin(worn,101,true) &&
            snapshot.Begin(worn,100,true) && snapshot.Verify(19,19,worn,upgrade,100,new HashSet<uint>{34815}) &&
            snapshot.Protects(34815),"confirmation rejects stale selection and rechecks newly recommended upgrades");
        snapshot.Reset();
        test(snapshot.Protects(34815) && snapshot.Begin(worn,101) &&
            snapshot.Verify(19,19,worn,worn,101,new HashSet<uint>{34815}) && !snapshot.Protects(4299) &&
            !snapshot.Protects(34420) && snapshot.Protects(34815),
            "game recommendation is recomputed before confirmation and each new selection");
    }
}
