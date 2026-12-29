using System.Collections.Immutable;

namespace CrossSort;

internal sealed partial class TransferRun
{
    internal Func<Cell,Stack,GearPiece>? ReadArmoryPiece {get;init;}

    // Bind only after the inventory move has been confirmed. The issued physical
    // destination and the item's current display mapping must still agree.
    private void RecordArmoryReceipt(Transfer move,MoveSlots? issued)
    {
        if(Path.Armory is not {} layout || issued==null || ReadArmoryPiece==null)
            throw new InvalidOperationException("无法核实中转装备，请重新选件。");
        var piece=ReadArmoryPiece(move.To,move.Item);
        if(piece.Id!=move.Item.Id || piece.Hq!=move.Item.Hq ||
           piece.Container!=issued.Value.To || piece.Slot!=issued.Value.J || layout.Receipts.ContainsKey(move.To))
            throw new InvalidOperationException("中转装备或实际格位已变化，请重新选件。");
        Path=Path with{Armory=layout with{Receipts=layout.Receipts.Add(move.To,piece)}};
    }

    // At a retainer handoff accept rewards only. Never relax checks on a
    // staged item, change a destination, or replay any confirmed transfer.
    internal bool AcceptArmoryRewards(Stack?[] bag)
    {
        if(!AtBellBoundary || Path.Armory==null || Visit==0 && Path.Before.ContainsKey(ArmoryLayout.Key) || bag.Length!=Expected["bag"].Length)return false;
        var prior=Expected["bag"];
        var remaining=Path.Visits.Skip(Visit).SelectMany(v=>v.Moves).ToArray();
        var final=bag.ToArray();
        foreach(var move in remaining)
        {
            if(move.From.Key!="bag" || move.Other!=null || !move.Preparation ||
               final[move.From.Slot]!=move.Item || bag.Count(x=>x?.Id==move.Item.Id)!=1)return false;
            final[move.From.Slot]=null;
        }
        for(int i=0;i<prior.Length;i++)
            if(prior[i] is {} old && bag[i]!=old && (bag[i] is not {} live ||
                live.Count<=old.Count || live.Count>old.Limit || live with{Count=old.Count}!=old))return false;
        Expected["bag"]=bag.ToArray();
        Path.Goal["bag"]=final;
        return true;
    }
}

internal sealed record ArmoryPart(string Name,int Start,int Length);
// A bag destination ends the fallback list. Ranking may change the order of
// eligible warehouses, but it must not cross that boundary on a retry.
internal sealed record ArmoryRoute(List<string> Targets,bool Keep)
{
    internal static ArmoryRoute For(Stack item,Options settings,ItemFacts facts,DestinationOrder? ranked=null)
    {
        var order=ranked?.For(item)??settings.Destinations(item.Group).Concat(settings.Supplements(item,facts)).Distinct();
        var targets=order.ToList();
        if(settings.HomeFor(item.Id) is {} home)targets.Insert(0,home);
        int bag=settings.NoBag.Contains(item.Id)?-1:targets.IndexOf("bag");
        if(bag>=0)targets.RemoveRange(bag,targets.Count-bag);
        return new(targets,bag>=0);
    }

    internal bool Allows(string key)=>!Keep || Targets.Contains(key);
}
internal sealed record ArmoryLayout(ArmoryPart[] Parts,Stack?[] Items,string[] Reasons)
{
    internal const string Key="armory";
    internal ImmutableDictionary<Cell,GearPiece> Receipts {get;init;}=ImmutableDictionary<Cell,GearPiece>.Empty;
    internal string Position(int slot)
    {
        var part=Parts.First(p=>slot>=p.Start && slot<p.Start+p.Length);
        return $"{part.Name} 第 {slot-part.Start+1} 格";
    }

    internal static bool Registered(uint id,HashSet<uint> registered)=>
        registered.Contains(id) || registered.Contains(id+1000000);

    internal static string Protection(Stack item,Options settings,ItemFacts facts,bool registered,bool equipped,
        bool duplicate,bool modified,bool fullBond,SupplyTree? supply=null,IReadOnlySet<uint>? temporary=null)
    {
        if(registered)return "套装登记";
        if(equipped)return "同款已穿戴";
        if(duplicate)return "同款多件";
        if(item.Locked || !facts.Equippable || item.Limit!=1 || item.Count!=1 || RelicWeapons.Original(facts.Sub))
            return "特殊装备或属性未知";
        if(modified)return "镶嵌、投影或染色";
        if(fullBond)return "精炼度已满";
        if(settings.GearReserved(item.Id,supply,temporary))return "保护、背包保留或备料";
        return "";
    }

    internal Schedule Arrange(Stack?[] bag,Func<uint,ItemFacts> facts)
    {
        Dictionary<string,Stack?[]> before=new(){{"bag",bag},{Key,Items}};
        var goal=Schedule.Copy(before);
        var slots=goal[Key];
        List<Transfer> moves=[];
        foreach(var part in Parts)
        {
            var free=Enumerable.Range(part.Start,part.Length).Where(i=>slots[i]?.Locked!=true).ToArray();
            var ordered=free.Select(i=>slots[i]).OfType<Stack>()
                .OrderByDescending(x=>facts(x.Id).ItemLevel).ThenBy(x=>facts(x.Id).JobCategory)
                .ThenBy(x=>x.Id).ThenByDescending(x=>x.Hq).ToArray();
            for(int n=0;n<ordered.Length;n++)
            {
                int dest=free[n];
                var item=ordered[n];
                if(slots[dest]==item)continue;
                int from=Array.IndexOf(slots,item,dest+1,part.Start+part.Length-dest-1);
                if(from<0)throw new InvalidOperationException("兵装库装备位置已变化。");
                var move=new Transfer(new(Key,from),new(Key,dest),item,slots[dest]){Preparation=true};
                move.Apply(goal);moves.Add(move);
            }
        }
        return new(before,goal,moves.Count>0?[new(Key,moves)]:[],bag.Count(x=>x==null)){OnDemand=true,Armory=this};
    }

    internal Schedule Deposit(List<Store> scope,Options settings,HashSet<uint> chosen,Func<uint,ItemFacts> facts,
        out Dictionary<uint,string> skipped)
    {
        skipped=[];
        var before=scope.ToDictionary(x=>x.Key,x=>x.Slots);
        before[Key]=Items;
        var goal=Schedule.Copy(before);
        var bag=goal["bag"];
        var pins=settings.Rules.Values.Select(r=>r.Pin).ToHashSet();
        var empty=new Queue<int>(Enumerable.Range(0,bag.Length).Where(i=>bag[i]==null && !pins.Contains(i)));
        var routing=new DestinationOrder(settings,before,goal,facts);
        var selected=Enumerable.Range(0,Items.Length).Where(i=>Items[i] is {Locked:false} x && chosen.Contains(x.Id)).ToArray();
        foreach(var i in selected)routing.Request(Items[i]!,1);
        List<Transfer> take=[];
        Dictionary<string,List<Transfer>> send=[];
        foreach(var i in selected)
        {
            var x=Items[i]!;
            if(empty.Count==0){skipped[x.Id]="缺背包中转格";continue;}
            var info=facts(x.Id);
            var route=ArmoryRoute.For(x,settings,info,routing);
            var targets=route.Targets;
            var store=scope.Where(s=>s.Key!="bag" && route.Allows(s.Key) &&
                    settings.Accepts(x,s.Key,info) && goal[s.Key].Contains(null) &&
                    (!x.Unique || !goal[s.Key].Any(y=>y?.Id==x.Id)))
                .OrderBy(s=>targets.Contains(s.Key)?targets.IndexOf(s.Key):int.MaxValue)
                .ThenByDescending(s=>send.ContainsKey(s.Key))
                .ThenByDescending(s=>goal[s.Key].OfType<Stack>().Count(y=>y.Group==x.Group))
                .ThenBy(s=>s.Key=="bird").FirstOrDefault();
            if(store==null){skipped[x.Id]=route.Keep?"分类指定背包":"无可用仓位或受限";continue;}
            var tmp=new Cell("bag",empty.Dequeue());
            var get=new Transfer(new(Key,i),tmp,x,null){Preparation=true};
            get.Apply(goal);take.Add(get);
            var dest=new Cell(store.Key,Array.IndexOf(goal[store.Key],null));
            if(!send.TryGetValue(store.Key,out var batch))send[store.Key]=batch=[];
            batch.Add(new(tmp,dest,x,null){Preparation=true});
            goal[dest.Key][dest.Slot]=x; // Reserve the destination until all picks have been planned.
        }
        var visits=new List<Batch>();
        if(take.Count>0)visits.Add(new(Key,take));
        int remaining=bag.Count(x=>x==null);
        // Keep all retainer visits consecutive, then open the saddlebag once.
        foreach(var (key,moves) in send.OrderBy(pair=>pair.Key=="bird"))
        {
            visits.Add(new(key,moves));
            goal[key]=before[key].ToArray();
            foreach(var move in moves)move.Apply(goal);
        }
        foreach(string key in before.Keys.Where(k=>k is not ("bag" or Key) && !send.ContainsKey(k)).ToArray())
        {before.Remove(key);goal.Remove(key);}
        return new(before,goal,visits,remaining){OnDemand=true,Armory=this};
    }
}
