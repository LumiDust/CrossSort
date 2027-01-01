namespace CrossSort;

internal static class LoopRequestTests
{
    public static void Run(Action<bool,string> test)
    {
        var id=Guid.NewGuid().ToString("N");
        var access=new LoopAccess();
        LoopRequest? Read(int action)=>LoopRequest.Parse($"{id}|123|{action}",123,access);
        var materia=LoopRequest.Parse($"{id}|123|2",123,null);
        test(materia!=null && materia.Matches(123,null) && !materia.Matches(456,null),
            "explicit materia request needs no saved targets and stops on character change");
        test(Read(2)!=null && Read(3)==null && Read(4)==null && Read(5)==null,
            "coffer, desynth and restock require explicit targets");
        test(LoopRequest.Parse(null,123,access)==null && LoopRequest.Parse($"{Guid.Empty:N}|123|2",123,access)==null &&
            LoopRequest.Parse($"{id}|0|2",0,access)==null && LoopRequest.Parse($"{id}|123|",123,access)==null,
            "missing action, empty request, unknown owner and invalid request id rejected");
        access.CofferId=998;
        access.DesynthId=1234;
        access.Kit=id;
        foreach(var padded in new[]{" "+id,id+" ",id+"\t","\u3000"+id})
            test(Enumerable.Range(2,4).All(a=>LoopRequest.Parse($"{padded}|123|{a}",123,access)==null)
                && CompanyTask.Parse($"{padded}|123|1|0|0|0|1|0|1")==null
                && LoopRequest.ParseInventory($"{padded}|123|5|0|4552:10:8:2",123)==null
                && StorageRequest.Parse($"{padded}|123|2",123)==null,
                "padded request ids cannot bypass replay protection");
        test(LoopRequest.Parse($"{id.ToUpperInvariant()}|123|2",123,access)!=null &&
            CompanyTask.Parse($"{id}|123|1|0|0|0|1|0|1")!=null,"valid N format is case insensitive");
        test(Enumerable.Range(2,4).All(i=>Read(i) is {} task && task.Matches(123,access) && !task.Matches(124,access)),
            "configured targets work only for the same character");
        var coffer=Read(3)!;
        access.CofferId=999;
        test(!coffer.Matches(123,access) && !coffer.Matches(123,null) && coffer.Access.CofferId==998,
            "target change or removal invalidates an in-flight coffer request");
        test(Read(0)==null && Read(1)==null && Read(6)==null &&
            LoopRequest.Parse($"{id}|123|2",12,access)==null &&
            LoopRequest.Parse($"{id}|123|2|999",123,access)==null,"reject company, unknown, different owner and extra arguments");
        test(LoopRequest.Parse($"{id}|123|3|100",123,access)==null &&
            LoopRequest.Parse($"{id}|123|5|{id}",123,access)==null,"no caller target overrides");
        test(LoopRequest.Parse($"{id}|123|3",123,access with {CofferId=1000000})==null &&
            LoopRequest.Parse($"{id}|123|4",123,access with {DesynthId=uint.MaxValue})==null,
            "out-of-range item targets rejected");
        test(access.CanOpen(30) && !access.CanOpen(0) && access.CanDesynth(450,3) && access.CanExtract(1<<12),
            "old target settings keep their job, rarity and equipped materia behavior");
        var before=Read(3)!;
        access.CofferJob=30;
        test(access.CanOpen(30) && !access.CanOpen(19) && !before.Matches(123,access),
            "coffers enforce selected job and reject in-flight edits");
        access.DesynthMinLevel=400;
        access.DesynthMaxLevel=450;
        access.DesynthCommonOnly=true;
        var initial=Read(4)!;
        access.DesynthProtectRecommended=true;
        var saved=System.Text.Json.JsonSerializer.Serialize(new CompanyPermissions{Maintenance=access});
        var restored=System.Text.Json.JsonSerializer.Deserialize<CompanyPermissions>(saved)!.Maintenance;
        var linked=Read(4)!;
        test(!initial.Access.DesynthProtectRecommended && !initial.Matches(123,restored) &&
            linked.Access.DesynthProtectRecommended && linked.Desynth==null && linked.Matches(123,restored) &&
            !linked.Matches(124,restored) && !new CompanyPermissions().Maintenance.DesynthProtectRecommended,
            "duty saves optional recommendation per character and cancels on change without changing legacy scope or quality");
        test(access.CanDesynth(400,1) && access.CanDesynth(450,1) && !access.CanDesynth(399,1) &&
            !access.CanDesynth(451,1) && !access.CanDesynth(440,2) && !access.CanDesynth(440,3),
            "desynth respects inclusive level range and common-only restriction");
        access.DesynthMinLevel=451;
        test(Read(4)==null && Read(3)!=null && Read(5)!=null,"invalid desynth range blocks only desynth");
        access.DesynthMinLevel=400;
        access.MateriaLimit=1;
        test(access.CanExtract(0) && !access.CanExtract(1<<12) && !materia!.Matches(123,access),
            "materia cap counts verified pieces, not equipment slot number");
        access.MateriaLimit=13;
        access.RestockFreeSlots=-1;
        test(Read(2)==null && Read(5)==null && Read(4)!=null,"invalid materia and restock limits rejected");
        access.RestockFreeSlots=0;
        access.CofferLimit=0;
        access.DesynthLimit=100;
        access.Kit=Guid.Empty.ToString("N");
        test(Read(3)==null && Read(4)==null && Read(5)==null,"invalid limits and kit rejected");
        CheckInventory(test,id,access,coffer);
    }

    private static void CheckInventory(Action<bool,string> test,string id,LoopAccess saved,LoopRequest legacy)
    {
        LoopRequest? Read(string body)=>LoopRequest.ParseInventory($"{id}|123|{body}",123);
        const string rules="4|34815|2|400|548|1";
        var target=Read(rules)!;
        test(target is {Action:4,IsInventory:true,RestockKit:null} &&
            target.Access is {DesynthId:34815,DesynthLimit:2,DesynthCommonOnly:true,DesynthProtectRecommended:false} &&
            target.Access.CanDesynth(400,1) && target.Access.CanDesynth(548,1) &&
            !target.Access.CanDesynth(549,1) && !target.Access.CanDesynth(450,2),
            "Inventory desynth keeps caller item, limit, level range and rarity");
        test(target.Matches(123,null) && target.Matches(123,saved) && !target.Matches(124,saved) &&
            target.Accepts(id,LoopChannel.Inventory) && !target.Accepts(id,LoopChannel.Duty) &&
            !target.Accepts(Guid.NewGuid().ToString("N"),LoopChannel.Inventory) &&
            legacy.Accepts(id,LoopChannel.Duty) && !legacy.Accepts(id,LoopChannel.Inventory),
            "Inventory runs independently of legacy settings and requires owner, request and channel");
        test(LoopRequest.ParseInventory(null,123)==null && LoopRequest.ParseInventory($"{Guid.Empty:N}|123|{rules}",123)==null &&
            LoopRequest.ParseInventory($"{id}|123|{rules}",456)==null &&
            LoopRequest.ParseInventory($"{id}|0|{rules}",0)==null &&
            LoopRequest.ParseInventory($"{id}|+123|{rules}",123)==null &&
            LoopRequest.ParseInventory($"{id}|123|{rules}",ulong.MaxValue)==null &&
            LoopRequest.ParseInventory($"{id}|{ulong.MaxValue}|{rules}",ulong.MaxValue)!=null,
            "Inventory rejects empty requests, invalid owners, wrong characters and empty GUIDs");
        string[] badRules=["2","3","4","5","4|34815|1|1|9999","4|19|2|1|548|1","4|1000000|2|1|548|1",
            "4|34815|0|1|548|1","4|34815|100|1|548|1","4|34815|2|0|548|1","4|34815|2|549|548|1",
            "4|34815|2|548|10000|1","4|34815|2|1|548|2",rules+"|",rules+"\0","4|34815|+2|1|548|1"];
        test(badRules.All(x=>Read(x)==null) && Read("4|20|99|1|9999|0")?.Access.DesynthCommonOnly==false,
            "Inventory rejects legacy actions, incomplete or invalid desynth rules and trailing data");
        var restock=Read("5|8|4552:12:8:2,4553:4:0:0")!;
        test(restock is {Action:5,IsInventory:true,RestockKit:{Active:false,Items.Count:2}} &&
            restock.Access.RestockFreeSlots==8 && restock.Access.Kit=="" &&
            restock.RestockKit.Items[4552]==new KitAmount(12,Hq:2,Nq:8) &&
            restock.RestockKit.Items[4553]==new KitAmount(4),
            "Inventory restock preserves reserve and independent NQ/HQ minimums in a temporary list");
        string[] badKits=["5|-1|4552:1:0:0","5|141|4552:1:0:0","5|0|","5|0|4552:1:0:0,",
            "5|0|4552:1:0:0,4552:2:0:0","5|0|4552:1:0:0,19:1:0:0","5|0|1000000:1:0:0","5|0|4552:0:0:0",
            "5|0|4552:1:0:-1","5|0|4552:2:1:2","5|0|4552:1000000:0:0","5|0|4552:1:0","5|0|4552:1:0:0:0",
            "5|0|4552:1:0:0|0","5|0|4552:1:0:0\0","5|0|"+new string('9',4096)];
        test(badKits.All(x=>Read(x)==null) && Read("5|0|20:1:0:0")!=null,
            "Inventory rejects a whole restock list on any invalid entry, duplicate, reserve or extra field");
        var full="5|140|"+string.Join(',',Enumerable.Range(999860,140).Select(x=>$"{x}:999999:444444:555555"));
        test(Read(full)?.RestockKit?.Items.Count==140 && Read(full+",4552:1:0:0")==null,
            "Inventory accepts 140 distinct entries with maximum amounts, never truncates 141");
        test(LoopRequest.Parse($"{id}|123|{rules}",123,saved)==null &&
            LoopRequest.Parse($"{id}|123|5|0|4552:1:0:0",123,saved)==null,
            "Legacy Duty.V2 cannot accept per-request inventory targets");
    }
}
