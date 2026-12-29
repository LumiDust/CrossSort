using System.Reflection;
using System.Runtime.Loader;

internal static class ArtisanContract
{
    internal static void Run(Assembly cross,string host,Action<bool,string> test)
    {
        var file=Environment.GetEnvironmentVariable("ARTISAN_CONTRACT_DLL");
        if(string.IsNullOrEmpty(file))return;
        var target=new AssemblyLoadContext("test-artisan",true);
        target.Resolving+=(_,name)=>{
            var local=Path.Combine(Path.GetDirectoryName(file)!,name.Name+".dll");
            var path=File.Exists(local)?local:Path.Combine(host,name.Name+".dll");
            return File.Exists(path)?target.LoadFromAssemblyPath(path):null;
        };
        var a=target.LoadFromAssemblyPath(file);
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var entry=cross.GetType("CrossSort.ArtisanEntry",true)!;
        var list=a.GetType("Artisan.CraftingLists.NewCraftingList",true)!;
        var original=Activator.CreateInstance(list)!;
        var preflight=a.GetType("Artisan.CraftingLists.ListPlan",true)!.GetMethod("Examine")!;
        var gap=preflight.ReturnType.GetProperty("Gaps")!.PropertyType.GenericTypeArguments.Single();
        test(gap.GetProperty("Short")?.PropertyType==typeof(int) &&
            gap.GetProperty("Item")?.PropertyType.GetProperty("RowId")?.PropertyType==typeof(uint),
            "Artisan installed reported deficits are item IDs and missing quantities");
        list.GetProperty("ID")!.SetValue(original,991);
        object Add(uint id,int count,bool skip)
        {
            var row=Activator.CreateInstance(a.GetType("Artisan.CraftingLists.ListItem",true)!)!;
            row.GetType().GetProperty("ID")!.SetValue(row,id);
            row.GetType().GetProperty("Quantity")!.SetValue(row,count);
            var options=row.GetType().GetProperty("ListItemOptions")!.GetValue(row)!;
            options.GetType().GetProperty("Skipping")!.SetValue(options,skip);
            ((System.Collections.IList)list.GetProperty("Recipes")!.GetValue(original)!).Add(row);
            return row;
        }
        var active=Add(324,4,false);
        Add(325,22,true);
        var start=a.GetType("Artisan.UI.ListPreflightWindow",true)!.GetMethod("Start",[list])!;
        int calls=0;
        object? job=null;
        Func<object,bool> save=value=>{calls++;job=value;return true;};
        Action<Exception> fail=e=>throw e;
        for(int i=0;i<2;i++)
        {
            using var bridge=(IDisposable)Activator.CreateInstance(entry,flags,null,[a,save,fail],null)!;
            bool started=(bool)start.Invoke(null,[original])!;
            test(!started && job!=null && calls==i+1,"Artisan installed UI start held exactly once "+i);
            var rows=((uint,int,bool)[])job!.GetType().GetProperty("Rows")!.GetValue(job)!;
            test(rows.Length==1 && rows[0]==(324u,4,false),"Artisan installed skipped rows ignored");
            var validate=job.GetType().GetMethod("Validate",flags)!;
            validate.Invoke(job,null);
            active.GetType().GetProperty("Quantity")!.SetValue(active,10);
            bool changed=false;
            try{validate.Invoke(job,null);}catch(TargetInvocationException ex) when(ex.InnerException is InvalidOperationException){changed=true;}
            test(changed,"Artisan installed list changes stop handoff");
            active.GetType().GetProperty("Quantity")!.SetValue(active,4);
        }
        BridgeContract.CheckReader(cross,a,test);
        target.Unload();
    }
}
