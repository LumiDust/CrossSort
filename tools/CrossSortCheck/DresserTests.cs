using System.Text.Json.Nodes;
using CrossSort;

internal static class DresserTests
{
    internal static void Run(Action<bool,string> test)
    {
        uint[] box=new uint[DresserCache.Capacity];
        box[1]=1_012_345;box[456]=45555;box[^1]=12345;
        static uint[]? Outfit(uint id)=>id==45555?[0,0,210,211,212,0,0,0,0,0,0]:null;
        static bool Unlocked(uint slot,int part)=>slot==456 && part is 2 or 4;
        var read=DresserCache.Capture(box,3,Outfit,Unlocked)!;
        var changed=DresserCache.Capture(box,3,Outfit,(_,p)=>p is 3 or 4)!;
        test(read.SequenceEqual([new(1,12345,Hq:true),new(456,210,45555),new(456,212,45555),new(799,12345,Hq:false)]),
            "Dresser normalizes HQ and expands only unlocked outfit pieces, preserving duplicate copies");
        uint[] plates=new uint[20*12];
        byte[] dye0=new byte[800],dye1=new byte[800];
        DresserSlot[] Scan()=>DresserCache.Capture(box,3,Outfit,Unlocked,dye0,dye1,DresserCache.PlateIds(plates))!;
        var clean=Scan();
        test(clean[0].Restorable && clean[^1].Restorable && !clean[1].Restorable && !clean[2].Restorable &&
             !(clean[1] with{Stain0=0,Stain1=0,Referenced=false,Hq=false}).Restorable,
            "Dresser only allows verified standalone items, never partial or complete outfit members");
        test(!(clean[0] with{Hq=null}).Restorable && !(clean[0] with{Stain0=null}).Restorable &&
             !(clean[0] with{Stain1=null}).Restorable && !(clean[0] with{Referenced=null}).Restorable &&
             !(clean[0] with{Slot=800}).Restorable && !(clean[0] with{Id=0}).Restorable,
            "Dresser restore refuses missing quality, either dye channel, plate state, slot or item id");
        dye0[1]=33;dye1[799]=21;
        var dyed=Scan();
        test(dyed[0].Stain0==33 && dyed[^1].Stain1==21 && !dyed[0].Restorable && !dyed[^1].Restorable,
            "Dresser protects independent first and second dye channels");
        dye0[1]=dye1[799]=0;
        plates[^1]=1_012_345;
        var linked=Scan();
        test(linked[0].Referenced==true && linked[^1].Referenced==true && !linked[0].Restorable &&
             !linked[^1].Restorable,"Dresser protects all copies referenced by the last plate, regardless of quality");
        plates[^1]=uint.MaxValue;
        test(Scan() is {Length:4} unknown && unknown[0].Referenced==null && !unknown[0].Restorable &&
             DresserCache.PlateIds(plates.AsSpan(0,239))==null && DresserCache.Capture(box,3,Outfit,Unlocked,
                 dye0,dye1.AsSpan(0,799),new HashSet<uint>()) is {Length:4} partial && !partial[0].Restorable,
            "Dresser shows the entire collection despite unreadable plates or partial dye data");
        test(DresserCache.Capture(box,3,Outfit,(_,_)=>false)==null &&
             DresserCache.Capture(box,4,Outfit,Unlocked)==null && DresserCache.Capture(box,2,Outfit,Unlocked)==null &&
             DresserCache.Capture(box.AsSpan(0,799),3,Outfit,Unlocked)==null,
            "Dresser rejects incomplete sets, mismatched used counts and short buffers");
        box[1]=uint.MaxValue;
        test(DresserCache.Capture(box,3,Outfit,Unlocked)==null,"Dresser rejects unidentified raw item ids");
        Array.Fill(box,45555u);
        var full=DresserCache.Capture(box,800,Outfit,(_,_)=>true)!;
        test(new DresserSnapshot(DateTime.UtcNow,full) is {UsedSlots:800,Items.Count:2400},
            "Dresser full physical capacity does not cap the number of pieces");
        Array.Clear(box);
        var empty=DresserCache.Capture(box,0,Outfit,Unlocked)!;
        string root=Path.Combine(Path.GetTempPath(),"CrossSort-dresser-"+Guid.NewGuid());
        string file=Path.Combine(root,"dresser","123.json");
        try
        {
            var cache=new DresserCache(root,123);
            cache.Load();
            test(cache.Snapshot==null && !cache.Observe(read,0) && !cache.Observe(read,30) &&
                 !cache.Observe(null,150) && !cache.Observe(read,300) && !File.Exists(file),
                "Dresser never publishes one read across interrupted loads");
            test(cache.Observe(read,450) && cache.Live && cache.Snapshot is {UsedSlots:3,Items.Count:4} &&
                 cache.Snapshot.Seen.Kind==DateTimeKind.Utc,"Dresser persists a matched complete pair");
            var good=cache.Snapshot;
            test(cache.Observe(read,1000) && cache.Snapshot==good &&
                 !cache.Observe(empty,1200) && !cache.Live && !cache.Observe(empty,1400) &&
                 !cache.Observe(null,1500) && cache.Snapshot==good,
                "Dresser keeps the previous snapshot during empty transitions and idle polls");
            var other=new DresserCache(root,124);
            other.Load();
            test(other.Snapshot==null && !new DresserCache(root,0).Observe(read,0),
                "Dresser cache is character specific");
            var saved=JsonNode.Parse(File.ReadAllBytes(file))!;
            var old=DateTime.UtcNow.AddDays(-120);
            saved["Seen"]=old;
            File.WriteAllText(file,saved.ToJsonString());
            cache.Load();
            test(!cache.Live && cache.Snapshot?.Seen==old && cache.Snapshot.Items.SequenceEqual(read) &&
                 !cache.Observe(read,1600),"Dresser reloads older data as cached and requires another stable pair");
            test(!cache.Observe(changed,1750) && cache.Snapshot?.Seen==old && cache.Observe(changed,1900) &&
                 cache.Snapshot!.Items.SequenceEqual(changed),
                "Dresser detects changed outfit membership even with identical slot ids and counts");
            void Invalid(Action<JsonNode> edit,string reason)
            {
                var bad=saved.DeepClone();edit(bad);
                File.WriteAllText(file,bad.ToJsonString());
                bool rejected=false;
                try{cache.Load();}catch(InvalidDataException){rejected=true;}
                test(rejected && !cache.Live && cache.Snapshot==null,"Dresser rejects "+reason);
            }
            Invalid(s=>s["Owner"]=124,"foreign owners");
            Invalid(s=>s["Seen"]=DateTime.UtcNow.AddDays(1),"future timestamps");
            Invalid(s=>s["UsedSlots"]=2,"inconsistent slot counts");
            Invalid(s=>s["Items"]![0]!["Slot"]=800,"out-of-range slots");
            Invalid(s=>s["Items"]![2]!["Id"]=210,"duplicate outfit members");
            Invalid(s=>s["Items"]![1]!["OutfitId"]=0,"overlapping standalone items");
            saved["Version"]=1;
            foreach(var item in saved["Items"]!.AsArray())
                foreach(string field in new[]{"Stain0","Stain1","Referenced","Hq"})item!.AsObject().Remove(field);
            File.WriteAllText(file,saved.ToJsonString());
            cache.Load();
            test(cache.Legacy && cache.Snapshot is {Items.Count:4} legacy && legacy.Items.All(x=>!x.Restorable) &&
                 !cache.CanRestore(clean[0],clean),"Dresser old archives remain visible but cannot authorize retrieval");
            test(!cache.Observe(empty,2000) && !cache.Observe(empty,2600) && cache.Observe(empty,2800),
                "Dresser accepts a genuinely empty loaded box after an extended stable read");
            cache.Load();
            test(!cache.Live && cache.Snapshot is {Items.Count:0,UsedSlots:0},
                "Dresser differentiates a confirmed empty cache from missing data");
            test(!cache.Observe(clean,3000) && !cache.CanRestore(clean[0],clean) && cache.Observe(clean,3200) &&
                 cache.CanRestore(clean[0],clean) && !cache.Legacy && !cache.CanRestore(clean[0],dyed) &&
                 !cache.CanRestore(clean[0],linked) && !cache.CanRestore(clean[0] with{Slot=799},clean) &&
                 !cache.CanRestore(clean[0] with{Hq=false},clean) && !cache.CanRestore(clean[1],clean),
                "Dresser restore requires a stable exact slot, quality, piece, dye and plate match");
            cache.ResetObservation();
            test(!cache.CanRestore(clean[0],clean),"Dresser invalidation prevents another immediate request");
            cache.Load();
            test(!cache.Live && cache.Snapshot!.Items.SequenceEqual(clean) && !cache.CanRestore(clean[0],clean),
                "Dresser persists safety metadata for preview only");
            var downgraded=JsonNode.Parse(File.ReadAllBytes(file))!;
            downgraded["Version"]=1;
            File.WriteAllText(file,downgraded.ToJsonString());
            cache.Load();
            test(cache.Legacy && cache.Snapshot!.Items.All(x=>x.Hq==null && x.Referenced==null &&
                x.Stain0==null && x.Stain1==null),"Dresser ignores safety metadata from the legacy format");
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
