using CrossSort;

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
