using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using CrossSort;
using Stack = CrossSort.Stack;

void Test(bool condition, string title)
{
    if(!condition) throw new Exception(title);
    Console.WriteLine("OK  "+title);
}
Stack Potion(bool hq,int n)=>new(4552,hq,n,999,6);
Test(CabinetDurability.NeedsRepair(10000) && CabinetDurability.NeedsRepair(29999) &&
     !CabinetDurability.NeedsRepair(30000) && !CabinetDurability.NeedsRepair(59880),
     "cabinet insufficient durability rejected at 29999 before deposit");
Test(CabinetDurability.Percent(29999)==99 && CabinetDurability.Percent(30000)==100 && CabinetDurability.Percent(45600)==152,
    "cabinet durability display never rounds a worn item up to full");
ApproachTests.Run(Test);
NavigationTests.Run(Test);
CompanyExchangeTests.Run();
CompanyTaskTests.Run(Test);
CompanyProfileTests.Run(Test);
CompanySearchTests.Run(Test);
LoopMateriaTests.Run();
LoopItemsTests.Run(Test);
LoopRequestTests.Run(Test);
DesynthTests.Run(Test);
GearUpgradeTests.Run(Test);
LoopRestockTests.Run(Test);
PresetTests.Run(Test);
DistributionTests.Run(Test);
TourTests.Run(Test);
TransferTests.Run(Test);
RecoveryTests.Run(Test);
TransitTests.Run(Test);
ShuttleTests.Run(Test);
PreviewReadTests.Run(Test);
SupplyTests.Run(Test);
KitTests.Run(Test);
TripTests.Run(Test);
MarketTests.Run(Test);
MarketListingTests.Run(Test);
ListingPlanTests.Run(Test);
JournalTests.Run(Test);
DresserTests.Run(Test);
DresserTransferTests.Run(Test);
GalleryTests.Run(Test);
DutyGearCatalogTests.Run(Test);
DutyCollectionTests.Run(Test);
DutyCollectionIpcTests.Run(Test);
ExchangePlanTests.Run(Test);
ExchangeKitTests.Run(Test);
CollectionSpaceTests.Run(Test);
StockAdviceTests.Run(Test);
CapacityTests.Run(Test);
StockIpcTests.Run(Test);
StorageRequestTests.Run(Test);
BridgeStockTests.Run(Test);
AdvisorTests.Run(Test);
CacheTests.Run(Test);
RetainerRosterTests.Run(Test);
LargeInventoryTests.Run(Test);
WorkspaceTests.Run(Test);
CabinetWaveTests.Run(Test);
StorageTests.Run(Test);
MergeTests.Run(Test);
TravelTests.Run(Test);
BellRouteTests.Run(Test);
ArmoryTests.Run(Test);
{
    var gearContext=new GearContext(GearAction.Open,1,962,1037264,30,1581,0);
    var piece=new GearPiece(35676,1,19,false,0,10000,0);
    var review=new GearApproval(gearContext,[piece],100);
    Test(!review.Confirm(1200),"gear review requires explicit acknowledgement");
    review.Acknowledged=true;
    Test(!review.Confirm(1099) && review.Confirm(1100) && !review.Confirm(1101),
        "gear review blocks double clicks and repeated confirmation");
    Test(review.Matches(gearContext,[piece],0,1300) &&
         !review.Matches(gearContext with{Action=GearAction.HandIn},[piece],0,1300) &&
         !review.Matches(gearContext with{Action=GearAction.Store},[piece],0,1300),
         "gear opening never authorizes disposal of the reward");
    Test(!review.Matches(gearContext with{Owner=2},[piece],0,1300) &&
         !review.Matches(gearContext with{Job=10},[piece],0,1300) &&
         !review.Matches(gearContext with{Actor=1048391},[piece],0,1300) &&
         !review.Matches(gearContext with{Zone=1185},[piece],0,1300) &&
         !review.Matches(gearContext with{Leve=1707},[piece],0,1300),
         "gear review rejects changed player, job, recipient, zone and task");
    Test(!review.Matches(gearContext,[piece with{Slot=7}],0,1300) &&
         !review.Matches(gearContext,[piece with{Hq=true}],0,1300) &&
         !review.Matches(gearContext,[piece with{Id=20276}],0,1300) &&
         !review.Matches(gearContext,[piece with{Crafter=5}],0,1300) &&
         !review.Matches(gearContext,[piece with{Bond=9000}],0,1300),
         "gear review rejects swapped or modified items");
    var expired=new GearApproval(gearContext,[piece],100){Acknowledged=true};
    Test(!expired.Confirm(60100) && !review.Matches(gearContext,[piece],0,60100),
         "gear consent expires even if previously approved");
    var store=gearContext with{Action=GearAction.Store,CabinetWindow=12,Leve=0};
    var second=piece with{Id=24999,Slot=2};
    var batch=new GearApproval(store,[piece,second],0){Acknowledged=true};
    Test(!batch.Matches(store,[second],1,1200) && batch.Confirm(1200) &&
         batch.Matches(store,[second],1,1400) && !batch.Matches(store,[piece],1,1400) &&
         !batch.Matches(store with{CabinetWindow=13},[second],1,1400) &&
         !batch.Matches(store,[],2,1400),"gear cabinet approval covers only the confirmed remaining pieces");
    var protections=new Options{ProtectedGear=[35676],Handy=[20276],Rules=new(){[24999]=new(Pin:10)}};
    var loaded=JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(protections))!;
    Test(loaded.GearProtected(35676) && loaded.GearProtected(20276) && loaded.GearProtected(24999) &&
         !loaded.GearProtected(34235),"gear protection persists and respects bag and handy rules");
}
{
    // CN RecipeNote at 120%. The unscaled window accessor returned 218
    // while the visible book measured 996 * 1.2 pixels.
    var header=NoteHeader.Measure(new(2560,1440),new(522,218),218,1,996,1.2f,new(1287.6f,224),28);
    var badge=header.Place(new(2560,1440),new(160,28));
    Test(badge.X>=850 && badge.X+160<1287.6f && badge.Y>=218 && badge.Y+28<=263 &&
        header.Right-header.Left>=160,"inline badge inside visible 120% header before job label");
    foreach(float zoom in new[]{0.8f,1f,1.2f,1.5f})
    {
        var fallback=NoteHeader.Measure(new(1920,1080),new(50,65),0,1,996,zoom,null,0);
        var pin=fallback.Place(new(1920,1080),new(166,26));
        Test(pin.X>=200 && pin.X+166<50+996*zoom && pin.Y>=65 && pin.Y+26<=65+42*zoom,
            $"inline badge with missing job anchor {zoom}");
    }
    var clipped=NoteHeader.Measure(new(1366,768),new(-850,-30),218,1,996,1,null,0);
    var corner=clipped.Place(new(1366,768),new(55,24));
    Test(corner.X>=0 && corner.Y>=0,"inline badge remains reachable at screen edge");
    var peek=new NotePeek();
    NoteArea[] craftWindows=[new(new(1427,50),new(442,621)),new(new(101,635),new(1100,760)),new(new(1222,634),new(1350,700))];
    var recipePanel=NotebookLayout.UnderBadge(new(2560,1440),new(new(811,54),new(186,26)),
        new(new(225,45),new(1195,857)),new(644,455),1,craftWindows);
    Test(recipePanel.Size.Y==455 && recipePanel.At.X<904 && recipePanel.At.X+recipePanel.Size.X>904 &&
        craftWindows.All(w=>!w.Hits(recipePanel.At,recipePanel.Size,2)),"Artisan Vulcan GatherBuddy screenshot keeps channel above both lists");
    var reduced=NotebookLayout.UnderBadge(new(1600,900),new(new(550,110),new(160,27)),
        new(new(100,100),new(960,720)),new(644,500),1,[new(new(0,488),new(1600,410))]);
    Test(reduced.Size.Y>300 && reduced.At.Y+reduced.Size.Y<488,"partner overlay contracts before touching a lower window");
    Test(!peek.Update(0,true,false,false) && peek.Update(100,true,false,false),"hover opens inline materials");
    Test(peek.Update(225,false,false,false) && peek.Update(330,false,false,true) &&
        !peek.Update(650,false,false,false),"crossing into details stays open, leaving closes");
    Test(peek.Update(700,true,true,false) && peek.Pinned && peek.Update(2000,false,false,false) &&
        !peek.Update(2050,true,true,false) && !peek.Update(2500,true,false,false),"click pins, click again dismisses without immediate reopen");
    var old=new Options{NotebookPosition=NotePosition.Auto};old.Normalize();
    Test(old.NotebookPosition==NotePosition.Inline,"old automatic positioning migrates to inline");
    old.NotebookPosition=NotePosition.Auto;old.Normalize();
    Test(old.NotebookPosition==NotePosition.Auto,"explicit choice kept on subsequent login");
}
{
    var normal=NotebookLayout.Place(new(2560,1440),new(840,180),new(900,675),new(566,428),1,false,NotePosition.Auto);
    var artisan=NotebookLayout.Place(new(2560,1440),new(840,180),new(900,675),new(566,428),1,true,NotePosition.Auto);
    Test(normal.At.X>=1740 && artisan.At.X+artisan.Size.X<840,"keep right side for Artisan when installed");
    var lower=NotebookLayout.Place(new(1920,1080),new(200,100),new(950,600),new(566,428),1,true,NotePosition.Auto);
    Test(lower.At.Y>700 && lower.Size.Y>=275 && lower.At.Y+lower.Size.Y<=1080 &&
        lower.At.X+lower.Size.X<1150,"narrow screen uses scrollable lower dock without covering Artisan");
    var upper=NotebookLayout.Place(new(1600,1080),new(100,525),new(900,490),new(566,428),1,true,NotePosition.Auto);
    Test(upper.At.Y+upper.Size.Y<525,"upper edge fallback when recipe note is low");
    var right=NotebookLayout.Place(new(2560,1440),new(840,180),new(900,675),new(566,428),1,true,NotePosition.Right);
    Test(right.At==normal.At,"manual dock overrides automatic placement");
    NoteArea[] sides=[new(new(0,0),new(680,1440)),new(new(1590,0),new(970,1440))];
    var both=NotebookLayout.Place(new(2560,1440),new(685,80),new(900,675),new(566,428),1,true,NotePosition.Auto,sides);
    Test(!both.Compact && both.At.Y>=755 && !sides.Any(w=>w.Hits(both.At,both.Size)),
        "both sides occupied by plugins, dock below the recipe instead");
    NoteArea[] tight=[new(new(0,0),new(350,900)),new(new(1250,0),new(350,900))];
    var chip=NotebookLayout.Place(new(1600,900),new(350,100),new(900,700),new(566,428),1,true,NotePosition.Auto,tight);
    Test(chip.Compact && !tight.Any(w=>w.Hits(chip.At,chip.Size)) && chip.At.Y>=800,
        "switch to an unobstructed summary when full and short views cannot fit");
    var slide=NotebookLayout.Place(new(1600,1050),new(30,50),new(900,820),new(566,428),1,true,NotePosition.Auto,
        [new(new(938,50),new(472,430))]);
    Test(!slide.Compact && slide.At.X>=930 && slide.At.Y>=480,"slide below Artisan on same edge");
    var summary=NotebookLayout.Place(new(2560,1440),new(840,180),new(900,675),new(566,428),1,false,NotePosition.Summary);
    Test(summary.Compact && summary.Size.Y<60,"explicit compact mode stays compact on large screens");
    var preferences=new Options{NotebookPosition=NotePosition.Free,NotebookX=484,NotebookY=55};
    var loaded=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(Newtonsoft.Json.JsonConvert.SerializeObject(preferences));
    Test(loaded is {NotebookPosition:NotePosition.Free,NotebookX:484,NotebookY:55},"saved free placement roundtrip");
    foreach(float scale in new[]{0.75f,1,1.5f})
    {
        var screen=new System.Numerics.Vector2(1280,720);
        Test(Enum.GetValues<NotePosition>().All(mode=>{
            var dock=NotebookLayout.Place(screen,new(90,38),new(830,652),new(566*scale,467*scale),scale,true,mode);
            var far=dock.At+dock.Size;
            return dock.At.X>=0 && dock.At.Y>=0 && far.X<=screen.X && far.Y<=screen.Y;
        }),"all note docks stay on screen at scale "+scale);
    }
}
foreach(var (pageCount,capacity) in new[]{(4,35),(7,25),(5,35),(2,35)})
{
    var indices=Enumerable.Range(0,pageCount*capacity).ToArray();
    int[] pages=Enumerable.Repeat(capacity,pageCount).ToArray();
    int[] permutation=indices.Skip(18).Concat(indices.Take(18)).ToArray();
    var coords=permutation.Select(i=>new SourceSlot(i/capacity,i%capacity)).ToArray();
    var order=DisplayOrder.Create(pages,coords)!;
    var screen=order.Apply(indices);
    Test(screen.SequenceEqual(permutation) && indices.All(x=>order.DisplayAt(screen[x])==x)
        && order.Reordered==indices.Length,$"display and inverse map {pageCount} x {capacity}");
    Test(indices.All(i=>order.DisplayAt(coords[i])==i) && order.DisplayAt(new SourceSlot(pageCount,0))==-1 &&
        order.DisplayAt(new SourceSlot(0,capacity))==-1,$"physical page and offset find current display cell {pageCount} x {capacity}");
    coords[2]=coords[0];
    Test(DisplayOrder.Create(pages,coords)==null && DisplayOrder.Create(pages,coords[1..])==null,
        $"reject duplicate and truncated mappings {pageCount} x {capacity}");
}
var auto=new BellSession();
BellCandidate[] bells=[new(1,1,false,true),new(2,2,true,false),new(3,4,true,true),new(4,3,true,true)];
Test(BellSession.IsBellName("雇员铃","") && BellSession.IsBellName("传唤铃","传唤铃") &&
    !BellSession.IsBellName("雇员铃架","雇员铃") && !BellSession.IsBellName("",""),"exact localized bell match");
Test(auto.Step(1,10,100,false,"",bells)==-1 && auto.Phase==BellPhase.Idle,"passive scan never opens bell");
auto.Start(10,10,100);
Test(auto.Step(20,10,100,false,"",[])==-1 && auto.Message.Contains("未发现"),"no bell prompts player");
Test(auto.Step(30,10,100,false,"",bells[1..2])==-1 && auto.Message.Contains("靠近"),"out of interaction range");
Test(auto.Step(40,10,100,false,"",bells)==4,"approach selects nearest reachable and targetable bell");
auto.Start(41,10,100);
Test(auto.Step(50,10,100,false,"",bells)==-1 && auto.Phase==BellPhase.Opening,"no duplicate dispatch");
Test(auto.Step(70,10,100,true,"",bells)==-1 && auto.Phase==BellPhase.Engaged &&
     auto.Step(6000,10,100,false,"",bells)==-1 && !auto.Pending,"closing retainer list cannot trigger reopen");
auto.Start(6010,10,100);
Test(auto.Step(6020,10,100,true,"",bells)==-1 && !auto.Pending,"already interacting");
auto.Start(6100,10,100);
Test(auto.Step(6110,10,100,false,"busy",bells)==-1 && !auto.Pending,"busy cancels");
auto.Start(6200,10,100);
Test(auto.Step(6220,10,200,false,"",bells)==-1 && !auto.Pending,"zone change cancels");
auto.Start(6300,10,100);
Test(auto.Step(6320,11,100,false,"",bells)==-1 && !auto.Pending,"character change cancels");
auto.Start(6400,10,100);
auto.Stop();
Test(auto.Step(6420,10,100,false,"",bells)==-1,"manual cancellation");
auto.Start(6500,10,100);
Test(auto.Step(51500,10,100,false,"",bells)==-1 && !auto.Pending,"search expires after 45 seconds");
auto.Start(52000,10,100);
Test(auto.Step(52010,10,100,false,"",bells)==4 && auto.Step(57010,10,100,false,"",bells)==-1
    && auto.Phase==BellPhase.Stopped && auto.Step(64000,10,100,false,"",bells)==-1,
    "unanswered interaction times out without another dispatch");
Store Make(string id,int capacity,params Stack[] stacks)
{
    Stack?[] slots=new Stack?[capacity];
    stacks.CopyTo(slots,0);
    return new(id,id,slots,DateTime.Now);
}
var scan=new BellScan();
var frames=Make("A",175,Potion(true,32)).Slots;
Test(!scan.Accept("A",null)&&!scan.Accept("A",new Stack?[150]),"reject partial pages");
Test(!scan.Accept("A",frames)&&scan.Accept("A",frames.ToArray()),"require two consistent frames");
Test(!scan.Accept("B",frames),"switching retainer resets stability");
var fresh=Make("B",175,Potion(false,19)).Slots;
Test(!scan.Accept("B",fresh)&&scan.Accept("B",fresh),"do not attribute previous inventory during switch");
scan.Clear();
Test(!scan.Accept("B",fresh),"closing the window resets stability");
var options=new Options();
{
    var pack=Make("bag",140);
    var employee=Make("A",175);
    var keep=new Options();
    pack.Slots[137]=Potion(false,80);
    keep.Rules[4552]=new();
    var compact=Planner.Build([pack,employee],keep,i=>i.ToString());
    Test(compact.Result["bag"][0]==pack.Slots[137] && compact.Result["bag"][137]==null,
        "keep without pin: page four should compact into the empty first page");
    var duplicate=new Stack(8123,false,1,1,2,false,true);
    pack.Slots[112]=employee.Slots[20]=duplicate;
    compact=Planner.Build([pack,employee],keep,i=>i.ToString());
    Test(compact.Result["bag"].Take(2).Contains(duplicate) && compact.Result["bag"].Skip(2).All(x=>x==null) &&
        compact.Result["A"].Count(x=>x==duplicate)==1,
        "duplicate uniques stay in their own inventory without stranding a stack on page four");
    Test(TransferPlanner.Build([pack,employee],compact).Visits.SelectMany(b=>b.Moves).All(x=>x.From.Key==x.To.Key),
        "same unique item in two stores never crosses a store boundary during compaction");
}
{
    var sparse=Make("bag",140);
    var second=Make("A",175);
    // This fixture exercises compaction with no redistribution of loose cargo.
    var rules=new Options{KeepSpace=false};
    foreach(int idx in Enumerable.Range(0,47).Concat(new[]{48,49}))
        sparse.Slots[idx]=new Stack((uint)(20000+idx),false,1,99,2);
    for(int idx=0;idx<5;idx++)rules.Rules[(uint)(20004-idx)]=new(Front:true);
    for(int idx=0;idx<9;idx++)rules.Rules[(uint)(20005+idx)]=new();
    foreach(int idx in new[]{103,104,107,108,125})
    {
        uint itemId=(uint)(20000+idx);
        sparse.Slots[idx]=new Stack(itemId,false,2,999,1);
        rules.Rules[itemId]=new();
    }
    sparse.Slots[91]=second.Slots[0]=new Stack(30139,false,1,1,2,false,true);
    sparse.Slots[93]=second.Slots[1]=new Stack(45074,false,1,1,2,false,true);
    var fullPlan=Planner.Build([sparse,second],rules,i=>i.ToString());
    var packedSlots=fullPlan.Result["bag"];
    Test(packedSlots.Take(56).All(x=>x!=null) && packedSlots.Skip(56).All(x=>x==null) &&
         packedSlots.Take(5).Select(x=>x!.Id).SequenceEqual(rules.Rules.Keys.Take(5)) &&
         packedSlots.Skip(5).Take(5).All(x=>x?.Group==1),"56 occupied slots through slot 126 compact to 1-56, fronts first then groups");
    var bagPlan=Planner.BagOnly(sparse.Slots,rules);
    Test(bagPlan.Result["bag"].SequenceEqual(packedSlots) && sparse.Slots[125]!=null &&
         TransferPlanner.Build([sparse,second],fullPlan).Visits.All(v=>v.Key=="bag") &&
         TransferPlanner.Build([sparse],bagPlan).Visits.All(v=>v.Key=="bag"),"bag-only matches full layout without visiting retainers or mutating snapshot");
    var compactStore=sparse with{Slots=packedSlots};
    Test(TransferPlanner.Build([compactStore,second],Planner.Build([compactStore,second],rules,i=>i.ToString())).Count==0 &&
         TransferPlanner.Build([compactStore],Planner.BagOnly(packedSlots,rules)).Count==0,"no second-pass churn for full and bag-only plans");
    rules.Rules[30139]=new(Pin:117);
    sparse.Slots[125]=sparse.Slots[125]! with{Locked=true};
    foreach(var variant in new[]{Planner.BagOnly(sparse.Slots,rules),Planner.Build([sparse,second],rules,i=>i.ToString())})
    {
        var fixedSlots=variant.Result["bag"];
        Test(fixedSlots[117]?.Id==30139 && fixedSlots[125]==sparse.Slots[125] && fixedSlots.Take(54).All(x=>x!=null) &&
            fixedSlots.Count(x=>x!=null)==56,"only explicit pin and locked item can remain beyond compact region");
    }
    rules.Rules[30139]=new(Pin:125);
    Test(Planner.BagOnly(sparse.Slots,rules).Warnings.Any(x=>x.StartsWith("预览未应用")),"bag-only detects locked pin conflict");
    var mixedPack=Make("bag",140,Potion(false,80),Potion(true,10),Potion(true,23));
    rules.Rules[4552]=new(99,Quality.HqFirst,Pin:91);
    var mixedPlan=Planner.BagOnly(mixedPack.Slots,rules);
    Test(mixedPlan.Result["bag"][91]==Potion(true,23) && mixedPlan.Result["bag"][0]==Potion(true,10) &&
         mixedPlan.Result["bag"][1]==Potion(false,80) &&
         TransferPlanner.Build([mixedPack],mixedPlan).Visits.SelectMany(v=>v.Moves).All(m=>!m.Merging && m.Split==0),
         "bag-only pin takes preferred quality, retaining every original stack");
}
options.Routes[6]="C";
var scope=new List<Store>{Make("bag",140,Potion(true,40),Potion(false,80)),Make("A",175,Potion(true,32)),Make("C",175,Potion(false,75))};
Plan Run(Rule rule)
{
    options.Rules[4552]=rule;
    return Planner.Build(scope,options,i=>i.ToString());
}
int Sum(Plan p,bool hq,string key="bag")=>p.Result[key].Where(x=>x?.Hq==hq && x.Id==4552).Sum(x=>x!.Count);
var a=Run(new(99,Quality.HqFirst,true,true));
Test(Sum(a,true)==72 && Sum(a,false)==27 && Sum(a,false,"C")==128 && !a.Warnings.Any(),"HQ first 72 + 27, surplus 128 to C");
var b=Run(new(99,Quality.HqOnly));
Test(Sum(b,true)==72 && Sum(b,false)==0 && b.Warnings.Single().Contains("27"),"HQ only shortage 27");
var c=Run(new(99,Quality.NqFirst,true,false,7));
Test(Sum(c,false)==99 && Sum(c,true)==0 && c.Result["bag"][7]?.Count==99,"NQ first + pin");
var d=Run(new(99,Quality.HqFirst,false));
Test(Sum(d,true)==40 && Sum(d,false)==59,"disable restock");
var e=Run(new());
Test(Sum(e,true)==40 && Sum(e,false)==80,"keep current stock");
var f=Run(new(99,Quality.NqOnly));
Test(Sum(f,true)==0 && Sum(f,false)==99,"NQ only");
scope=[Make("bag",3,Potion(false,900)),Make("C",2,Potion(false,300))];
var g=Run(new(1100,Quality.Any,true,false,2));
Test(g.Result["bag"][2]?.Count==999 && Sum(g,false)==1100 && Sum(g,false,"C")==100,"split over stack cap");
scope=[Make("bag",3,Potion(true,5),new Stack(5,false,1,1,1,true))];
var h=Run(new(5,Quality.HqOnly,true,false,1));
Test(h.Warnings.Any() && h.Result["bag"].SequenceEqual(scope[0].Slots),"protected slot blocks pin");
var j=Run(new(2));
Test(Sum(j,true)==5 && j.Warnings.Count>0,"no warehouse keeps overflow in bag");
var rand=new Random(15);
for(int trial=0;trial<500;trial++)
{
    scope=[Make("bag",8),Make("A",6),Make("C",5)];
    foreach(var s in scope)
        for(int i=0;i<s.Slots.Length;i++)
            if(rand.Next(5)>0) s.Slots[i]=new Stack((uint)(4552+rand.Next(3)),rand.Next(2)==1,rand.Next(1,1000),999,6);
    var p=Run(new(rand.Next(0,3000),(Quality)rand.Next(5),rand.Next(2)==1,true,rand.Next(-1,8)));
    var initial=scope.SelectMany(s=>s.Slots).OfType<Stack>();
    var final=p.Result.Values.SelectMany(s=>s).OfType<Stack>();
    foreach(var x in initial.Concat(final).DistinctBy(x=>(x.Id,x.Hq)))
    {
        int Total(IEnumerable<Stack> list)=>list.Where(y=>y.Id==x.Id && y.Hq==x.Hq).Sum(y=>y.Count);
        if(Total(initial)!=Total(final)||final.Any(y=>y.Count<=0||y.Count>y.Limit))throw new Exception("conservation");
    }
}
Test(true,"500 random trials, item and quality conservation");
var host=Environment.GetEnvironmentVariable("DALAMUD_HOME")!;
var folder=Path.GetFullPath(Environment.GetEnvironmentVariable("CROSSSORT_TEST_DIR")??"dist/CrossSort");
var context=new AssemblyLoadContext("inspection",true);
context.Resolving+=(_,name)=>{
    if(name.Name=="0Harmony")return AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(host,"0Harmony.dll"));
    var path=Path.Combine(host,name.Name+".dll");
    return File.Exists(path)?context.LoadFromAssemblyPath(path):null;
};
var pinyin=context.LoadFromAssemblyPath(Path.Combine(folder,"TinyPinyin.dll"));
var assembly=context.LoadFromAssemblyPath(Path.Combine(folder,"CrossSort.dll"));
Test(pinyin.GetName().Version==new Version(1,1,0,0) &&
    assembly.GetReferencedAssemblies().Any(r=>r.FullName==pinyin.FullName),
    "packaged pinyin library matches the plugin dependency");
var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"CrossSort.json"))).RootElement;
Test(manifest.GetProperty("InternalName").GetString()==assembly.GetName().Name &&
manifest.GetProperty("AssemblyVersion").GetString()==assembly.GetName().Version!.ToString() &&
manifest.GetProperty("DalamudApiLevel").GetInt32()==15,"API 15 manifest and assembly");
Test(!assembly.GetReferencedAssemblies().Any(r=>r.Name!.Contains("DailyRoutines")),"standalone");
var plugin=assembly.GetType("CrossSort.Plugin",true)!;
Test(plugin.GetInterfaces().Any(i=>i.FullName=="Dalamud.Plugin.IDalamudPlugin") &&
plugin.GetConstructors().Single().GetParameters().All(x=>x.ParameterType.Assembly.GetName().Name=="Dalamud"),"resolve entry point and injected services against local CN Dalamud");
var preset=assembly.GetManifestResourceStream("CrossSort.preset")!;
byte[] masks=new byte[preset.Length];
preset.ReadExactly(masks);
var potionMask=ItemFacts.Lookup(masks,4552);
Test((potionMask.Nq&32)!=0 && (potionMask.Hq&32)!=0,"embedded potion classification, HQ and NQ");
ArtisanContract.Run(assembly,host,Test);
VulcanContract.Run(assembly,host,Test);
BridgeContract.Run(assembly,Test);
BellContract.Run(assembly,Test);
context.Unload();

if(args.Length==1)
{
    using var sheets=new Lumina.GameData(Path.Combine(args[0],"sqpack"),new Lumina.LuminaOptions{DefaultExcelLanguage=Lumina.Data.Language.ChineseSimplified});
    CompanyTaskTests.Offers(sheets,Test);
    BellRouteTests.CheckMaps(sheets,Test);
    var items=sheets.GetExcelSheet<Lumina.Excel.Sheets.Item>()!;
    GearUpgradeTests.Rows(Test,items);
    DutyGearCatalogTests.Rows(Test,sheets);
    DutyCollectionIpcTests.Rows(Test,sheets);
    Test(LoopItemsRules.Housing(items.GetRow(6347)) && !LoopItemsRules.Candidate(items.GetRow(6347),false) &&
         !LoopItemsRules.Housing(items.GetRow(34815)) && !LoopItemsRules.Housing(items.GetRow(10146)) &&
         items.Any(x=>x.ItemUICategory.RowId==57 && LoopItemsRules.Housing(x)) &&
         items.Any(x=>x.ItemUICategory.RowId==76 && LoopItemsRules.Housing(x)),
         "CN housing desynth distinguishes furnishings and housing exteriors from gear and materials");
    Test(LoopItemsRules.RestockCandidate(items.GetRow(4552),false) &&
         !LoopItemsRules.RestockCandidate(items.GetRow(20),false) &&
         !LoopItemsRules.RestockCandidate(items.GetRow(2),false) &&
         !LoopItemsRules.RestockCandidate(items.GetRow(21800),true) &&
         LoopItemsRules.RestockCandidate(items.GetRow(21800),false),
         "CN inventory restock validates main-bag items, excludes seals and crystals and verifies HQ support");
    var messages=sheets.GetExcelSheet<Lumina.Excel.Sheets.LogMessage>()!;
    var bellError=new BellSession();
    bellError.Start(0,9,129);
    bellError.Step(100,9,129,false,"",[new(0,1.5f,true,true,true,77)]);
    Test(bellError.PositionError(200,messages.GetRow(1308).Text.ToString()),"CN bell position rejection 1308");
    foreach(uint code in new uint[]{488,1980,7471,9066})
    {
        var attempt=new CofferUse();
        attempt.Sent(100,0);
        Test(attempt.Rejected(400,messages.GetRow(code).Text.ToString()),"CN coffer guard busy message "+code);
    }
    var repairAction=sheets.GetExcelSheet<Lumina.Excel.Sheets.GeneralAction>()!.Single(a=>a.Name.ToString()=="修理");
    Test(sheets.GetExcelSheet<Lumina.Excel.Sheets.GeneralAction>()!.GetRow(BellMount.ActionId).Name.ToString()=="跳下","CN bell mount action is dismount");
    Test(repairAction.RowId==6,"CN repair window action "+repairAction.RowId);
    var recipes=Formula.Index(sheets.GetExcelSheet<Lumina.Excel.Sheets.Recipe>()!);
    SupplyTests.BrowserPickup(recipes.Values.SelectMany(x=>x).Single(f=>f.Id==5616),
        id=>items.GetRow(id).Name.ToString(),Test);
    var pepper=recipes.Values.SelectMany(x=>x).First(x=>items.GetRow(x.Product).Name.ToString()=="酿柿子椒");
    var gatherable=sheets.GetExcelSheet<Lumina.Excel.Sheets.GatheringItem>()!.Select(x=>x.Item.RowId).ToHashSet();
    var fishable=sheets.GetExcelSheet<Lumina.Excel.Sheets.FishParameter>()!.Select(x=>x.Item.RowId).ToHashSet();
    Test(pepper.Yield==3 && pepper.Materials.Count==5 && pepper.Materials.Keys.Any(gatherable.Contains) &&
        fishable.Count>100,"CN GatherBuddy routes for 酿柿子椒 "+string.Join("、",pepper.Materials.Keys.Where(gatherable.Contains).Select(id=>items.GetRow(id).Name.ToString())));
    Test(recipes.Count>1000 && recipes.Values.SelectMany(x=>x).All(x=>x.Yield>0 && x.Materials.Keys.All(i=>i>19)),
        $"CN recipes with regular inventory materials for {recipes.Count} products");
    foreach(int cat in new[]{44,46})
        Test(recipes.Keys.Any(id=>items.GetRowOrDefault(id)?.ItemUICategory.RowId==cat),$"craftable consumables in category {cat}");
    var examples=(Environment.GetEnvironmentVariable("CROSSSORT_ITEMS")??"").Split(',').ToHashSet();
    var consumables=recipes.Keys.Where(id=>items.GetRowOrDefault(id)?.ItemUICategory.RowId is 44 or 46).ToList();
    var emptyStock=new StockIndex([],_=>true);
    var pepperBatch=new RecipeBatch(pepper,10);
    var pepperTree=SupplyTree.Calculate(emptyStock,new Options(),recipes,
        new(){{pepper.Product,new(pepper.Id,1)}},pepperBatch);
    var pepperTargets=ProductionPlan.Split(pepperTree,emptyStock,new Options(),gatherable.Contains);
    Test(pepperTree.Error=="" && pepperTree.Crafts[pepper.Product]==10 &&
        pepperTargets.Gather.Where(p=>items.GetRow(p.Key).Name.ToString() is "柿子椒" or "星外洋葱")
            .Count(p=>p.Value==20)==2,"CN GatherBuddy batch for 10 酿柿子椒 crafts, both pepper and onion target 20");
    foreach(uint id in consumables)
    {
        var source=recipes[id][0];
        var requested=new Options{Targets=new(){{id,new(source.Id,source.Yield+1)}}};
        var tree=SupplyTree.Calculate(emptyStock,requested,recipes);
        if(tree.Error!="" || tree.Crafts[id]!=2 || tree.Needs.Count==0)throw new Exception($"recipe {id} {tree.Error}");
        if(examples.Contains(id.ToString()))
            Console.WriteLine($"{items.GetRow(id).Name.ToString()} ×{source.Yield}  "+string.Join("、",source.Materials.Select(p=>
                $"{items.GetRow(p.Key).Name.ToString()} ×{p.Value}"))+$"  DAG {tree.Formulas.Count}");
    }
    Test(consumables.Count>100,"real CN consumable trees and yields");
    var sheet=sheets.GetExcelSheet<Lumina.Excel.Sheets.Recipe>()!;
    foreach(uint id in consumables)
    {
        var formula=recipes[id][0];
        var row=sheet.GetRow(formula.Id);
        Dictionary<uint,int> crystals=new();
        var selected=Formula.Read(row,crystals)!;
        var direct=new RecipeBatch(selected,RecipeBatch.Limit).DirectNeeds().Needs;
        if(selected.Product!=id || direct.Keys.Any(key=>key<=19) ||
           direct.Values.Sum()!=row.AmountIngredient.ToArray().Sum(n=>(int)n)*RecipeBatch.Limit-
                              crystals.Values.Sum()*RecipeBatch.Limit)throw new Exception($"notebook row {formula.Id}");
    }
    Test(true,"notebook reads CN Recipe by id, separates crystals, checks max craft quantity");
    {
        var food=consumables.First(id=>items.GetRow(id).Name.ToString()=="焦糖爆米花");
        var batch=new RecipeBatch(recipes[food][0],10);
        var needs=batch.DirectNeeds().Needs;
        var oil=needs.Keys.Single(id=>items.GetRow(id).Name.ToString()=="图拉尔玉米油");
        Stack Ingredient(uint id,int n)=>new(id,false,n,999,6);
        var sources=needs.Keys.Where(id=>id!=oil).Select(id=>Ingredient(id,99)).ToArray();
        var stores=new List<Store>{Make("bag",140,Ingredient(oil,3),Ingredient(food,90)),
            Make("A",175,Ingredient(oil,100)),Make("B",175,sources),Make("C",175),Make("bird",70)};
        var path=Restock.ForNotebook(stores,new(),batch,id=>id.ToString(),out var notes);
        var result=Schedule.Copy(path.Before);
        foreach(var v in path.Visits)foreach(var move in v.Moves)move.Apply(result);
        int Quantity(uint id)=>result["bag"].OfType<Stack>().Where(x=>x.Id==id).Sum(x=>x.Count);
        Test(batch.Recipe.Yield==3 && needs[oil]==20 && Quantity(food)==90 && Quantity(oil)==20 &&
            result["A"][0]?.Count==83 && needs.All(x=>Quantity(x.Key)==x.Value) && notes.Count==0 &&
            path.RetainerVisits==2 && !path.Before.ContainsKey("C") && !path.Before.ContainsKey("bird"),
            "CN caramel popcorn x10, two visits, 17 oil taken even with 90 finished products");
    }
    var liveRules=new LiveRules(id=>sheets.GetExcelSheet<Lumina.Excel.Sheets.ItemFood>()!.GetRowOrDefault(id),
        ()=>sheets.GetExcelSheet<Lumina.Excel.Sheets.Recipe>()!,()=>sheets.GetExcelSheet<Lumina.Excel.Sheets.SpecialShop>()!,
        e=>throw e);
    ItemFacts Facts(uint id)=>liveRules.Read(items.GetRow(id),masks);
    WeaponCatalogTests.Run(items,Facts,Test);
    ExchangeCatalogTests.Run(liveRules,Test);
    {
        ItemFacts New(uint id)=>liveRules.Read(items.GetRow(id),[]);
        PresetTests.ClassTree(Test,Facts,New);
        DistributionTests.Profile(Test,Facts,recipes);
        Test(New(44103).Sub==302 && New(23187).Sub==301 && New(4639).LiveGroup==17 && New(27957).LiveGroup==18 &&
             New(49234).LiveGroup==17,"empty index identifies CN food and elixirs by actual attributes");
        Test(New(52299).Ultimate && New(38083).Sub==173 && New(27015).Sub==174 && New(1602).Sub==179 &&
            New(49504).Sub==207 && New(20819).LiveGroup==2 && New(20819).Sub==0 && New(20819).Review,
            "empty index identifies shop and recipe gear, leaves unknown dungeon source unclaimed");
        Test(New(8752).LiveGroup==15 && New(17591).Sub==182 && New(4776).LiveGroup==6 && New(29744).Sub==183 &&
            New(9511).Sub==191 && New(26532).Sub==194 && New(28765).Sub==196,"empty index recognizes special materials and fish");
        Test(New(8699).LiveGroup==25 && New(5709).LiveGroup==20 && New(2585).Sub==304 && New(2610).Sub==305 &&
            New(21197).Sub==310 && New(38384).Sub==312 && New(43541).Sub==313 && New(6688).LiveGroup==21 &&
            New(30139).GearBox,"empty index handles invitations, materia, bait, tokens, maps and gear coffers");
        Test(New(5709).Sub==136 && New(5056).Sub==73 && New(5380).Sub==79 && New(26532).Form==75 &&
             !New(52299).Review && !Facts(20819).Review,"empty index reuses shared native subtype patterns and flags only uncertain sources");
        var builtin=Options.Defaults();builtin.Normalize();
        var legacy=new Options{Priority=[..SortingPresets.Order]};legacy.Normalize();
        int finer=0;
        var knownSubs=Groups.Subtypes.Select(s=>s.Id).ToHashSet();
        int total=0,covered=0,simulated=0;
        var relicCounts=new int[12];
        foreach(var row in items)
        {
            if(row.Name.IsEmpty || row.Name.ToString().Trim().Length==0)continue;
            total++;
            var normalRow=liveRules.Read(row,masks);
            var futureRow=liveRules.Read(row,[]);
            foreach(var infoRow in new[]{normalRow,futureRow})
                if((infoRow.Sub!=0 && !knownSubs.Contains(infoRow.Sub)) || (infoRow.LiveGroup!=0 && !Options.Builtin(infoRow.LiveGroup)) ||
                    (infoRow.GearBox && infoRow.Equippable))throw new Exception("Invalid classification "+infoRow.Id);
            int group=builtin.Classify(normalRow,false);
            if(RelicWeapons.Branch(normalRow.Sub)!=null)
            {
                if(normalRow.Sub!=futureRow.Sub || group!=500+normalRow.Sub || !normalRow.Weapon ||
                    normalRow.Ultimate || RelicWeapons.Replica(normalRow.Sub)!=normalRow.Name.Contains("复制品"))
                    throw new Exception($"Relic series mismatch {row.RowId} {normalRow.Name} g{group} sub{normalRow.Sub}");
                relicCounts[normalRow.Sub-360]++;
            }
            if(group>0)covered++;
            if(group>=500)finer++;
            if((legacy.Classify(normalRow,false)!=0)!=(group!=0))throw new Exception("Initial tree changed coverage "+row.RowId);
            int futureGroup=builtin.Classify(futureRow,false);
            if(futureGroup>0)simulated++;
            if((legacy.Classify(futureRow,false)!=0)!=(futureGroup!=0))throw new Exception("Initial tree fallback "+row.RowId);
        }
        Test(covered>40000 && simulated>40000,$"CN full catalogue {total}, grouped {covered}, without bundled IDs {simulated}");
        Test(finer>10000,$"initial tree matches {finer} CN items to built-in subtypes without manual groups");
        Test(relicCounts.Zip(new[]{98,112,256,108,80,110,98,98,80,108,100,132}).All(x=>x.First>=x.Second),
            $"CN relic series originals and replicas {string.Join(",",relicCounts)}");
    }
    {
        var prefs=new Options();
        prefs.Normalize();
        var gearIndex=new GearIndex(sheets.GetExcelSheet<Lumina.Excel.Sheets.CraftLeve>()!,
            sheets.GetExcelSheet<Lumina.Excel.Sheets.Cabinet>()!,id=>items.GetRowOrDefault(id));
        var coffer=gearIndex.Get(35676);
        var knife=coffer.Uses.Single(x=>x.Id==34235);
        GearDestination? Delivery(uint id)=>GearOrder.Receiver(sheets.GetExcelSheet<Lumina.Excel.Sheets.Leve>()!.GetRow(id),
            npc=>sheets.GetExcelSheet<Lumina.Excel.Sheets.ENpcBase>()!.GetRowOrDefault(npc),
            npc=>sheets.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>()!.GetRow(npc).Singular.ToString());
        Test(Delivery(1581) is {Actor:1037264,Name:"阿尔德伊恩",Territory:962} &&
             Delivery(1707) is {Actor:1048391,Name:"坡纳梅",Territory:1185},"CN leve delivery recipients, not issuers");
        Test(GearOrder.Choose(GearNavigation.Auto,true,true)==GearNavigation.Navex &&
             GearOrder.Choose(GearNavigation.Auto,false,true)==GearNavigation.Vnavmesh &&
             GearOrder.Choose(GearNavigation.Vnavmesh,true,true)==GearNavigation.Vnavmesh &&
             GearOrder.Choose(GearNavigation.Navex,false,true)==GearNavigation.Manual &&
             GearOrder.Choose(GearNavigation.Manual,true,true)==GearNavigation.Manual,"CN gear navigator preferences");
        Store testBag=new("bag","背包",new Stack?[12],default);
        Store testSource=new("A","雇员",[Rock(35676),Rock(20276)],default);
        {
            var gearBox=gearIndex.Get(30139);
            var outputs=gearBox.Uses.Where(x=>x.Cabinet!=null).ToArray();
            var jobRows=sheets.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>()!;
            var jobSource=testSource with{Slots=[Rock(30139)]};
            Test(outputs.Length==17 && outputs.Select(o=>o.OpeningJob).Distinct().Count()==17 &&
                outputs.All(o=>o.OpeningJob!=null && jobRows.Any(j=>j.Name.ToString()==o.OpeningJob && j.UnlockQuest.RowId!=0)),
                "CN cabinet picker 17 jobs and unlock quests on idealized hands");
            var firstPick=GearOrder.Create(gearBox,outputs[0],null,null,[testBag,jobSource]);
            var two=GearOrder.Create(gearBox,outputs[1],null,null,[testBag,jobSource]);
            var singleRun=new CabinetRun(CabinetBatch.Plan([firstPick],[testBag,jobSource],[]));
            var src=new GearPiece(30139,0,0,false,0,0,0);
            singleRun.Bind(src);
            singleRun.CheckWindow(_=>true);
            Test(firstPick.Outputs.Single()==outputs[0] && two.Outputs.Single()==outputs[1] &&
                singleRun.Allows(firstPick,GearAction.Open,0,[src],0) && !singleRun.Allows(two,GearAction.Open,0,[src],0),
                "cabinet picker switching job invalidates earlier box authorization");
            Test(!GearUse.Unlocked(100,false,false) && !GearUse.Unlocked(0,false,true) &&
                GearUse.Unlocked(10,true,false) && GearUse.Unlocked(100,false,true),
                "cabinet picker locked job cannot use shared class experience");
            var worn=items.GetRow(6036);
            Test(worn.ItemRepair.RowId==2 && worn.ClassJobRepair.Value.Name.ToString()=="刻木匠" &&
                sheets.GetExcelSheet<Lumina.Excel.Sheets.ItemRepairPrice>()!.GetRow(worn.LevelEquip).Unknown0==30,
                "CN repair plan lance material, craft and reference fee");
            int[] stock=[0,1,1,0,1];
            Test(RepairLine.Reserve(2,stock)==2 && RepairLine.Reserve(2,stock)==4 &&
                RepairLine.Reserve(2,stock)==0 && RepairLine.Reserve(0,stock)==0 && stock[1]==1,
                "repair plan lowest suitable dark matter once per worn item");
            var weapon=gearIndex.Get(6036);
            var damaged=GearOrder.Create(weapon,weapon.Uses.Single(),null,null,[testBag with{Slots=[Rock(6036)]}]);
            var piece=new GearPiece(6036,0,2,false,0,29520,0);
            var line=new RepairLine(damaged,piece,2,0,"");
            Test(line.Matches(piece,false) && !line.Matches(piece,true) &&
                 line.Matches(piece with {Condition=30000},true) && line.Matches(piece with {Condition=59520},true) &&
                 !line.Matches(piece with {Condition=30000,Slot=3},true) && !line.Matches(piece with {Id=1},false),
                "repair plan waits for exact item in original slot at full durability");
            var records=new Dictionary<uint,ushort>{{6036,29520},{22,30000},{23,12600}};
            Test(RepairLine.Worn(records,[6036,22,6036,1]).SequenceEqual(new uint[]{6036}) &&
                RepairLine.Worn(records,[]).Length==0,"repair plan only selected worn items, no fallback to history");
            foreach(ushort condition in new ushort[]{30000,59520})
            {
                var repaired=piece with {Condition=condition};
                var storage=RepairLine.Storage([line],_=>repaired);
                Test(storage.Current==damaged && storage.Plan.Pickup==null && storage.Plan.Lines.Length==1 &&
                    storage.Bind(repaired) && !storage.Bind(piece),"repair plan confirmed lance goes directly to cabinet at "+condition);
            }
            bool BlockRepair(RepairLine[] lines,GearPiece current)
            {
                try{RepairLine.Storage(lines,_=>current);return false;}
                catch(InvalidOperationException){return true;}
            }
            var fullPiece=piece with {Condition=30000};
            Test(BlockRepair([line],piece) && BlockRepair([line],fullPiece with {Slot=3}) &&
                BlockRepair([line],fullPiece with {Hq=true}) && BlockRepair([line,line],fullPiece) &&
                BlockRepair([],fullPiece),"repair plan blocks partial, swapped, HQ, duplicate or missing repairs");
            Test(RepairLine.Shops.Any(s=>s.Zone==132 && InnStop.All.Any(i=>i.City==s.Zone && i.Room==179)),
                "repair plan Gridania vendor and inn in same city");
            var merchants=sheets.GetExcelSheet<Lumina.Excel.Sheets.ENpcBase>()!;
            Test(RepairLine.Shops.All(s=>merchants.GetRow(s.Actor).ENpcData.Any(h=>h.RowId==RepairLine.Service)),
                "CN repair plan all city NPCs have repair service");
        }
        var getKnife=GearOrder.Create(coffer,knife,knife.Leves.Single(x=>x.Id==1581),Delivery(1581),[testBag,testSource]);
        Test(getKnife.Pickup is {Count:1,OnDemand:true} take && take.Goal["bag"][0]?.Id==35676 &&
            take.Goal["A"][0]==null && take.Goal["A"][1]?.Id==20276 && testBag.Slots[0]==null &&
            getKnife.Outputs.Single().Id==34235,"CN gear pickup only one coffer, no sorting or unrelated gear");
        {
            var actors=sheets.GetExcelSheet<Lumina.Excel.Sheets.ENpcBase>()!;
            var levels=sheets.GetExcelSheet<Lumina.Excel.Sheets.Level>()!;
            var issuers=actors.SelectMany(a=>a.ENpcData.Where(x=>x.RowId is >=393217 and <=393252)
                .Select(x=>(key:x.RowId,actor:a.RowId))).ToDictionary(x=>x.key,x=>x.actor);
            Test(issuers[LeveBatch.Handler(3706)]==1037263 && issuers[LeveBatch.Handler(4504)]==1048390 &&
                 levels.Single(x=>x.Object.RowId==1037263).Territory.RowId==962 &&
                 levels.Single(x=>x.Object.RowId==1048390).Territory.RowId==1185,
                 "CN leve issuers resolved independently of turn-in NPCs");
            var crystals=sheets.GetExcelSheet<Lumina.Excel.Sheets.Aetheryte>()!;
            var markers=sheets.GetSubrowExcelSheet<Lumina.Excel.Sheets.MapMarker>()!;
            var innWarps=sheets.GetExcelSheet<Lumina.Excel.Sheets.Warp>()!;
            var innNames=new[]{"Gridania","LimsaLominsa","Uldah","Ishgard","Kugane","Crystarium","OldSharlayan","Tuliyollal"};
            foreach(var (inn,suffix) in InnStop.All.Zip(innNames))
            {
                var room=innWarps.GetRow(inn.Warp).TerritoryType;
                var innText=sheets.Excel.GetSheet<Lumina.Excel.RawRow>(Lumina.Data.Language.ChineseSimplified,"warp/WarpInn"+suffix);
                var point=crystals.GetRow(inn.Crystal);
                Test(point.Territory.RowId==(inn.City==128?129:inn.City) && point.IsAetheryte &&
                    markers.GetRow(point.Map.Value.MapMarkerRange).Any(m=>m.DataType==3 && m.DataKey.RowId==inn.Crystal) &&
                    actors.GetRow(inn.Npc).ENpcData.Any(x=>x.RowId==inn.Warp) && room.RowId==inn.Room &&
                    room.Value.TerritoryIntendedUse.RowId==2 && innText.Any(x=>x.ReadString(4).ToString()==inn.Entry),
                    "inn CN actor, menu, map marker and room "+suffix);
            }
            var travelMap=sheets.GetExcelSheet<Lumina.Excel.Sheets.TerritoryTypeTelepo>()!;
            long DistanceTo(uint from,uint to)=>InnStop.Distance(travelMap.GetRowOrDefault(from),travelMap.GetRowOrDefault(to));
            var unlockedInns=InnStop.All.ToDictionary(x=>x.Crystal,x=>x.Crystal==9?0u:200u);
            Test(InnStop.All.All(i=>DistanceTo(i.City,i.City)==0) && DistanceTo(959,819)==long.MaxValue &&
                 InnStop.Choose(148,unlockedInns,true,_=>false,500,z=>DistanceTo(148,z))?.City==132 &&
                 InnStop.Choose(1187,unlockedInns,true,_=>false,500,z=>DistanceTo(1187,z))?.City==1185 &&
                 InnStop.Choose(813,unlockedInns,true,_=>false,500,z=>DistanceTo(813,z))?.City==819 &&
                 InnStop.Choose(148,unlockedInns,true,_=>false,0,z=>DistanceTo(148,z))?.City==130,
                 "inn nearest by client teleport coordinates, distinct relays and free-only limit");
            Dictionary<uint,uint> price=new(){[8]=5,[9]=25,[2]=35};
            Test(InnStop.Choose(132,price,true,_=>false,0,_=>long.MaxValue)?.Crystal==2 &&
                 InnStop.Choose(129,price,true,_=>false,0,_=>long.MaxValue)?.Room==177 &&
                 InnStop.Choose(177,price,true,_=>false,100,_=>long.MaxValue)==null,"inn local city, Limsa network and already inside");
            Test(InnStop.Choose(900,price,false,z=>z==132,100,_=>long.MaxValue)?.Crystal==2 &&
                 InnStop.Choose(900,price,false,z=>z==132,30,_=>long.MaxValue)?.Crystal==9 &&
                 InnStop.Choose(900,price,true,_=>false,30,_=>long.MaxValue)?.Crystal==8 &&
                 InnStop.Choose(900,new Dictionary<uint,uint>(),false,_=>false,30,_=>long.MaxValue)==null,
                 "inn budget, region, unlocked crystals and no network");
            var localDestinations=sheets.GetExcelSheet<Lumina.Excel.Sheets.CraftLeve>()!
                .Where(x=>x.Leve.RowId!=0 && x.Leve.Value.ClassJobCategory.Value.Name.ToString()!="捕鱼人")
                .Select(x=>x.Leve.Value.LevelLevemete.Value.Territory.RowId).Distinct().ToArray();
            Test(localDestinations.All(zone=>crystals.Any(c=>c.Territory.RowId==zone && c.IsAetheryte &&
                !c.Invisible && c.Map.RowId!=0 && markers.GetRow(c.Map.Value.MapMarkerRange)
                    .Any(m=>m.DataType==3 && m.DataKey.RowId==c.RowId))) &&
                crystals.GetRow(41).Territory.RowId==128 && crystals.GetRow(8).Territory.RowId==129 &&
                crystals.GetRow(41).AethernetGroup==crystals.GetRow(8).AethernetGroup,
                "travel CN main crystals for tradecraft recipients and Limsa network");
            var trade=sheets.GetExcelSheet<Lumina.Excel.Sheets.CraftLeve>()!.Where(c=>c.Leve.RowId!=0 &&
                c.Leve.Value.ClassJobCategory.Value.Name.ToString()!="捕鱼人").Select(x=>x.Leve.Value.PlaceNameIssued.RowId).Distinct().ToArray();
            Test(trade.All(place=>issuers.ContainsKey(LeveBatch.Handler(place)) &&
                levels.Count(x=>x.Object.RowId==issuers[LeveBatch.Handler(place)])==1),
                "CN leve handler map covers all crafting issuance locations");
        }
        var peace=gearIndex.Get(20276);
        var takePeace=GearOrder.Create(peace,peace.Uses[0],null,null,[testBag,testSource with{Key="bird"}]);
        {
            var cabGear=gearIndex.Get(24999);
            List<Store> cabScope=[testBag,testSource with{Slots=[Rock(20276),Rock(24999)]}];
            var cabDirect=GearOrder.Create(cabGear,cabGear.Uses.Single(),null,null,cabScope);
            var cabSet=GearOrder.Create(peace,peace.Uses[0],null,null,cabScope);
            var cabList=CabinetBatch.Plan([cabSet,cabDirect,cabSet],cabScope,[]);
            Test(cabList.Lines.Length==2 && cabList.Skipped.Length==1 && cabList.Lines[0]==cabDirect &&
                 cabList.Pickup!.Visits.Count()==1 && cabList.Pickup.Count==2 &&
                 cabList.Pickup.Goal["bag"].OfType<Stack>().Count()==2,"cabinet unique sources and one visit per retainer");
            var afterVenture=new TransferRun(cabList.Pickup!,1,1){Executing=true,UsingPreview=true};
            var received=testBag.Slots.ToArray();
            received[0]=Rock(42);
            var changedRemote=cabScope[1].Slots.Append<Stack?>(null).ToArray();
            var larger=GearOrder.Pickups([cabDirect,cabSet],[testBag,cabScope[1] with{Slots=changedRemote}],5)!;
            var afterRemote=new TransferRun(larger,1,1){Executing=true,UsingPreview=true};
            var remoteReward=changedRemote.ToArray();remoteReward[2]=Rock(42);
            Test(afterRemote.RefreshPickup(testBag.Slots,remoteReward,out _) && afterRemote.Match(testBag.Slots,remoteReward) &&
                 afterRemote.Path.Goal[cabDirect.From.Key][2]==Rock(42),
                "gear pickup continues after unrelated retainer inventory change");
            Test(afterVenture.RefreshPickup(received,cabScope[1].Slots,out _) && afterVenture.Match(received,cabScope[1].Slots) &&
                 afterVenture.Path.Goal["bag"][0]==Rock(42) && afterVenture.Current.Moves.Select(m=>m.To.Slot).SequenceEqual([1,2]),
                "gear pickup relocates empty destinations after a venture reward without touching it");
            var changedSource=cabScope[1].Slots.Reverse().ToArray();
            var noRoom=received.ToArray();Array.Fill(noRoom,Rock(42),0,6);
            var duplicate=received.ToArray();duplicate[2]=cabSet.Item;
            Test(!afterVenture.RefreshPickup(received,changedSource,out _) &&
                 !afterVenture.RefreshPickup(noRoom,cabScope[1].Slots,out _) &&
                 !afterVenture.RefreshPickup(duplicate,cabScope[1].Slots,out _) &&
                 afterVenture.Match(received,cabScope[1].Slots) &&
                 afterVenture.Path.Goal["bag"][0]==Rock(42),
                 "gear pickup rejects changed source, lost opening reserve and duplicate without mutating plan");
            var unrelated=new TransferRun(cabList.Pickup! with{GearIds=null},1,1){Executing=true,UsingPreview=true};
            afterVenture.Index=1;
            Test(!unrelated.RefreshPickup(received,cabScope[1].Slots,out _) &&
                 !afterVenture.RefreshPickup(received,cabScope[1].Slots,out _),
                 "gear pickup cannot refresh ordinary sorting or mid-visit transfers");
            var second=cabSet with{From=new Cell("B",0)};
            var splitPath=GearOrder.Pickups([cabDirect,second],
                [testBag,cabScope[1] with{Slots=[null,cabDirect.Item]},testSource with{Key="B",Slots=[second.Item]}],5)!;
            var splitPickup=new TransferRun(splitPath,1,1){Executing=true,UsingPreview=true};
            splitPickup.Sent(splitPickup.Current.Moves[0],100);
            Test(!splitPickup.RefreshPickup(received,splitPath.Before["A"],out _),
                "gear pickup cannot refresh an unconfirmed request");
            splitPickup.Confirm(500);splitPickup.Visit++;splitPickup.Index=0;
            var nextBag=splitPickup.Expected["bag"].ToArray();nextBag[1]=Rock(42);
            Test(splitPickup.RefreshPickup(nextBag,splitPath.Before["B"],out _) &&
                 splitPickup.Current.Moves.Single().To.Slot==2 && splitPickup.Path.Goal["bag"][0]==cabDirect.Item &&
                 splitPickup.Path.Goal["bag"][1]==Rock(42) && splitPickup.Path.Goal["bag"][2]==second.Item &&
                 splitPickup.Path.Goal["A"].All(s=>s==null) && splitPickup.TotalConfirmed==1,
                 "gear pickup after second bell preserves completed pickup and redirects only remaining item");
            var cabTight=CabinetBatch.Plan([cabSet,cabDirect],[testBag with{Slots=new Stack?[6]},cabScope[1]],[]);
            Test(cabTight.Lines.Single()==cabDirect && cabTight.Skipped.Length==1 &&
                CabinetBatch.Plan([cabDirect with{Item=cabDirect.Item with{Hq=true}}],cabScope,[]).Lines.Length==0,
                "cabinet aggregate space for pickup and full coffer, HQ excluded");
            var cabQueue=new CabinetRun(cabList);
            GearPiece cabSource=new(24999,0,1,false,0,10000,0);
            var cabChest=cabSource with{Id=20276,Slot=2};
            Test(cabQueue.Bind(cabSource) && cabQueue.Bind(cabChest) && !cabQueue.Bind(cabSource with{Slot=4}) &&
                !cabQueue.Allows(cabDirect,GearAction.Open,0,[cabSource],0) && !cabQueue.Allows(cabSet,GearAction.Open,0,[cabChest],0) &&
                cabQueue.Allows(cabDirect,GearAction.Store,0,[cabSource],5) && cabQueue.Advance(false),
                "cabinet direct source authorized before boxes");
            cabQueue.CheckWindow(_=>true);
            Test(!cabQueue.Allows(cabSet,GearAction.Store,0,[cabChest],5) && cabQueue.Allows(cabSet,GearAction.Open,0,[cabChest],0),
                "cabinet authorization binds exact source, order and action");
            var cabPieces=cabSet.Outputs.Select((o,i)=>cabSource with{Id=o.Id,Slot=i}).ToArray();
            cabQueue.Received(cabSet,cabPieces);
            cabQueue.BeginDeposit();
            Test(!cabQueue.Allows(cabSet,GearAction.Open,0,[cabChest],0) && cabQueue.Allows(cabSet,GearAction.Store,0,cabPieces,7) &&
                !cabQueue.Allows(cabSet,GearAction.Store,1,cabPieces[1..],8) && !cabQueue.Allows(cabSet,GearAction.Store,1,cabPieces[2..],7) &&
                cabQueue.Allows(cabSet,GearAction.Store,1,cabPieces[1..],7) && !cabQueue.Advance(false) && cabQueue.Stored==7,
                "cabinet verified remaining pieces and same window, no repeated opening");
            var worn=new CabinetRun(cabList);
            var wornSet=cabPieces.Select((p,i)=>p with{Condition=(ushort)(i==2?28400:30000)}).ToArray();
            Test(worn.Bind(cabSource) && worn.Bind(cabChest) && worn.Advance(false,1) &&
                worn.Stored==0 && worn.Deferred==1 && worn.Current==cabSet,"cabinet worn direct piece leaves next box available");
            worn.CheckWindow(_=>true);
            worn.Received(cabSet,wornSet);
            worn.BeginDeposit();
            Test(worn.Allows(cabSet,GearAction.Store,2,wornSet[2..],7) &&
                 CabinetDurability.NeedsRepair(wornSet[2].Condition) &&
                 worn.Allows(cabSet,GearAction.Store,3,wornSet[3..],7) &&
                 !worn.Advance(false,1) && worn.Stored==5 && worn.Deferred==2,
                 "cabinet worn coffer piece keeps verified suffix and correct stored count");
            Test(CabinetDurability.Rejected("耐久度未满100%的物品无法放入收藏柜中。") &&
                 !CabinetDurability.Rejected("操作失败") &&
                 CabinetDurability.CanDeferRejected(false,wornSet[2],wornSet[2]) &&
                 !CabinetDurability.CanDeferRejected(null,wornSet[2],wornSet[2]) &&
                 !CabinetDurability.CanDeferRejected(false,wornSet[2],wornSet[2] with {Slot=99}) &&
                 !CabinetDurability.CanDeferRejected(false,wornSet[2],null) &&
                 !CabinetDurability.CanDeferRejected(true,wornSet[2],wornSet[2]) &&
                 !CabinetDurability.CanDeferRejected(false,wornSet[0],wornSet[0]),
                 "cabinet durability refusal requires same item and slot plus negative registration");
            var cabSkip=new CabinetRun(cabList);
            Test(cabSkip.Advance(true) && cabSkip.Skipped==1 && cabSkip.Stored==0 && cabSkip.Current==cabSet,
                "cabinet skip registered piece without opening next box early");
        }
        Test(takePeace.Pickup!.Visits.Single().Key=="bird" && takePeace.Outputs.Length==6 &&
            takePeace.Outputs.All(p=>p.Cabinet!=null),"CN cabinet whole set via saddlebag");
        Test(!takePeace.OpenVerified(true,_=>true) && !takePeace.OpenVerified(false,id=>id!=peace.Uses[2].Id) &&
             takePeace.OpenVerified(false,_=>true),"CN gear waits for consumed coffer and all expected rewards");
        Test(!takePeace.StoredVerified(0,null,false) && !takePeace.StoredVerified(0,true,true) &&
             !takePeace.StoredVerified(6,true,false) && takePeace.StoredVerified(5,true,false) &&
             !getKnife.StoredVerified(0,true,false),"CN cabinet requires both slot removal and registered cabinet row");
        Test(!getKnife.HandInVerified(true,false) && !getKnife.HandInVerified(false,true) &&
             getKnife.HandInVerified(false,false) && !takePeace.HandInVerified(false,false),
             "CN leve requires removed equipment and closed task");
        bool BlockedGear(Stack?[] slots)
        {
            try{GearOrder.Create(peace,peace.Uses[0],null,null,[testBag with{Slots=slots}]);return false;}
            catch(InvalidOperationException){return true;}
        }
        Test(BlockedGear([Rock(20276)]) && BlockedGear([Rock(20276),Rock(20276),null,null,null,null,null]) &&
             BlockedGear([Rock(20276) with{Locked=true},null,null,null,null,null]) &&
             !BlockedGear([Rock(20276),null,null,null,null,null]),"CN gear prevents duplicate, locked and insufficient space");
        var gloves=gearIndex.Get(30139);
        var one=GearOrder.Create(gloves,gloves.Uses.First(u=>u.OpeningJob!=null),null,null,
            [testBag with{Slots=[Rock(30139),null]}]);
        Test(one.Outputs.Length==1 && one.Pickup==null,"CN cabinet single job reward in bag");
        {
            var boots=gearIndex.Get(30141);
            var carried=testBag with{Slots=[Rock(30141),null,null,null]};
            var copies=new List<Store>{carried,testSource with{Slots=[Rock(30139)]},
                testSource with{Key="B",Slots=[null,Rock(30139)]},testSource with{Key="C",Slots=[Rock(30139)]}};
            var hands=gloves.Uses.Single(u=>u.OpeningJob=="龙骑士");
            var feet=boots.Uses.Single(u=>u.OpeningJob=="龙骑士");
            var autoHands=GearOrder.Create(gloves,hands,null,null,copies);
            var specific=GearOrder.Create(gloves,hands,null,null,copies,new Cell("B",1));
            var feetOrder=GearOrder.Create(boots,feet,null,null,copies);
            var pair=CabinetBatch.Plan([feetOrder,specific],copies,[],"龙骑士");
            Test(autoHands.From==new Cell("A",0) && specific.From==new Cell("B",1) &&
                pair.Lines.Length==2 && pair.Skipped.Length==0 && pair.Pickup!.Count==1 &&
                pair.Pickup.Visits.Single().Key=="B" && pair.EstimateWaves(3).SequenceEqual([1,1]),
                "cabinet copies three retainers, two DRG coffers, one exact pickup");
            Test(specific.SourceCurrent(copies) && !specific.SourceCurrent([carried,copies[1],copies[3]]) &&
                 !specific.SourceCurrent([carried,copies[1],copies[2] with{Slots=[Rock(30139),null]}]),
                 "cabinet copies never redirect a confirmed warehouse or slot");
            var local=carried with{Slots=[Rock(30141),Rock(30139),null,null]};
            Test(GearOrder.Create(gloves,hands,null,null,[..copies.Skip(1),local]).Pickup==null &&
                 !specific.SourceCurrent([local,..copies.Skip(1)]),
                 "cabinet copies prefer carried box and reject added duplicate before pickup");
            var pairRun=new CabinetRun(pair);
            var firstItem=new GearPiece(30141,0,0,false,0,0,0);
            var otherItem=new GearPiece(30139,0,1,false,0,0,0);
            pairRun.Bind(firstItem);pairRun.Bind(otherItem);
            pairRun.CheckWindow(_=>true);
            pairRun.Received(feetOrder,[firstItem with{Id=feet.Id,Condition=30000}]);
            Test(pairRun.ContinueBox(3,"龙骑士")==specific,"cabinet copies second job box follows the first");
            pairRun.Received(specific,[otherItem with{Id=hands.Id,Condition=30000}]);
            pairRun.BeginDeposit();
            Test(pairRun.Advance(false) && !pairRun.Advance(false) && pairRun.Stored==2,
                 "cabinet copies both rewards verified in one deposit wave");
            {
                List<uint> professions=[hands.Id,gloves.Uses[0].Id,gloves.Uses[1].Id];
                var assigned=CabinetCopies.Assign(gloves,professions,copies,
                    new Dictionary<(uint,uint),Cell>{[(30139,professions[2])]=new("B",1)});
                Test(assigned.Select(o=>o.From.Key).SequenceEqual(["A","C","B"]) &&
                     assigned.Select(o=>o.Target.Id).SequenceEqual(professions) &&
                     assigned.All(o=>o.Outputs.Length==1 && o.Pickup?.Count==1) && items.GetRow(30139).IsUnique,
                     "cabinet series three different jobs bound to separate retainer sources");
                var active=new CabinetRun(CabinetBatch.Plan([assigned[0]],copies,[]));
                active.ScheduleCopies(assigned[1..]);
                bool Refuses(Action operation)
                {
                    try{operation();return false;}
                    catch(InvalidOperationException){return true;}
                }
                Test(Refuses(()=>active.FollowingRound()) &&
                     Refuses(()=>CabinetCopies.Assign(gloves,[hands.Id,hands.Id],copies,new Dictionary<(uint,uint),Cell>())) &&
                     Refuses(()=>CabinetCopies.Assign(gloves,[..professions,gloves.Uses[2].Id],copies,new Dictionary<(uint,uint),Cell>())) &&
                     Refuses(()=>CabinetCopies.Pickup(assigned[1],local.Slots)) &&
                     Refuses(()=>CabinetCopies.Pickup(assigned[1],[null])),
                     "cabinet series blocks overlap, duplicate targets, excess copies, occupied bag and missing scratch");
                for(int i=0;i<3;i++)
                {
                    var seriesOrder=active.Current;
                    var actualBag=carried.Slots.Concat(new Stack?[2]).ToArray();
                    for(int occupiedSlot=0;occupiedSlot<i;occupiedSlot++)actualBag[occupiedSlot+1]=Rock((uint)(770+occupiedSlot));
                    var trip=CabinetCopies.Pickup(seriesOrder,actualBag);
                    var move=trip.Visits.Single().Moves.Single();
                    var boxPiece=new GearPiece(30139,0,move.To.Slot,false,0,0,0);
                    var reward=boxPiece with{Id=professions[i],Condition=30000};
                    Test(active.Round==i+1 && active.RoundCount==3 && seriesOrder==assigned[i] &&
                         move.From==assigned[i].From && move.To.Slot==i+1 && active.Bind(boxPiece) &&
                         !active.Allows(seriesOrder,GearAction.Open,0,[boxPiece],0),
                         $"cabinet series round {i+1} rebuild bag destination and require fresh cabinet read");
                    active.CheckWindow(_=>true);
                    Test(active.Allows(seriesOrder,GearAction.Open,0,[boxPiece],0) &&
                         !active.Allows(assigned[(i+1)%3],GearAction.Open,0,[boxPiece],0),
                         $"cabinet series round {i+1} only chosen job may open");
                    active.Received(seriesOrder,[reward]);
                    Test(Refuses(()=>active.FollowingRound()),$"cabinet series round {i+1} cannot fetch while reward pending");
                    active.BeginDeposit();
                    Test(active.Allows(seriesOrder,GearAction.Store,0,[reward],70) && !active.Advance(false) &&
                         active.Stored==i+1,$"cabinet series round {i+1} confirmed deposit totals");
                    var next=active.FollowingRound();
                    if(i==2)Test(next==null,"cabinet series stops after approved sources");
                    else active=next!;
                }
                var plusBag=CabinetCopies.Assign(gloves,professions,[local,..copies.Skip(1)],new Dictionary<(uint,uint),Cell>());
                Test(plusBag[0].From.Key=="bag" && plusBag[0].Pickup==null &&
                    plusBag[1].From.Key=="A" && plusBag[1].Pickup!.Before["bag"].All(s=>s?.Id!=30139),
                    "cabinet series consume carried box before unique pickups");
                var skipRun=new CabinetRun(CabinetBatch.Plan([assigned[0]],copies,[]));
                skipRun.ScheduleCopies(assigned[1..]);
                skipRun.Advance(true);
                var afterSkip=skipRun.FollowingRound()!;
                Test(afterSkip.Skipped==1 && afterSkip.Stored==0 && afterSkip.Current==assigned[1] &&
                    !afterSkip.Allows(assigned[0],GearAction.Open,0,[firstItem],0),
                    "cabinet series skipped outcome cannot reuse prior approval");
            }
        }
        Test(GearIndex.Candidate(Facts(35676)) && coffer.Box && coffer.ByJob && coffer.Deliverable==4 &&
            knife.OpeningJob=="忍者" && knife.Leves.Any(l=>l.Id==1581 && l.Crafter=="锻铁匠" &&
            l.Level==82 && l.Amount==1 && l.Issuer=="旧萨雷安"),"CN coffer white pewter job vs crafting leve #1581");
        Test(gearIndex.Get(20276) is {Storable:6,Known:6,ByJob:false} && gearIndex.Get(20276).Uses.All(x=>x.Cabinet!=null)
            && gearIndex.Get(30139) is {Storable:17,ByJob:true},"CN cabinet set differs from job-dependent coffer");
        Test(gearIndex.Get(24999).Uses.Single().Cabinet is {Row:629} entry && entry.Category.Contains("敏菲利亚"),
            "CN cabinet uses cabinet row ID and localized category");
        Test(gearIndex.Get(43278).Uses.Single().Leves.Any(l=>l.Id==1707 && l.Level==98 && l.Issuer=="图莱尤拉") &&
            gearIndex.Get(10604).Uses.Single().Leves.Any(l=>l.Id==912 && l.Amount==3 && l.Cost==10) &&
            gearIndex.Get(1825).Uses.Single().Leves.Any(l=>l.Id==49 && l.Rounds==3 && l.Amount==1),
            "CN leve distinguishes large-scale quantities and repeat turn-ins");
        Test(gearIndex.Get(48750) is {Known:11,Uses.Length:0,ByJob:true} && gearIndex.Get(26894) is {Known:7,Uses.Length:0} &&
            gearIndex.Get(52652).Storable==5,"CN coffer Wiki cross-checks for tools, Eden and beastmaster");
        Test(!GearIndex.Candidate(Facts(4552)) && GearIndex.Candidate(Facts(24999)) &&
            GearIndex.Wiki("测试#1").EndsWith("%231"),"CN gear filter and Wiki fragment escaping");
        var hints=items.Where(x=>x.EquipSlotCategory.RowId!=0 || x.ItemAction.Value.Action.RowId is 4647 or 29153)
            .Where(i=>i.Name.ToString()!="" && GearIndex.Candidate(Facts(i.RowId))).Select(i=>gearIndex.Get(i.RowId)).ToArray();
        Test(hints.Where(x=>x.Box).All(a=>a.Uses.Length<=a.Known && a.Uses.All(u=>u.Id!=a.Id)) &&
            hints.Count(x=>x.Box && x.Deliverable>0)>=80 && hints.Count(x=>x.Box && x.Storable>0)>=70,
            $"CN gear catalog {hints.Count(x=>x.Box && x.Known>0)} indexed coffers, {hints.Count(x=>x.Box && x.Deliverable>0)} leve, {hints.Count(x=>x.Box && x.Storable>0)} cabinet");
        {
            var leveExamples=hints.Where(a=>a.Box && a.ByJob && a.Uses.Any(u=>u.OpeningJob!=null &&
                u.Leves.Any(l=>l.Issuer=="旧萨雷安" && l.Amount==1 && l.Rounds==1 && l.Cost==1))).Take(3).ToArray();
            var warehouse=new Store("A","A",leveExamples.Select(x=>(Stack?)Rock(x.Id)).ToArray(),default);
            var issuer=new GearDestination(1037263,"格里格",962,default);
            LeveLine Example(GearAdvice a,bool accepted)
            {
                var output=a.Uses.First(u=>u.OpeningJob!=null && u.Leves.Any(l=>l.Issuer=="旧萨雷安" && l.Amount==1 && l.Rounds==1 && l.Cost==1));
                var l=output.Leves.First(t=>t.Issuer=="旧萨雷安" && t.Amount==1 && t.Rounds==1 && t.Cost==1);
                return new(GearOrder.Create(a,output,l,Delivery(l.Id),[testBag,warehouse]),issuer,accepted);
            }
            var first=Example(leveExamples[0],false);var existing=Example(leveExamples[1],true);var last=Example(leveExamples[2],false);
            if(Comparer<string>.Default.Compare(first.Task.Crafter,last.Task.Crafter)>0)(first,last)=(last,first);
            var list=LeveBatch.Plan([first,existing,last],4,3,962,[testBag,warehouse],[]);
            Test(list.Spend==1 && list.Lines.SequenceEqual([existing,first]) && list.Skipped.Length==1 &&
                list.Pickup is {Count:2,Visits.Count:1} jobs && jobs.Goal["A"][last.Order.From.Slot]==last.Order.Item &&
                jobs.Goal["bag"].Count(x=>x!=null)==2,"CN leve batch reserve, accepted first, one pickup, skipped box untouched");
            var none=LeveBatch.Plan([first,existing],0,0,962,[testBag,warehouse],[]);
            Test(none.Spend==0 && none.Lines.Single()==existing,"CN leve existing task works with zero allowances");
            var limitedPlan=LeveBatch.Plan([first,existing],2,0,962,[testBag with{Slots=new Stack?[2]},warehouse],[]);
            Test(limitedPlan.Lines.Single()==existing && limitedPlan.Skipped.Length==1,"CN leve retains coffer opening headroom");
            var runBatch=new LeveRun(list);
            GearPiece Box(LeveLine line)=>new(line.Order.Item.Id,0,0,false,0,0,0);
            Test(runBatch.Bind(Box(first)) && runBatch.Bind(Box(existing)) &&
                 !runBatch.Bind(Box(last)) && !runBatch.Bind(Box(first) with{Slot=3}),
                 "CN leve refuses changed source slots or unapproved boxes");
            Test(!runBatch.NeedsIssue && !runBatch.CanIssue(4,true) &&
                runBatch.Allows(existing.Order,GearAction.Open,4,true,[Box(existing)]) &&
                runBatch.Complete(existing.Order,false,false) && runBatch.NeedsIssue,
                "CN leve accepted row does not spend again");
            Test(!runBatch.CanIssue(3,false) && !runBatch.CanIssue(4,true) && runBatch.CanIssue(4,false) &&
                 !runBatch.ConfirmIssue(3,false) && !runBatch.ConfirmIssue(4,true) &&
                 !runBatch.Allows(first.Order,GearAction.Open,4,true,[Box(first)]) &&
                 runBatch.ConfirmIssue(3,true) && !runBatch.ConfirmIssue(3,true) && runBatch.Spent==1,
                 "CN leve waits for both allowance debit and exact acceptance, once");
            var reward=Box(first) with{Id=first.Order.Target.Id};
            Test(!runBatch.Allows(first.Order,GearAction.Open,2,true,[Box(first)]) &&
                 !runBatch.Allows(last.Order,GearAction.Open,3,true,[Box(last)]) &&
                 !runBatch.Allows(first.Order,GearAction.HandIn,3,true,[reward with{Hq=true}]) &&
                 !runBatch.Allows(first.Order,GearAction.HandIn,3,true,[Box(first)]) &&
                 !runBatch.Allows(first.Order,GearAction.Store,3,true,[reward]) &&
                 runBatch.Allows(first.Order,GearAction.HandIn,3,true,[reward]) &&
                 !runBatch.Complete(first.Order,false,false) && runBatch.Index==2,
                 "CN leve approval scoped to planned order, quality, amount and destination");
        }
        Stack Rock(uint id)=>new(id,false,1,Facts(id).Limit,prefs.Classify(Facts(id),false));
        var gems=new uint[]{5669,5674,33932,41772}.Select(Rock).ToArray();
        Test(gems.All(x=>Facts(x.Id).Category==58) && gems.Select(x=>Facts(x.Id).Sub).Distinct().Count()>1,
            "CN materia sample spans multiple stats and grades");
        List<Store> scattered=[Make("bag",140,gems[0]),Make("A",8,gems[1]),Make("B",8,gems[2],gems[3]),Make("C",8)];
        var consolidated=Planner.Build(scattered,prefs,i=>i.ToString(),Facts);
        Test(consolidated.Result["B"].OfType<Stack>().Count()==4,"materia affinity chooses largest existing holder with enough space");
        var path=TransferPlanner.Build(scattered,consolidated);
        var replay=Schedule.Copy(path.Before);
        foreach(var step in path.Visits.SelectMany(v=>v.Moves))step.Apply(replay);
        var repeat=scattered.Select(s=>s with{Slots=replay[s.Key]}).ToList();
        Test(consolidated.Result.All(p=>replay[p.Key].SequenceEqual(p.Value)) &&
            TransferPlanner.Build(repeat,Planner.Build(repeat,prefs,i=>i.ToString(),Facts)).Count==0,
            "materia affinity schedule matches preview and stabilizes on a second run");
        var tight=Make("B",3,gems[0],gems[2],gems[3]);
        var enough=Planner.Build([Make("bag",140),Make("A",4,gems[1]),tight],prefs,i=>i.ToString(),Facts);
        Test(enough.Result["A"].OfType<Stack>().Count()==4,"materia affinity prefers a whole family over a nearly fitting home");
        prefs.SetNoBag(gems[1].Id,true,"C");
        var anchor=Planner.Build(scattered,prefs,i=>i.ToString(),Facts);
        Test(anchor.Result["C"].OfType<Stack>().Count()==4,"materia affinity follows a saved destination for an otherwise automatic family");
        prefs.SetNoBag(gems[1].Id,false);
        foreach(var gem in gems)prefs.Routes[gem.Group]="D";
        var spill=Planner.Build([..scattered,Make("D",1,gems[1] with{Id=4552,Locked=true})],prefs,i=>i.ToString(),Facts);
        Test(spill.Result["B"].OfType<Stack>().Count()==4,"materia overflow stays together when category destination is full");
        prefs.Routes.Clear();
        var split=Planner.Build([Make("bag",140),Make("A",1,gems[1]),Make("B",2,gems[0],gems[2]),Make("C",2,gems[3])],prefs,i=>i.ToString(),Facts);
        Test(split.Result["B"].OfType<Stack>().Count()==2 && split.Result["C"].OfType<Stack>().Count()==2,
            "materia affinity uses two warehouses instead of three for oversized family");
        var boxes=new uint[]{30139,45074,43506}.Select(Rock).ToArray();
        var gear=Planner.Build([Make("bag",140),Make("A",8,boxes[0]),Make("B",8,boxes[1],boxes[2])],prefs,i=>i.ToString(),Facts);
        Test(gear.Result["B"].OfType<Stack>().Count()==3,"subtype affinity also consolidates different gear coffers");
    }
    {
        var invitations=items.Where(x=>x.Name.ToString().Contains("请柬")).ToArray();
        foreach(var invite in invitations)
        {
            var pref=new Options();
            pref.Normalize();
            var info=Facts(invite.RowId);
            var item=new Stack(invite.RowId,false,1,info.Limit,pref.Classify(info,false),Unique:info.Unique);
            pref.Routes[item.Group]="bag";
            List<Store> sample=[Make("bag",140,item),Make("A",175),Make("bird",70)];
            var output=Deposits.Build(sample,pref,i=>Facts(i).Name,[new DepositPick(0,new(0,0),item)],
                new Dictionary<Cell,Stack>(),Facts);
            var moves=TransferPlanner.Forecast(sample,output);
            Test(moves.Goal["bag"].All(x=>x==null) && moves.Goal["A"].Contains(item) &&
                moves.Count==1,$"CN picked {info.Name} #{item.Id} overrides category");
        }
    }
    {
        var prefs=new Options();
        prefs.Normalize();
        prefs.Routes[12]="A";
        Stack Row(uint id)
        {
            var info=Facts(id);
            return new(id,false,1,info.Limit,prefs.Classify(info,false),Unique:info.Unique);
        }
        var boxSub=Facts(30139).Sub;
        bool Box(Stack? s)=>s!=null && Facts(s.Id).Sub==boxSub;
        bool Together(Stack?[] slots,int n)
        {
            int first=Array.FindIndex(slots,Box);
            return first>=0 && slots.Count(Box)==n && slots.Skip(first).Take(n).All(Box);
        }
        var emptyBag=Make("bag",140);
        var three=Make("A",3,Row(30139),Row(15110),Row(45074));
        Test(three.Slots.All(x=>x?.Group==12) && !Box(three.Slots[1]),"coffers and exchange items share a route");
        var layout=Planner.Build([emptyBag,three],prefs,i=>i.ToString(),Facts);
        Test(Together(layout.Result["A"],2),"two gear coffers separated by an exchange item must be adjacent in a full retainer");
        var duplicateBox=Make("bag",140,Row(30139));
        var full=Make("A",175);
        for(int i=0;i<175;i++)full.Slots[i]=Row((uint)(i%2==0?8214:15110)) with{Count=999};
        full.Slots[28]=Row(30139);
        full.Slots[79]=Row(45074);
        full.Slots[96]=Row(43506);
        full.Slots[123]=Row(38394);
        full.Slots[140]=Row(49742);
        full.Slots[148]=Row(49743);
        full.Slots[168]=Row(48750);
        full.Slots[174]=Row(5111) with{Locked=true};
        var arranged=Planner.Build([duplicateBox,full],prefs,i=>i.ToString(),Facts);
        var placed=arranged.Result["A"];
        Test(Together(placed,7) && placed[174]==full.Slots[174] && placed.All(x=>x!=null) &&
            arranged.Result["bag"].SequenceEqual(duplicateBox.Slots),"full 175 slots: repeated unique can move inside its owner, protected cells stay fixed");
        var route=TransferPlanner.Build([duplicateBox,full],arranged);
        Test(route.Count>0 && route.Visits.SelectMany(v=>v.Moves).All(m=>m.From.Key=="A" && m.To.Key=="A"),
            "full retainer groups boxes with local swaps only");
        var again=full with{Slots=placed};
        Test(TransferPlanner.Build([duplicateBox,again],Planner.Build([duplicateBox,again],prefs,i=>i.ToString(),Facts)).Count==0,
            "regrouping a sorted retainer is a no-op");
        Test(Facts(30139).BoxLevel==480 && Facts(49743).BoxLevel==790 && Facts(48750).BoxLevel==int.MaxValue &&
            placed.Where(Box).Select(x=>x!.Id).SequenceEqual(new uint[]{30139,38394,43506,45074,49742,49743,48750}),
            "coffers sort by contained item level, matching tier by ID, ungraded boxes last");
        var remote=full with{Slots=full.Slots.ToArray()};
        remote.Slots[32]=Row(15110) with{Count=3};
        remote.Slots[33]=Row(15110) with{Count=10};
        prefs.Routes[12]="D";
        var inPlace=Planner.RetainerOnly(duplicateBox,remote,prefs,Facts);
        var inPlaceMoves=TransferPlanner.Build([duplicateBox,remote],inPlace);
        Test(inPlace.Result["bag"].SequenceEqual(duplicateBox.Slots) && Together(inPlace.Result["A"],7) &&
            inPlaceMoves.Visits.SelectMany(v=>v.Moves).All(m=>m.From.Key=="A" && m.To.Key=="A" && !m.Merging && m.Split==0),
            "retainer-only groups overflow boxes and leaves partial stacks and other inventories untouched");
        Test(Together(Planner.BagOnly(three.Slots,prefs,Facts).Result["bag"],2),
            "bag-only also separates exchange items from boxes");
        var single=remote with{Slots=inPlace.Result["A"]};
        Test(TransferPlanner.Build([duplicateBox,single],Planner.RetainerOnly(duplicateBox,single,prefs,Facts)).Count==0,
            "local retainer sort is stable on repeat");
    }
    {
        var prefs=new Options();
        prefs.Normalize();
        int bagGroup=prefs.AddClass(new(){Name="药品"},"bag");
        int metals=prefs.AddClass(new(){Name="金属"},"A");
        int cloth=prefs.AddClass(new(){Name="布料"},"B");
        int wood=prefs.AddClass(new(){Name="木材"},"C");
        int stones=prefs.AddClass(new(){Name="魔晶石"},"D");
        int paint=prefs.AddClass(new(){Name="染料"},"bird");
        Stack S(uint id,int group,bool hq=false)
        {
            var info=Facts(id);
            return new(id,hq,1,info.Limit,group);
        }
        List<Store> mixed=[
            Make("bag",140,S(4556,bagGroup),S(4552,bagGroup),S(4555,bagGroup),S(5071,metals)),
            Make("A",175,S(5057,metals),S(5081,metals),S(5056,metals),S(4551,bagGroup)),
            Make("B",175,S(5334,cloth),S(5324,cloth),S(5333,cloth),S(5325,cloth),S(5334,cloth,true)),
            Make("C",175,S(5399,wood),S(5380,wood),S(5396,wood),S(5361,wood)),
            Make("D",175,S(41772,stones),S(5674,stones),S(5669,stones),S(33932,stones)),
            Make("bird",70,S(5814,paint),S(5729,paint),S(5815,paint),S(5730,paint))];
        var sorted=Planner.Build(mixed,prefs,i=>i.ToString(),Facts);
        var schedule=TransferPlanner.Build(mixed,sorted);
        var replay=Schedule.Copy(schedule.Before);
        foreach(var op in schedule.Visits.SelectMany(v=>v.Moves))op.Apply(replay);
        foreach(var store in mixed)
        {
            var result=replay[store.Key];
            var occupied=result.OfType<Stack>().ToArray();
            var subs=occupied.Select(x=>Facts(x.Id).Sub).ToArray();
            Test(subs.All(x=>x!=0) && subs.Distinct().Count()>=2 &&
                subs.Distinct().All(x=>Array.LastIndexOf(subs,x)-Array.IndexOf(subs,x)+1==subs.Count(s=>s==x)) &&
                result.SequenceEqual(sorted.Result[store.Key]),"one cross-sort groups every subtype in "+store.Key);
        }
        Test(schedule.Visits.SelectMany(v=>v.Moves).Count(m=>m.From.Key!=m.To.Key)==2 &&
            new[]{"B","C","D","bird"}.All(k=>schedule.Visits.Any(v=>v.Key==k && v.Moves.Any(m=>m.From.Key==k && m.To.Key==k))),
            "unchanged ownership still schedules local sorting in each unsorted store");
        Test(replay["D"].OfType<Stack>().Where(x=>x.Id!=5674).Select(x=>x.Id).SequenceEqual(new uint[]{5669,33932,41772}),
            "materia is grouped by stat then tier");
        Test(Math.Abs(Array.FindIndex(replay["B"],x=>x is {Id:5334,Hq:true})-Array.FindIndex(replay["B"],x=>x is {Id:5334,Hq:false}))==1,
            "same item HQ/NQ adjacent in retainer");
        var again=mixed.Select(s=>s with{Slots=replay[s.Key]}).ToList();
        Test(TransferPlanner.Build(again,Planner.Build(again,prefs,i=>i.ToString(),Facts)).Count==0,
            "second cross-sort of all six inventories needs zero steps");
        List<Store> tight=[Make("bag",2,S(5056,metals)),Make("A",2,S(5081,metals),S(5057,metals))];
        var reranked=Planner.Build(tight,prefs,i=>i.ToString(),Facts);
        Test(reranked.Result["bag"][0]?.Id==5056 && reranked.Result["A"][0]?.Id==5057 &&
            TransferPlanner.Build(tight,reranked).Visits.SelectMany(v=>v.Moves).All(m=>m.From.Key==m.To.Key),
            "reordering a full destination should not expel same priority items");
    }
    {
        var ruleset=new Options();
        ruleset.Normalize();
        int GroupOf(uint id,bool hq=false)=>ruleset.Classify(Facts(id),hq);
        Stack Piece(uint id)=>new(id,false,1,Facts(id).Limit,GroupOf(id),false,Facts(id).Unique);
        Test(Facts(8752).Sub==181 && Facts(17591).Sub==182 && GroupOf(8752)==15 && GroupOf(17591,true)==15 &&
            GroupOf(29744)!=15 && Facts(29744).Sub==183 && Facts(29788).Sub==184 && GroupOf(4776)==6,
            "CN big fish and living legends separated from ocean fishing and culinary ingredients");
        Test(GroupOf(6162)==16 && GroupOf(9511,true)==16 && GroupOf(26532)==16 && GroupOf(12925)==16 &&
            Facts(6162).Sub==190 && Facts(9511).Sub==191 && Facts(12925).Sub==Facts(26532).Sub &&
            GroupOf(28765)==13 && GroupOf(22616)==13 && GroupOf(5056)==1 && GroupOf(5380)==5 && GroupOf(5124)==11,
            "CN boss, relic, workshop and quest items leave generic materials without moving common supplies");
        Test(Facts(52299).Ultimate && !Facts(52321).Ultimate && !Facts(24039).Ultimate && !Facts(12117).Ultimate &&
            !Facts(30139).Ultimate && Facts(30139).GearBox && Facts(52321).Sub!=172,
            "CN Kefka weapon via totem, not the totem, relic, replica or coffer");
        Test(Facts(38083).Sub==173 && Facts(26937).Sub==173 && Facts(27015).Sub==174 &&
            Facts(2955).Sub==175 && Facts(20819).Sub==176 && Facts(4190).Sub==177 && Facts(1671).Sub==178 &&
            Facts(1678).Sub==180 && Facts(13790).Sub==179,
            "CN savage, normal, alliance, dungeon, trials and original vs crafted replica");
        Test(Facts(49504).Sub==207 && Facts(49581).Sub==207 && Facts(16152).Sub==208 && Facts(12280).Sub==209 &&
            Facts(11958).Sub==210 && Facts(8460).Sub==211 && Facts(44796).Sub==212 && Facts(2307).Sub==213,
            "CN virtual currencies, deep dungeon, PvP, scrip, hunt, augmented craft and MGP");
        var selected=ruleset.AddClass(new(){Name="副本装备",Preset=false,Subs=[173,176]},"A");
        Test(GroupOf(38083)==selected && GroupOf(38101)==selected && GroupOf(20819)==selected && GroupOf(27015)!=selected,
            "two selected origins cover weapons and armor while excluding normal raid counterparts");
        var input=new List<Store>{Make("bag",140,Piece(38101),Piece(20819)),Make("A",20,Piece(20820)),Make("B",20,Piece(38083))};
        var sortedGear=Planner.Build(input,ruleset,i=>i.ToString(),Facts);
        Test(sortedGear.Result["A"].OfType<Stack>().Select(x=>Facts(x.Id).Sub).SequenceEqual(new[]{173,173,176,176}),
            "cross-sort keeps sources adjacent ahead of equipment slot, including multiple head pieces");
        ruleset.AssignItem(20819,2);
        ruleset.ExcludeItem(38101,selected);
        int plate=ruleset.AddClass(new(){Name="原板材",Subs=[75]},"B");
        ruleset=JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(ruleset))!;
        ruleset.Normalize();
        Test(GroupOf(20819)==2 && GroupOf(38101)!=selected && GroupOf(38083)==selected && GroupOf(26532)==plate &&
            ruleset.Routes[selected]=="A" && Facts(26532).Sub==194,
            "saved origins, exception, exclusion, destination and explicit legacy material form survive reload");
        var keys=Groups.Subtypes.Select(s=>s.Id).ToHashSet();
        Test(keys.Count==Groups.Subtypes.Length && masks.Length%Groups.RowSize==0 &&
            Enumerable.Range(0,masks.Length/Groups.RowSize).All(i=>{
                var entry=ItemFacts.Lookup(masks,(uint)i);
                return (entry.Sub==0 || keys.Contains(entry.Sub)) && (entry.Form==0 || keys.Contains(entry.Form));
            }),"all CN index rows have valid primary and secondary subtypes");
    }
    var o=JsonSerializer.Deserialize<Options>("""{"Priority":[2,1,2],"Routes":{"2":"A"},"Rules":{"4552":{"Amount":99}}}""")!;
    o.Normalize();
    Test(o.Priority.Count==Groups.Names.Length-1 && o.Priority[0]==2 && o.Rules[4552].Amount==99 && o.Routes[2]=="A",
        "legacy priority, favorites and routes preserved");
    var normal=Facts(1601);var replica=Facts(12117);var dye=Facts(13114);var shop=Facts(16593);
    Test(replica.Glamour && !normal.Glamour && normal.Weapon && !shop.Weapon,"replica vs starter weapon");
    Test(dye.Dye && !Facts(5728).Dye && !Facts(5159).Dye,"finished dye excludes solvent and stones");
    Test(shop.Shop && Groups.ShopClothes.All(id=>Facts(id).Shop) && !normal.Shop && !dye.Shop,"all shop indices match CN clothing slots");
    var glam=o.AddClass(new(){Name="染剂与幻化武器",Dyes=true,Glamour=true},"bird");
    var clothing=o.AddClass(new(){Name="商城服装候选",Shop=true},"A");
    Test(o.Classify(Facts(24039),false)!=glam && o.Classify(Facts(22883),false)!=glam,
        "combat weapons require opt-in");
    o.Classes[glam].Purple=true;
    Test(o.Classify(Facts(24039),false)==glam && o.Classify(Facts(22883),false)!=glam,"purple weapons separately selectable");
    o.Classes[glam].Purple=false;o.Classes[glam].Ultimate=true;
    Test(o.Classify(Facts(22883),false)==glam && o.Classify(Facts(20959),false)==glam
        && o.Classify(Facts(24039),false)!=glam,"ultimate swords and shields by series");
    o.Classes[glam].Ultimate=false;
    Test(o.Classify(shop,false)==clothing && o.Classify(dye,false)==glam && o.Classify(replica,false)==glam
        && o.Classify(normal,false)!=glam,"custom groups override built-in fallback by priority");
    o.AssignItem(normal.Id,glam);
    o=JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(o))!;o.Normalize();
    Test(o.Classify(normal,false)==glam && o.Routes[glam]=="bird" && o.Classes[glam].Name=="染剂与幻化武器",
        "custom rules and user weapon list persist");
    Stack Classified(ItemFacts f)=>new(f.Id,false,1,f.Limit,o.Classify(f,false),false,f.Unique);
    List<Store> inventory=[new("bag","bag",[Classified(dye),Classified(replica),null,null],DateTime.Now),
        new("bird","bird",[Classified(normal),null,null,null],DateTime.Now)];
    var plan=Planner.Build(inventory,o,i=>Facts(i).Name,Facts);
    Test(plan.Result["bird"].Take(2).All(x=>x!=null && Facts(x.Id).Weapon) && plan.Result["bird"][2]?.Id==dye.Id &&
        TransferPlanner.Build(inventory,plan).Count>0,"saddlebag placement keeps weapons together then dyes");
    o.ExcludeItem(replica.Id,glam);
    Test(o.Classify(replica,false)!=glam && o.Classify(replica,false)!=0,"exclusion falls back to original preset");
    var stone=Facts(5159);
    var quartz=o.AddClass(new(){Subs=[stone.Sub],Grade=1,Contains="石英",Without="乌黑"},"B");
    Test(stone.Sub!=0 && o.Classify(stone,true)==quartz && o.Classify(stone,false)!=quartz &&
        o.Classify(Facts(5166),true)!=quartz,"subcategory plus multiple filters");
    o.RemoveClass(glam);
    Test(!o.Priority.Contains(glam) && !o.ItemGroups.ContainsKey(normal.Id) &&
         !o.Routes.ContainsKey(glam) && o.Classify(dye,false)==7,"delete custom group releases overrides and restores dye");
    var scale=items.GetRow(22599);
    {
        var prefs=new Options();prefs.Normalize();
        var kit=prefs.AddClass(new(){Name="染剂与幻化武器",Dyes=true,Glamour=true},"bird");
        var reload=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(Newtonsoft.Json.JsonConvert.SerializeObject(prefs))!;
        reload.Normalize();
        Test(reload.Priority.SequenceEqual(prefs.Priority) && reload.Classify(dye,false)==kit,
            $"Dalamud config retains priority over preset 7 after reload, first={reload.Priority[0]} dye group={reload.Classify(dye,false)}");
        prefs.Priority.Remove(kit);prefs.Priority.Insert(1,kit);
        prefs.Routes[1]="A";
        Stack Mineral(uint i)=>new(i,false,1,999,1);
        var dyes=new Stack(dye.Id,false,2,dye.Limit,prefs.Classify(dye,false));
        List<Store> src=[new("bag","背包",[Mineral(5111),Mineral(5112),null,null],DateTime.Now),
            new("A","雇员",[Mineral(5113)],DateTime.Now),new("bird","鸟包",[dyes,null],DateTime.Now)];
        var organized=Planner.Build(src,prefs,i=>Facts(i).Name,Facts);
        Test(organized.Result["bird"][0]==dyes && organized.Result["bird"][1]==null,
            "dedicated saddlebag: routed dye gets priority over overflow, spare slot stays free when bag has room");
        var picks=items.Where(x=>Groups.Weapons.Contains((int)x.ItemUICategory.RowId) && x.EquipSlotCategory.RowId!=0)
            .Take(19).Select(x=>x.RowId).ToArray();
        foreach(var id in picks)reload.AssignItem(id,kit);
        reload=Newtonsoft.Json.JsonConvert.DeserializeObject<Options>(Newtonsoft.Json.JsonConvert.SerializeObject(reload))!;
        reload.Normalize();
        Stack?[] Rows(IEnumerable<uint> ids)=>ids.Select(i=>new Stack(i,false,1,Facts(i).Limit,reload.Classify(Facts(i),false))).ToArray();
        var paints=items.Where(x=>x.ItemUICategory.RowId==55 && Facts(x.RowId).Dye).Take(56).Select(x=>x.RowId);
        List<Store> six=[new("bag","bag",new Stack?[140],DateTime.Now),new("A","A",Rows(picks),DateTime.Now),
            new("B","B",new Stack?[175],DateTime.Now),new("C","C",new Stack?[175],DateTime.Now),
            new("D","D",Rows(paints),DateTime.Now),new("bird","bird",new Stack?[70],DateTime.Now)];
        var preview=Planner.Build(six,reload,i=>Facts(i).Name,Facts);
        Test(preview.Result["bird"].Take(19).All(x=>x!=null && picks.Contains(x.Id)) &&
            preview.Result["bird"].Skip(19).All(x=>x!=null && Facts(x.Id).Dye) &&
            preview.Result.Values.Sum(a=>a.Count(x=>x?.Group==kit))==75,
            "after reload all 19 assigned weapons precede 51 dyes, five dyes remain outside saddlebag");
        Test(TransferPlanner.Build(six,preview).Count>0,"six-store restoration can be rehearsed via bag");
    }
    Test(scale.Name.ToString()=="火龙的鳞" && scale.StackSize>=45 && !scale.IsUnique,"CN dragon scale #22599 supports 10+35");
    Test(items.Any(item=>item.IsUnique && item.StackSize==1) && !items.GetRow(4552).IsUnique,
        "CN item sheet distinguishes unique items from stackable potions");
    var text=sheets.GetExcelSheet<Lumina.Excel.Sheets.Addon>()??throw new InvalidOperationException("Addon sheet unavailable");
    foreach(uint row in new uint[]{2378,2379,2380,2381,2383})
        Console.WriteLine($"Addon {row}   {text.GetRow(row).Text}");
    string[] names=["金币管理　[现保管金币：100]","道具管理　[现使用栏位：139/175]","让雇员返回"];
    Test(RetainerTour.MenuIndex(names,text.GetRow(2378).Text.ToString())==1 &&
         RetainerTour.MenuIndex(names,text.GetRow(2383).Text.ToString())==2,"live CN sheet labels match simulated menus");
    string sellLabel=text.GetRow(2380).Text.ToString();
    string[] saleOptions=["出售（雇员所持物品）","出售（玩家所持物品）　[现使用栏位：1/20]","让雇员返回"];
    Test(RetainerTour.MenuIndex(saleOptions,sellLabel)==1 &&
         RetainerTour.MenuIndex(saleOptions,text.GetRow(2381).Text.ToString())==0 &&
         RetainerTour.MenuIndex([saleOptions[0]],sellLabel)==-1 &&
         RetainerTour.MenuIndex([..saleOptions,saleOptions[1]],sellLabel)==-1,
         "Market listing distinguishes CN player and retainer sale options and rejects ambiguous labels");
}
