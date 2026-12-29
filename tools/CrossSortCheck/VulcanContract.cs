using System.Reflection;
using System.Runtime.Loader;

// In a separate test process, no game services and no inventory or crafting actions.
internal static class VulcanContract
{
    internal static void Run(Assembly cross,string host,Action<bool,string> test)
    {
        var file=Environment.GetEnvironmentVariable("VULCAN_CONTRACT_DLL");
        if(string.IsNullOrEmpty(file))return;
        var target=new AssemblyLoadContext("test-gbr",true);
        target.Resolving+=(_,name)=>{
            var local=Path.Combine(Path.GetDirectoryName(file)!,name.Name+".dll");
            var path=File.Exists(local)?local:Path.Combine(host,name.Name+".dll");
            return File.Exists(path)?target.LoadFromAssemblyPath(path):null;
        };
        var gbr=target.LoadFromAssemblyPath(file);
        var entry=cross.GetType("CrossSort.VulcanEntry",true)!;
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        object? copy=null;
        Func<object,bool> save=o=>{copy=o;return true;};
        int errors=0;
        Action<Exception> fail=ex=>errors++;
        var list=gbr.GetType("GatherBuddy.Crafting.CraftingListDefinition",true)!;
        var original=Activator.CreateInstance(list)!;
        list.GetProperty("ID")!.SetValue(original,112);
        list.GetProperty("RetainerRestock")!.SetValue(original,true);
        list.GetProperty("SkipIfEnough")!.SetValue(original,true);
        list.GetProperty("Name")!.SetValue(original,"test");
        var start=gbr.GetType("GatherBuddy.Gui.VulcanWindow",true)!.GetMethod("StartCraftingList")!;
        for(int i=0;i<2;i++)
        {
            using var adapter=(IDisposable)Activator.CreateInstance(entry,flags,null,[gbr,save,fail],null)!;
            // Browser buttons create a temporary plan and send it straight to the bridge.
            // Never enter the live queue or initialise game services in this test process.
            var window=start.DeclaringType!;
            var create=window.GetMethod("CreateBrowserExecutionPlan",BindingFlags.NonPublic|BindingFlags.Static)!;
            var bridge=gbr.GetType("GatherBuddy.Crafting.CraftingGatherBridge",true)!.GetMethod("StartQueueCraftAndGather")!;
            var harmony=cross.GetReferencedAssemblies().Single(n=>n.Name=="0Harmony");
            var patches=AssemblyLoadContext.GetLoadContext(cross)!.LoadFromAssemblyName(harmony)
                .GetType("HarmonyLib.Harmony",true)!.GetMethod("GetPatchInfo")!;
            test(patches.Invoke(null,[create])!=null && patches.Invoke(null,[bridge])!=null,
                "Vulcan recipe browser normal/quick queue must pass through pickup before crafting");
            var temporary=Activator.CreateInstance(list)!;
            list.GetProperty("ID")!.SetValue(temporary,-1);
            list.GetProperty("RetainerRestock")!.SetValue(temporary,true);
            list.GetProperty("SkipFinalIfEnough")!.SetValue(temporary,false);
            list.GetMethod("AddRecipe")!.Invoke(temporary,[5616u,20]);
            var row=((System.Collections.IList)list.GetProperty("Recipes")!.GetValue(temporary)!)[0]!;
            var mode=row.GetType().GetProperty("Options")!;
            var options=Activator.CreateInstance(mode.PropertyType)!;
            mode.PropertyType.GetProperty("NQOnly")!.SetValue(options,i==1);
            mode.SetValue(row,options);
            row.GetType().GetProperty("IsOriginalRecipe")!.SetValue(row,true);
            var planType=create.ReturnType;
            var browser=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(planType);
            planType.GetField("_planningSnapshot",flags)!.SetValue(browser,temporary);
            copy=null;
            var hook=cross.GetType("CrossSort.VulcanBrowser",true)!;
            hook.GetMethod("Remember",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[browser]);
            var before=hook.GetMethod("BeforeQueue",BindingFlags.NonPublic|BindingFlags.Static)!;
            test((bool)before.Invoke(null,[new object(),null,null])! && copy==null,"Unrelated Vulcan queues pass through");
            bridge.Invoke(null,[browser,null,null]);
            test(copy!=null && (uint)copy.GetType().GetProperty("Recipe")!.GetValue(copy)! == 5616u &&
                (int)copy.GetType().GetProperty("Times")!.GetValue(copy)! == 20 &&
                (bool)copy.GetType().GetProperty("Quick")!.GetValue(copy)! == (i==1) &&
                (bool)before.Invoke(null,[browser,null,null])!, "Vulcan browser #5616 keeps 20 crafts exactly once, quick="+(i==1));
            var snapshot=copy?.GetType().GetProperty("Snapshot")?.GetValue(copy);
            test(snapshot!=null && !(bool)list.GetProperty("RetainerRestock")!.GetValue(snapshot)! &&
                !(bool)list.GetProperty("SkipFinalIfEnough")!.GetValue(snapshot)! &&
                (bool)list.GetProperty("RetainerRestock")!.GetValue(temporary)!,
                "Vulcan browser keeps the requested crafts regardless of held outputs, suppresses duplicate pickup");
            copy=null;
            start.Invoke(null,[original]);
            test(copy!=null && !ReferenceEquals(copy,original) && (bool)list.GetProperty("RetainerRestock")!.GetValue(original)! &&
                !(bool)list.GetProperty("RetainerRestock")!.GetValue(copy)! && (bool)list.GetProperty("SkipIfEnough")!.GetValue(copy)!,
                "Vulcan installed CN native Start, isolated snapshot and reattachment "+i);
            var source=CrossSort.NativeStock.ResolveVulcan(copy!,_=>null);
            test(source.First==null && source.Raw.Count==0,"Vulcan installed empty snapshot is a no-op");
            var plan=list.GetMethod("CreatePlan")!.Invoke(copy,[false])!;
            var line=plan.GetType().GetProperty("Recipes")!.PropertyType.GetGenericArguments()[0];
            test(line.GetProperty("RecipeId")?.PropertyType==typeof(uint) && line.GetProperty("IsOriginalRecipe")?.PropertyType==typeof(bool),
                "Vulcan installed recipe identity and original flags");
            test(plan.GetType().GetProperty("IngredientDemands")!=null && plan.GetType().GetProperty("Precrafts")!=null,
                "Vulcan installed CN plan metadata");
            // A new partner version might supply a different snapshot. Inspect the decision
            // without entering the game's queue when the original should run.
            copy=null;
            planType.GetField("_planningSnapshot",flags)!.SetValue(browser,null);
            hook.GetMethod("Remember",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,[browser]);
            test((bool)before.Invoke(null,[browser,null,null])! && copy==null && errors==i+1,
                "Vulcan incompatible browser snapshot leaves original start available");
        }
        BridgeContract.CheckReader(cross,gbr,test);
        target.Unload();
    }
}
