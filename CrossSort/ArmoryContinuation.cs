namespace CrossSort;

// A continuation covers only verified transfers into specific backpack cells.
// It cannot start another withdrawal or substitute another copy of the item.
internal sealed record ArmoryContinuation(ulong Owner,uint Zone,ArmoryLayout Layout,Transfer[] Remaining)
{
    internal static ArmoryContinuation? Capture(TransferRun run)
    {
        if(run.Path.Armory is not {} layout || run.Path.InternalArmory)return null;
        var moves=run.Path.Visits.SelectMany(v=>v.Moves).ToArray();
        var left=moves.Skip(run.Completed+run.PendingCount).Where(m=>m.From.Key=="bag" &&
            m.Preparation && m.Other==null && layout.Receipts.ContainsKey(m.From)).ToArray();
        return left.Length==0?null:new(run.Owner,run.Zone,layout,left);
    }

    internal Schedule Recheck(ulong owner,uint zone,List<Store> scope,Options settings,
        Func<uint,ItemFacts> facts,Func<Cell,Stack,GearPiece> read)
    {
        if(Owner!=owner || Zone!=zone || Remaining.Length==0)throw new InvalidOperationException("角色或地图已改变。");
        var keys=Remaining.Select(m=>m.To.Key).Append("bag").ToHashSet();
        var before=scope.Where(s=>keys.Contains(s.Key) && !s.Cached).ToDictionary(s=>s.Key,s=>s.Slots);
        if(before.Count!=keys.Count)throw new InvalidOperationException("请先刷新原目标仓库库存并检查勾选范围。");
        var state=Schedule.Copy(before);
        var bag=state["bag"];
        List<Batch> visits=[];
        foreach(var m in Remaining)
        {
            if(m.From.Slot>=bag.Length || bag[m.From.Slot]!=m.Item || bag.Count(x=>x?.Id==m.Item.Id)!=1)
                throw new InvalidOperationException("中转格已变动或出现同款装备，不能继续原任务。");
            GuardDeposit(Layout,m,settings,facts(m.Item.Id),read);
            var target=state[m.To.Key];
            int empty=Array.IndexOf(target,null);
            if(empty<0 || target.Any(x=>x?.Id==m.Item.Id))
                throw new InvalidOperationException("目标仓已满或有同款装备，请核对。");
            var move=m with{To=new(m.To.Key,empty)};
            move.Apply(state);
            if(visits.Count==0 || visits[^1].Key!=m.To.Key)visits.Add(new(m.To.Key,[]));
            visits[^1].Moves.Add(move);
        }
        return new(before,state,visits,before["bag"].Count(x=>x==null)){Armory=Layout,OnDemand=true};
    }

    internal static void GuardDeposit(ArmoryLayout layout,Transfer m,Options settings,ItemFacts facts,
        Func<Cell,Stack,GearPiece> read)
    {
        if(!layout.Receipts.TryGetValue(m.From,out var expected) || expected.Id!=m.Item.Id ||
           expected.Hq!=m.Item.Hq || read(m.From,m.Item)!=expected)
            throw new InvalidOperationException("中转装备、实际格位或属性已变化，请重新选件。");
        if(!ArmoryRoute.For(m.Item,settings,facts).Allows(m.To.Key) || !settings.Accepts(m.Item,m.To.Key,facts))
            throw new InvalidOperationException("当前存放规则不允许送往原目标仓库，装备将留在背包。");
    }
}
