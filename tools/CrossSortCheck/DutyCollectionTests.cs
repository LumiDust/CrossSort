using CrossSort;
using System.Text.Json;

internal static class DutyCollectionTests
{
    internal static void Run(Action<bool,string> test)
    {
        uint[] drops=[34810,34815,34820,34825];
        var book=new CollectionBook("",91);
        test(!DutyProgress.Count([], _=>true).Complete &&
            !DutyProgress.Count([10,10],_=>true).Complete &&
            !DutyProgress.Count([0,34810],_=>true).Complete &&
            !DutyProgress.Count([34815,34810],_=>true).Complete,
            "Duty progress cannot complete an empty, invalid or duplicate item list");
        book.Record([34810,34810,34555]);
        test(DutyProgress.Count(drops,book.Has)==new DutyProgress(1,4),
            "Duty progress counts each base item once and ignores unrelated drops");
        var probe=new DutyObservation();
        bool? Read(long time,long stamp=1,uint duty=786,uint zone=300,ulong owner=91)=>
            probe.Cached(owner,zone,duty,stamp,time,book);
        bool ReadItems(long time,params uint[] ids)=>probe.Accept(91,300,786,1,time,ids,book);
        test(Read(1000)==null && !ReadItems(1000,34815) && Read(1050)==false && !book.Has(34815),
            "First duty observation is provisional and repeated frames do not reread bags");
        test(Read(1200)==null && !ReadItems(1200,34820) && Read(1400)==null && ReadItems(1400,34820) &&
             Read(1500)==true && book.Has(34820) && !book.Has(34815),
            "Duty observation accepts two matching physical reads, never a transient item");
        test(Read(1500,stamp:1300)==false && Read(2000,stamp:1300)==null &&
             !probe.Accept(91,300,786,1300,2000,[34815],book),
            "An inventory event invalidates even a confirmed observation and waits for settling");
        test(Read(2100,stamp:1300,owner:92)==false && Read(2200,zone:0)==false &&
             !probe.Accept(92,300,786,1300,2200,[34815],book) && !book.Has(34815),
            "Wrong characters and unloaded territories cannot add collection records");
        test(Read(2600)==null && !ReadItems(2600,34815) && Read(2800,duty:787)==null &&
             Read(3000)==null && !ReadItems(3000,34815) && Read(3200,zone:301)==null &&
             Read(3400)==null && !ReadItems(3400,34815),
            "Changing duty or territory requires fresh observations");
        probe.Unavailable();
        test(Read(3600)==null && !ReadItems(3600,34815,34825) && Read(3800)==null &&
             ReadItems(3800,34815,34825) && DutyProgress.Count(drops,book.Has).Complete,
            "An incomplete read breaks confirmation, then backpack and armory observations can finish a duty");
        test(Read(8000)==null && !ReadItems(8000) && Read(8200)==null && ReadItems(8200) &&
             DutyProgress.Count(drops,book.Has).Complete,
            "Removing gear after collecting it does not remove the character's history");
        var other=new CollectionBook("",92);
        test(!DutyProgress.Count(drops,other.Has).Complete && Read(8300,owner:92)==false,
            "Duty collection and cached confirmations do not cross characters");

        var observations=new DutyObservations();
        var first=observations.For(786);
        var second=observations.For(787);
        test(first.Cached(92,300,786,1,1000,other)==null && !first.Accept(92,300,786,1,1000,[34810],other) &&
             second.Cached(92,300,787,1,1100,other)==null && !second.Accept(92,300,787,1,1100,[34815],other) &&
             observations.For(786).Cached(92,300,786,1,1500,other)==null && first.Accept(92,300,786,1,1500,[34810],other) &&
             other.Has(34810) && !other.Has(34815) &&
             observations.For(787).Cached(92,300,787,1,2100,other)==null && second.Accept(92,300,787,1,2100,[34815],other) &&
             other.Has(34815),"Alternating editor and automation queries confirm independently");
        observations.Reset();
        test(observations.For(787).Cached(92,300,787,1,2110,other)==null &&
             !observations.For(786).Accept(92,300,786,1,2200,[34810],other),
            "Session reset discards all pending and confirmed duty probes");

        DutyGear[] gear=[new(34810,"剑",38,"剑术师 骑士",1),new(34815,"项环",59,"治疗",10),
            new(34820,"盾",38,"剑术师 骑士",2),new(34825,"戒指",59,"治疗",12)];
        var target=new DutySelection();
        test(target.Progress(gear,other.Has)==new DutyProgress(2,4),"The default scope covers all equipment");
        target.Group=38;
        test(target.Progress(gear,other.Has)==new DutyProgress(1,2) &&
             target.Includes(34820,38) && !target.Includes(34815,59),
            "A job category includes each separate weapon and shield");
        target.Pick(34810,true);
        target.Pick(34825,true);
        target.Pick(34825,true);
        target.OnlyPicked=true;
        test(target.Progress(gear,other.Has)==new DutyProgress(1,2) &&
             gear.Where(x=>target.Includes(x.Id,x.Group) && !other.Has(x.Id)).Single().Id==34825,
            "Handpicked gear is distinct across job groups and reports the exact missing item");
        var options=new Options{DutySelections={[786]=target}};
        var restored=JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(options))!;
        test(restored.DutySelections[786] is {Group:38,OnlyPicked:true} saved &&
             saved.Picks.SetEquals([34810,34825]) && !restored.DutySelections.ContainsKey(787) &&
             new Options().DutySelections.Count==0,"Duty selections survive per-character settings round trips");
        other.Record([34825]);
        test(target.Progress(gear,other.Has).Complete && !target.Progress(gear[..3],other.Has).Complete &&
             !target.Progress([],other.Has).Complete,"New sightings complete a valid selection, never a partial catalog");
        target.Pick(34810,false);
        target.Pick(34825,false);
        test(!target.OnlyPicked && target.Progress(gear,other.Has)==new DutyProgress(1,2),
            "Removing the last pick restores the prior group rather than a completed empty set");

        var search=new DutySetSearch([
            new(786,"星海深幽寻因星晶镜",2,89,drops),
            new(900,"试炼",4,90,[34810,34816]),
            new(901,"大型任务",5,90,[11111])],
            id=>id==34815?"亚伊太利斯御敌项环":$"装备{id}");
        var one=search.Find("xyxjj",0,0,book.Has)!;
        test(one is [{Duty.Id:786,Progress.Complete:true,Matches:null}],
            "Pinyin initials of a duty select its full set");
        one=search.Find("yudixianghuan",0,0,book.Has)!;
        test(one is [{Duty.Id:786,Progress.Total:4}] && one[0].Visible(34815,2,true) &&
            !one[0].Visible(34815,1,true) && !one[0].Visible(34810,0,true),
            "Filtering gear by pinyin narrows visible rows but not the completion count");
        test(search.Find("御敌项环",0,4,book.Has) is {Length:0} &&
             search.Find("",3,0,book.Has) is [{Duty.Id:900}] &&
             search.Find("",1,0,book.Has) is {Length:2} &&
             search.Find("",2,0,book.Has) is [{Duty.Id:786}] &&
             search.Find("",0,5,book.Has) is [{Duty.Id:901}],
            "Duty type, progress and item search filters use the same character history");
    }
}
