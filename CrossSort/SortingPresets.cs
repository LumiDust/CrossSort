using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrossSort;

// These are the only settings that can cross characters. Storage references
// are positions in the full in-game roster. 0 = inventory, -1 = saddlebag.
internal sealed record PresetGroup(int Id,ClassRule Rule,int[] Targets,RouteMode Mode,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int[]? Avoid=null,
    [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool? AutoFollow=null);
internal sealed record PresetBag(Dictionary<uint,Rule> Keep,HashSet<uint> NoBag,
    Dictionary<uint,int> Preferred,HashSet<uint> Handy,Dictionary<uint,int>? Homes=null);
internal sealed record PresetFile(string Format,int Version,List<PresetGroup> Groups,
    Dictionary<uint,int> Items,int[] Strict,bool KeepSpace,PresetBag? Bag);
internal sealed record PresetReview(Options Result,bool Bag,int[] Missing,string[] Roster);

internal static class SortingPresets
{
    internal const int MaxBytes=2*1024*1024;
    private static readonly JsonSerializerOptions Json=new()
    {
        WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,MaxDepth=14,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,AllowDuplicateProperties=false,
        RespectRequiredConstructorParameters=true,RespectNullableAnnotations=true
    };
    private static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidDataException(message);
    }

    // Order the initial list by purpose. Existing saved orders are left intact.
    internal static readonly int[] Order=[2,3,4,7,12,23,1,10,11,16,20,22,26,5,6,17,18,13,15,19,8,9,21,24,25,14];
    internal static int Home(int group,int count)
    {
        // Extra retainers split off full families, not individual stacks.
        if(count>=10 && group==12)return 9;
        if(count>=9 && group==3)return 8;
        if(count>=8 && group is 5 or 13)return 7;
        if(count>=7 && group is 15 or 19 or 24)return 6;
        if(count>=6 && group is 16 or 22 or 23)return 5;
        if(count>=5 && group==8)return 4;
        if(count==1)return 0;
        if(count==2)return group is 2 or 3 or 4 or 7 or 8 or 9 or 12 or 23 or 25?0:1;
        if(count==3)return group is 2 or 3 or 4 or 7 or 12 or 23?0:
            group is 1 or 5 or 10 or 11 or 13 or 16 or 20 or 22 or 26?1:2;
        return group switch {12=>0,15=>2,16=>1,_=>Groups.Defaults[group] switch {"A"=>0,"B"=>1,"C"=>2,_=>3}};
    }
    internal static bool Initialize(Options settings,string[] selected,bool force=false)
    {
        if(!force && !settings.PendingLayout)return false;
        if(selected.Length==0)return false;
        bool tree=InitialGroups.HasTree(settings);
        foreach(int id in settings.Priority.Where(i=>InitialGroups.Known(i) && settings.ParentOf(i)==0))
        {
            if(!force && settings.Routes.ContainsKey(id))continue;
            settings.SetDestinations(id,[selected[tree?InitialGroups.Home(id,selected.Length):Home(id,selected.Length)]]);
        }
        settings.PendingLayout=false;
        return true;
    }
    internal static Options Layout(Options current,string[] selected)
    {
        Require(selected.Length>0,"请先读取并选择参与整理的雇员。");
        var preview=Copy(current);
        Initialize(preview,selected,true);
        return preview;
    }

    // A new character never needs the roster to decide where a family lives.
    // Opting in on an existing character must not flatten independent children.
    internal static Options Automatic(Options? current=null)
    {
        var next=current==null?Options.Defaults():Copy(current);
        next.PendingLayout=false;
        if(current!=null)
            foreach(int id in next.Priority.Where(i=>InitialGroups.Known(i) && next.ParentOf(i)==0))
                next.SetDestinations(id,[]);
        return next;
    }
    internal static Options Copy(Options current)
    {
        var copy=JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(current))!;
        copy.OrderTree();return copy;
    }

    // Preview only. Adopt the first previous route in each family, leaving
    // overrides on any children whose original target or policy differs.
    internal static Options Upgrade(Options current)
    {
        var o=Copy(current);
        if(InitialGroups.HasTree(o))return o;
        var old=o.Priority.ToArray();
        var roots=old.Where(id=>o.ParentOf(id)==0)
            .Select(id=>InitialGroups.Nodes.TryGetValue(id,out var node) && node.Parent!=0?node.Parent:id)
            .Distinct().ToArray();
        var tree=InitialGroups.Create();
        foreach(var (id,rule) in tree.Classes)
            if(!o.Classes.TryAdd(id,rule))o.Classes[id].Parent=rule.Parent;
        foreach(int root in InitialGroups.Roots.Where(id=>!Options.Builtin(id)))
        {
            var members=old.Where(id=>Options.Builtin(id) && o.ParentOf(id)==root).ToArray();
            int first=members[0];
            var targets=o.Destinations(first).ToArray();
            var mode=o.ModeOf(first);
            if(o.Routes.ContainsKey(first))o.SetDestinations(root,targets);
            if(targets.Length>1)o.RouteModes[root]=mode;
            foreach(int id in members)
                if(!o.AvoidStores.ContainsKey(id) && mode==o.ModeOf(id) && targets.SequenceEqual(o.Destinations(id)))o.FollowRoute(id);
        }
        o.Priority=[..old.Where(i=>i>=1000 && o.ParentOf(i)!=0),150,151,
            ..old.Where(i=>Options.Builtin(i) && o.ParentOf(i)!=0),
            ..tree.Priority.Where(i=>i!=150 && i!=151 && !Options.Builtin(i) && o.ParentOf(i)!=0),..roots];
        Require(o.ValidTree(),"原有分类已超过分级预设可容纳的深度，请先把最深的子组上移一级。");
        o.OrderTree();
        return o;
    }

    internal static string Export(Options source,string[] roster,bool includeBag)
    {
        int Ordinal(string key)
        {
            if(key=="bag")return 0;
            if(key=="bird")return -1;
            int pos=Array.IndexOf(roster,key);
            Require(pos>=0,"有仓库不在当前雇员名单中，请刷新名单或调整去向。");
            return pos+1;
        }
        var groups=source.Priority.Select(id=>new PresetGroup(id,source.Classes[id],
            source.Classes[id].FollowParent?[]:source.Destinations(id).Select(Ordinal).ToArray(),source.RouteModes.GetValueOrDefault(id),
            source.AvoidStores.GetValueOrDefault(id)?.Select(Ordinal).ToArray(),
            source.RecommendedRoutes.TryGetValue(id,out bool follow)?follow:null)).ToList();
        var bag=includeBag?new PresetBag(source.Rules,source.NoBag,
            source.NoBagTargets.ToDictionary(p=>p.Key,p=>Ordinal(p.Value)),source.Handy,
            source.ItemHomes.ToDictionary(p=>p.Key,p=>Ordinal(p.Value))):null;
        var file=new PresetFile("CrossSort",1,groups,source.ItemGroups,source.Strict.Select(Ordinal).ToArray(),source.KeepSpace,bag);
        var text=JsonSerializer.Serialize(file,Json);
        Require(Encoding.UTF8.GetByteCount(text)<=MaxBytes,"预设超过 2 MB，请精简后再导出。");
        return text;
    }
    internal static PresetReview Preview(string text,string[] roster,Func<uint,bool> validItem)
    {
        Require(!string.IsNullOrWhiteSpace(text) && Encoding.UTF8.GetByteCount(text)<=MaxBytes,"预设为空或超过 2 MB。");
        var file=JsonSerializer.Deserialize<PresetFile>(text,Json)??throw new InvalidDataException("预设为空。");
        Require(file.Format=="CrossSort" && file.Version==1,"仅支持 CrossSort 格式的第 1 版整理预设。");
        Require(file.Groups.Count>0 && file.Groups.Count<=512+InitialGroups.Nodes.Count,"分类组数量异常。");
        var ids=new HashSet<int>();
        var subtypes=Groups.Subtypes.Select(s=>s.Id).ToHashSet();
        var types=Groups.Categories.Select(c=>c.Id).ToHashSet();
        var missing=new SortedSet<int>();
        string? Key(int index)
        {
            Require(index is >=-1 and <=100,"预设中有无效的仓库序号。");
            if(index==-1)return "bird";
            if(index==0)return "bag";
            if(index<=roster.Length)return roster[index-1];
            missing.Add(index);
            return null;
        }
        string[] Keys(int[] indices)
        {
            Require(indices.Length==indices.Distinct().Count(),"目标仓库重复。");
            return indices.Select(Key).OfType<string>().ToArray();
        }
        void Items(IEnumerable<uint> items)
        {
            foreach(var id in items)Require(id>0 && validItem(id),$"当前游戏数据中找不到物品 #{id}。");
        }
        var options=new Options{Priority=[],KeepSpace=file.KeepSpace};
        foreach(var g in file.Groups)
        {
            if(g==null)throw new InvalidDataException("分类组为空。");
            Require((InitialGroups.Known(g.Id) || g.Id is >=1000 and <1000000) && ids.Add(g.Id),"分类组编号无效或重复。");
            var r=g.Rule;
            Require(!r.AfterPreset || g.Id>=1000,"只有自定义组可设为满仓补位。");
            Require(r.Name.Length<=100 && !r.Name.Any(char.IsControl) && !r.Name.Contains("##") &&
                r.Contains.Length<=200 && r.Without.Length<=200 && r.Grade is >=0 and <=2 && r.Trade is >=0 and <=2 &&
                r.MaxLevel is >=0 and <=999 && r.MaxItemLevel is >=0 and <=9999,"分类名称或筛选条件无效。");
            Require(r.Types.IsSubsetOf(types) && r.Subs.IsSubsetOf(subtypes) &&
                r.Branches.All(b=>b!=null && ClassSource.Branches.ContainsKey(b)),"有当前版本不认识的分类，请先更新插件。");
            Items(r.Excluded);
            Require(Enum.IsDefined(g.Mode),"仓库分配方式无效。");
            options.Priority.Add(g.Id);options.Classes[g.Id]=r;
            var keys=Keys(g.Targets);
            options.SetDestinations(g.Id,keys,explicitEdit:false);
            if(g.AutoFollow is {} follow)
            {
                Require(g.Targets.Length==1 && !r.FollowParent && (!follow || r.Parent!=0),"推荐仓库设置无效。");
                if(keys.Length>0)options.RecommendedRoutes[g.Id]=follow;
            }
            if(g.Avoid is {Length:>0})
            {
                Require(!r.FollowParent && !g.Avoid.Intersect(g.Targets).Any(),"分类不能同时指定和排除同一仓库，或在跟随上级时单独排除。");
                var avoid=Keys(g.Avoid);
                if(avoid.Length!=0)options.AvoidStores[g.Id]=[..avoid];
            }
            if(keys.Length>1)options.RouteModes[g.Id]=g.Mode;
        }
        Require((InitialGroups.HasTree(options) || ids.All(i=>Options.Builtin(i) || i>=1000)) && options.ValidTree(),
            "分类有循环、上级缺失、继承设置无效或超过 6 层。");
        Items(file.Items.Keys);
        Require(file.Items.All(p=>ids.Contains(p.Value) && !options.Classes[p.Value].Excluded.Contains(p.Key)),
            "单品例外引用了无效的分类组或与排除规则冲突。");
        options.ItemGroups=file.Items;
        options.Strict=Keys(file.Strict).ToHashSet();
        Require(!options.Strict.Contains("bag"),"背包不能限定只收指定组。");
        if(file.Bag is {} bag)
        {
            Items(bag.Keep.Keys);Items(bag.NoBag);Items(bag.Handy);
            var pins=new HashSet<int>();
            foreach(var (id,r) in bag.Keep)
                Require(r!=null && r.Amount is >=0 and <=9999999 && Enum.IsDefined(r.Quality) &&
                    (r.Pin==-1 || r.Pin is >=0 and <140 && pins.Add(r.Pin)) && !bag.NoBag.Contains(id),"保留数量、品质或固定格冲突。");
            Require(!bag.NoBag.Overlaps(bag.Handy),"常用物品与不放入背包规则冲突。");
            options.Rules=bag.Keep;options.NoBag=bag.NoBag;options.Handy=bag.Handy;
            if(bag.Homes!=null)
            {
                Items(bag.Homes.Keys);
                foreach(var (id,index) in bag.Homes)
                {
                    Require(index!=0 && !bag.NoBag.Contains(id),"单品去向冲突。");
                    if(Key(index) is {} home)options.ItemHomes.Add(id,home);
                }
            }
            foreach(var (id,index) in bag.Preferred)
            {
                Require(bag.NoBag.Contains(id) && index!=0,"单品仓库规则无效。");
                if(Key(index) is {} target)options.NoBagTargets.Add(id,target);
            }
        }
        options.Normalize();
        return new(options,file.Bag!=null,missing.ToArray(),roster.ToArray());
    }

    internal static void Apply(Options target,Options next,bool includeBag)
    {
        target.Classes=next.Classes;target.Priority=next.Priority;target.ItemGroups=next.ItemGroups;
        target.Routes=next.Routes;target.Overflow=next.Overflow;target.RouteModes=next.RouteModes;target.AvoidStores=next.AvoidStores;
        target.RecommendedRoutes=next.RecommendedRoutes;
        target.Strict=next.Strict;target.KeepSpace=next.KeepSpace;target.PendingLayout=next.PendingLayout;
        target.OrderTree();
        if(!includeBag)return;
        target.Rules=next.Rules;target.Handy=next.Handy;target.NoBag=next.NoBag;target.NoBagTargets=next.NoBagTargets;
        target.ItemHomes=next.ItemHomes;
    }
}
