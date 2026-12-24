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
        Action<object> save=o=>copy=o;
        Action<Exception> fail=ex=>throw ex;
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
        }
        target.Unload();
    }
}
