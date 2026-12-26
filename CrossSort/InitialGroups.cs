namespace CrossSort;

// IDs 1..26 are the original purpose rules. The other built-ins use stable
// source IDs, independent of display order, language, character or inventory.
internal static class InitialGroups
{
    internal sealed record Node(int Parent,string Name,Func<ItemFacts,bool,bool> Match);
    internal static readonly Dictionary<int,Node> Nodes=Build();
    internal static readonly int[] Roots=Nodes.Where(x=>x.Value.Parent==0).Select(x=>x.Key).ToArray();
    internal static bool HasTree(Options o)=>o.Classes.ContainsKey(101);
    internal static bool Known(int id)=>Nodes.ContainsKey(id);
    internal static bool Purpose(int id,ItemFacts f,bool hq)=>f.LiveGroup!=0?f.LiveGroup==id:
        id is >=1 and <=16 && ((hq?f.HqMask:f.NqMask)&(1<<(id-1)))!=0;

    private static Dictionary<int,Node> Build()
    {
        var result=new Dictionary<int,Node>();
        void Add(int parent,int id,string name,Func<ItemFacts,bool,bool> match)=>
            result.Add(id,new(parent,name,match));
        void Base(int parent,int id)=>Add(parent,id,Groups.Names[id],(f,hq)=>Purpose(id,f,hq));
        void Family(int id,string name,params int[] groups)
        {
            int mask=groups.Aggregate(0,(m,g)=>m|(1<<(g-1)));
            Add(0,id,name,(f,hq)=>f.LiveGroup!=0?groups.Contains(f.LiveGroup):
                ((hq?f.HqMask:f.NqMask)&mask)!=0);
            foreach(int child in groups)Base(id,child);
        }

        Family(101,"装备",2,3,4);
        Base(0,12);
        Family(102,"幻化、镶嵌与修理",7,20,26);
        Family(103,"制作材料",1,10,11,5,6);
        Family(104,"特殊素材与委托",16,13);
        Family(105,"食品与药品",17,18);
        Family(106,"水产与钓饵",15,19);
        Family(107,"房屋、工房与栽培",8,22,24);
        Family(108,"收藏、寻宝与活动",9,21,25);
        Base(0,23);Base(0,14);

        void Branch(int parent,int id,string key)
        {
            var source=ClassSource.Branches[key];
            Add(parent,id,source.Name,(f,_)=>source.Covers(f));
            foreach(var child in source.Children)
                if(child.Type!=0)Add(id,200+child.Type,child.Name,(f,_)=>f.Category==child.Type);
                else if(child.Sub!=0)Add(id,500+child.Sub,child.Name,(f,_)=>f.Sub==child.Sub);
        }
        Branch(101,150,"duty");Branch(101,151,"exchange");
        Branch(152,RelicWeapons.OriginalGroup,RelicWeapons.Originals);
        Branch(152,RelicWeapons.ReplicaGroup,RelicWeapons.Replicas);
        Branch(2,152,"weapons");Branch(2,153,"armor");Branch(2,154,"accessories");
        Branch(3,155,"tools");
        Branch(22,156,"voyage");
        foreach(var type in Groups.Categories)
        {
            int parent=type.Id switch
            {
                49=>1, >=50 and <=53=>5,45 or 54=>6,55=>7,
                57 or >=64 and <=80 or 95=>8,81 or 85 or 86 or 94=>9,
                44 or 46=>17,47 or 33=>19,58 or 83=>20,82=>24,_=>0
            };
            if(parent!=0)Add(parent,200+type.Id,type.Name,(f,_)=>f.Category==type.Id);
        }

        // Primary purpose wins over an older material form. For example, a
        // workshop plank belongs to special materials, not ordinary lumber.
        foreach(var s in Groups.Subtypes)
        {
            if(result.ContainsKey(500+s.Id))continue;
            int parent=s.Id switch
            {
                4 or 5=>1,6 or 7 or 8=>10,9 or 10 or 205 or 206 or 338 or 339=>11,
                11 or 22 or 35 or >=310 and <=314 or 322 or 343 or 356=>12,
                1 or 2 or 20 or 21 or 23 or 24 or 41 or 69 or 186 or >=196 and <=202 or 341 or 342 or 353=>13,
                3 or 107 or 108 or 183 or 184 or >=190 and <=195 or 203 or 204 or 231=>16,
                13 or 14 or 151 or >=327 and <=330 or 340=>7,
                12 or 15 or 16 or 18 or 26 or 29 or 30 or 321 or 331 or 332=>9,
                17 or 333 or 334 or 346=>21,19 or 33 or 106 or 326 or 345 or 358=>22,
                27 or 28 or 318=>24,31 or 32 or 357=>14,34 or 36 or 152 or >=323 and <=325 or 354 or 355=>23,
                55 or 301 or 302 or 303=>18,150 or 233 or 316 or 317=>26,
                181 or 182=>15,185=>6,315=>20,319 or 320 or 352=>25,344=>8,
                _=>result.ContainsKey(200+s.Parent)?200+s.Parent:0
            };
            if(parent==0)continue; // virtual storage and unidentified goods remain automatic
            Add(parent,500+s.Id,s.Name,(f,_)=>f.Sub==s.Id);
        }
        Add(25,918,"纪念品",(f,_)=>f.Sub==18);
        Add(23,919,"古武任务素材",(f,_)=>f.Sub==191);
        return result;
    }

    internal static Options Create()
    {
        var o=new Options{Rules=Groups.Front.ToDictionary(i=>i,_=>new Rule(Front:true)),PendingLayout=true,Priority=[]};
        foreach(var (id,node) in Nodes)
        {
            o.Classes[id]=new(){Parent=node.Parent,FollowParent=node.Parent!=0};
            o.Priority.Add(id);
        }
        // Known equipment origins span all jobs. Class-based groups take
        // only the remainder unless the player changes sibling priority.
        o.Priority.Remove(150);o.Priority.Remove(151);o.Priority.InsertRange(0,[150,151]);
        o.OrderTree();
        return o;
    }

    // Each additional retainer gets one complete family. All descendants
    // inherit by default, including multi-destination and strict routes.
    internal static int Home(int id,int count)
    {
        int home=id switch {101=>0,103=>1,105=>2,108=>3,107=>4,104=>5,106=>6,102=>7,12=>8,23=>9,_=>0};
        if(home<count)return home;
        if(count==1)return 0;
        return id switch
        {
            12 or 23=>0,102 or 104=>1,106=>count>=3?2:1,107=>count>=4?3:0,108=>count>=3?2:0,_=>1
        };
    }
}
