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
        test(read.SequenceEqual([new(1,12345),new(456,210,45555),new(456,212,45555),new(799,12345)]),
            "Dresser normalizes HQ and expands only unlocked outfit pieces, preserving duplicate copies");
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
            test(!cache.Observe(empty,2000) && !cache.Observe(empty,2600) && cache.Observe(empty,2800),
                "Dresser accepts a genuinely empty loaded box after an extended stable read");
            cache.Load();
            test(!cache.Live && cache.Snapshot is {Items.Count:0,UsedSlots:0},
                "Dresser differentiates a confirmed empty cache from missing data");
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
