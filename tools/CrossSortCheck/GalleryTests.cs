using CrossSort;

internal static class GalleryTests
{
    internal static void Profile(Action<bool,string> test,string directory,ulong owner,List<Store> stores)
    {
        var cabinet=new CabinetCache(directory,owner);
        var dresser=new DresserCache(directory,owner);
        var history=new CollectionBook(directory,owner);
        cabinet.Load();dresser.Load();history.Load();
        var stock=new StockIndex(stores,_=>true);
        int before=stock.ById.Count;
        var gallery=new CollectionIndex(stock,false,[],dresser.Snapshot,false,cabinet.Stored,false,history);
        test(cabinet.Stored.All(id=>gallery.Find(id).Any(p=>p.Source==ExhibitSource.Cabinet && p.Cached)) &&
            stock.ById.Count==before && gallery.Ids.All(i=>gallery.Find(i).Count(x=>x.Storage!=null)==stock.Find(i).Count()),
            $"Gallery local profile {cabinet.Count} cabinet entries, {before} ordinary items, separate read-only locations");
    }

    internal static void Run(Action<bool,string> test)
    {
        string directory=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
        try
        {
            var book=new CollectionBook(directory,100);
            var seen=new EquipmentSightings();
            seen.Observe([(101,"头部 1")],book);
            test(!book.Has(101) && !seen.Ready && seen.Items.Count==0,
                "Gallery equipment never publishes or archives a single transient read");
            seen.Observe([(102,"头部 1")],book);
            seen.Observe([(102,"头部 2")],book);
            test(!book.Has(101) && !book.Has(102) && !seen.Ready,
                "Gallery equipment waits for both the id and the physical location to agree");
            seen.Observe(null,book);
            seen.Observe([(102,"头部 2")],book);
            test(!book.Has(102),"Gallery equipment reset breaks the consecutive read sequence");
            seen.Observe([(102,"头部 2")],book);
            test(!book.Has(101) && book.Has(102) && seen.Ready && seen.Items.Single()==(102u,"头部 2"),
                "Gallery equipment publishes two consecutive complete reads");
            seen.Observe([(103,"耳饰 1")],book);
            test(!seen.Ready && !book.Has(103) && book.Has(102) && seen.Items.Count==0,
                "Gallery equipment invalidates stale locations without losing verified history");
            book.Record([0,25,36,25,1_000_025]);
            test(book.Dirty && book.Has(25) && !book.Has(0) && !book.Has(1_000_025),"Gallery only records valid positive base ids");
            book.Save();book.Record([25]);
            test(!book.Dirty,"Gallery repeated sightings do not rewrite history");
            var past=new CollectionBook(directory,100);
            past.Load();
            var other=new CollectionBook(directory,101);
            other.Load();
            test(past.Has(25) && !other.Has(25),"Gallery separates characters");
            File.Copy(Path.Combine(directory,"collections","100.json"),Path.Combine(directory,"collections","101.json"));
            bool refused=false;
            try{other.Load();}catch(InvalidDataException){refused=true;}
            test(refused && !other.Has(25),"Gallery rejects wrong owner without importing items");
            var demo=new CollectionBook(directory,0);demo.Record([25]);demo.Save();
            test(!demo.Has(25) && !File.Exists(Path.Combine(directory,"collections","0.json")),"Gallery demo never writes history");

            var now=DateTime.UtcNow;
            var stock=new StockIndex([
                new Store("bag","背包",[null,new(26,true,1,1,0)],now),
                new Store("a","雇员",[new(27,false,1,1,0)],now){Cached=true}
            ],k=>k=="bag");
            var dresser=new DresserSnapshot(now,[new(4,26),new(8,28,700),new(8,29,700)]);
            var index=new CollectionIndex(stock,false,[(30,"角色穿戴"),(31,"兵装库")],dresser,false,[32,29],true,past);
            test(index.Ids.Count()==7 && index.State(25)==ExhibitState.History &&
                index.State(27)==ExhibitState.Cached && index.State(28)==ExhibitState.Cached &&
                index.State(29)==ExhibitState.Located && index.State(30)==ExhibitState.Located &&
                index.State(42)==ExhibitState.Unknown,"Gallery distinguishes past, cached, current and unknown");
            test(index.Find(26)[0].Storage is {Slot:1,Item.Hq:true} && index.Find(27)[0].Storage is {Included:false} &&
                index.Find(28) is [{Slot:8,Outfit:700}] && index.Find(31)[0].Label=="兵装库",
                "Gallery preserves physical location and excluded storage");
            test(index.Multiple(26) && index.Multiple(29) && !index.Multiple(28) && !index.Multiple(25) &&
                dresser.UsedSlots==2,"Gallery shared outfit slots are not duplicates");
            test(stock.ById.Count==2 && stock.Stock(26)==1 && stock.Stock(27)==0 &&
                Enumerable.Range(28,5).All(i=>stock.Stock((uint)i)==0),
                "Gallery collections never inflate available inventory or pickup quantities");
            var closed=new CollectionIndex(stock,true,[],null,false,[32],false,past);
            test(closed.State(26)==ExhibitState.Cached && closed.State(32)==ExhibitState.Cached &&
                closed.State(28)==ExhibitState.Unknown && closed.State(31)==ExhibitState.Unknown,
                "Gallery discards withdrawn places and downgrades stale sources");
            test(!CollectionIndex.Matches(index.State(25),false) && CollectionIndex.Matches(index.State(25),true) &&
                CollectionIndex.Matches(index.State(27),false) && !CollectionIndex.Matches(index.State(42),true),
                "Gallery history does not create a current location");

            var tracks=WeaponTrack.Group([
                new(1,"战斗肝武","古武","骑士","初始",false,1),new(2,"战斗肝武","古武","骑士","最终",false,2),
                new(3,"战斗肝武","古武","骑士","最终",false,2),new(4,"战斗肝武","古武","骑士","最终",true,2),
                new(5,"战斗肝武","古武","骑士","待核对",false,0),new(6,"战斗肝武","魂武","骑士","初始",false,1),
                new(7,"战斗肝武","古武","武僧","待核对",false,0)]);
            var paladin=tracks[0];
            test(tracks.Length==3 && paladin.Final.Length==2 && !paladin.Complete(id=>id==2) &&
                !paladin.Complete(id=>id==3 || id==4) && paladin.Complete(id=>id==2 || id==3),
                "Gallery requires both sword and shield without counting replicas");
            test(!tracks[2].Complete(_=>true) && !paladin.Complete(id=>id is 1 or 4 or 5) &&
                paladin.Featured(id=>id is 1 or 4).Id==1 && paladin.Featured(id=>id==4).Replica,
                "Gallery unknown stages and copies do not advance an original");

            var weaponIndex=new CollectionIndex(stock,false,[(2,"穿戴中")],null,false,[],false,past);
            WeaponPage Page(string term="",int filter=0,bool history=true)=>
                new WeaponPage(weaponIndex,new("战斗肝武","",term,filter,history)).Build(tracks,
                    i=>i switch{1=>"初始剑",2=>"最终剑",3=>"最终盾",4=>"最终剑（复制品）",_=>"初始"},i=>i==1);
            test(Page().Groups.Length==2 && Page().Selection(0).Id==2 &&
                Page("4").Selection(0).Id==4 && Page("最终盾").Selection(0).Id==3 &&
                Page("骑士").Selection(4).Id==4 && Page("不存在").Selection(0).Track==null,
                "Gallery stage search picks exact variant and supports changing selection within a job");
            test(Page(filter:5).Selection(0).Id==1 && Page(filter:1).Groups.Length==1 &&
                Page(filter:3).Groups.Length==0 && Page().Groups[0].Complete==0,
                "Gallery equipment protection filter targets the item, not a higher unprotected stage");
            past.Record([3,4]);
            test(Page().Groups[0].Complete==1 && Page(history:false).Groups[0].Complete==0 &&
                Page(filter:2).Selection(0).Id!=2 && Page(filter:2,history:false).Selection(0).Id==2,
                "Gallery a historical shield can complete only the record view, never recent positions");
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
