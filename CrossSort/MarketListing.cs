namespace CrossSort;

internal readonly record struct SaleStack(uint Id,bool Hq,int Count)
{
    // Existing market slots can contain shards, crystals and clusters (2–19).
    // The selectable source, in contrast, must be a main-inventory item.
    internal bool Valid=>Id>1 && Count>0;
}

internal enum ListingResult { Waiting, Listed, Mismatch }

// A single OpenRetainerSell may open and close between framework polls.
// Match two observations of the same physical decrease and new offer. UI
// counters and unrelated inventory events only gate the next write.
internal sealed class ListingReceipt(DepositPick pick,SaleStack[] before,long openedAt,int occupied)
{
    internal readonly SaleStack[] Before=before;
    internal readonly long OpenedAt=openedAt;
    private bool reportedDelay;
    internal bool ReportDelay(long now,long dialogClosed)
    {
        if(reportedDelay || now-(dialogClosed!=0?dialogClosed:OpenedAt)<2500)return false;
        reportedDelay=true;
        return true;
    }
    internal bool ExpectedOccupancy(int current,SaleStack? remaining)=>current==occupied-(remaining==null?1:0);
    internal string Status {get;private set;}="";
    private readonly SaleStack source=new(pick.Item.Id,pick.Item.Hq,pick.Item.Count);
    private long? matchedAt;
    private int matchedCount;
    internal bool Matched=>matchedAt!=null;

    // The roster counter can lag. Match pre-sale occupancy, the whole
    // inventory and its sorter twice before publishing to cache and IPC.
    internal bool StableRetainer(BellScan scan,string key,Stack?[] slots,DisplayOrder order,SaleStack? remaining)=>
        scan.Accept(key,Matched && ExpectedOccupancy(slots.Count(x=>x!=null),remaining)?slots:null,order);

    internal ListingResult Observe(long now,SaleStack? remaining,SaleStack[] offers)
    {
        var result=MarketListing.Check(source,remaining,Before,offers);
        int removed=source.Count-(remaining?.Count??0);
        if(result!=ListingResult.Listed)
        {
            matchedAt=null;
            Status=result==ListingResult.Mismatch?"出售清单或来源出现其他变动":
                removed>0?$"来源已减少 {removed} 件，等待出售栏新增挂单":
                offers.Length>Before.Length?"已发现新增挂单，等待来源数量更新":"等待上架提交或库存回执";
            return result;
        }
        if(matchedAt==null || matchedCount!=removed || now-matchedAt.Value>1000)
        {
            matchedAt=now;matchedCount=removed;
        }
        Status="来源和新增挂单已匹配，正在复核";
        return now-matchedAt.Value>=150?ListingResult.Listed:ListingResult.Waiting;
    }
}

internal static class MarketListing
{
    internal const int Capacity=20;

    // A backpack exclusion can suspend refill, but it does not authorize
    // selling an item on an enabled list.
    internal static bool Reserved(Options settings,uint id,SupplyTree supplies,IReadOnlySet<uint> locks)=>
        settings.GearReserved(id,supplies,locks) ||
        settings.NoBag.Contains(id) && settings.Kits.Any(k=>settings.Enabled(k) && k.Items.ContainsKey(id));

    // A game sorter may renumber empty cells when an item arrives. Follow the
    // exact physical destination, never a similar-looking stack elsewhere.
    internal static bool SameOccupied(DisplayOrder before,DisplayOrder after,Stack?[] expected,int except=-1)
    {
        if(before.SameAs(after))return true;
        for(int i=0;i<expected.Length;i++)
            if(i!=except && expected[i]!=null && before.PhysicalAt(i)!=after.PhysicalAt(i))return false;
        return true;
    }

    internal static bool BindLanding(TransferRun job,DisplayOrder before,DisplayOrder after,
        Stack?[] bag,Stack?[] remote,IReadOnlySet<int> reserved)
    {
        if(job.Pending is not {To.Key:"bag",Other:null,Split:0} move || move.From.Key=="bag" ||
           !job.Expected[move.From.Key].SequenceEqual(remote))return false;
        var expected=job.Expected["bag"];
        int original=move.To.Slot;
        int target=after.DisplayAt(before.PhysicalAt(original));
        if(target<0 || reserved.Contains(target) || expected.Length!=bag.Length ||
           !SameOccupied(before,after,expected,original))return false;
        if(original==target)return job.Match(bag,remote);
        if(expected[target]!=null || bag[original]!=null || bag[target]!=move.Item)return false;
        for(int i=0;i<bag.Length;i++)
            if(i!=original && i!=target && bag[i]!=expected[i])return false;
        // Only the current and a future still-empty transit cell can trade
        // display coordinates. No corrective inventory operation is inserted.
        var moves=job.Current.Moves;
        for(int i=job.Index+1;i<moves.Count;i++)
            if(moves[i].To.Slot==target)moves[i]=moves[i] with{To=move.To};
        job.Pending=moves[job.Index]=move with{To=new("bag",target)};
        expected[target]=move.Item;expected[original]=null;
        var goal=job.Path.Goal["bag"];
        (goal[original],goal[target])=(goal[target],goal[original]);
        return true;
    }

    internal static bool CanStart(int selected,int occupied)=>
        selected is >0 and <=Capacity && occupied>=0 && occupied<=Capacity-selected;

    internal static bool Matches(DepositPick pick,DisplayOrder order,Stack?[] actual)=>
        (uint)pick.Slot<actual.Length && order.DisplayAt(pick.Physical)==pick.Slot &&
        !pick.Item.Locked && pick.Matches(actual[pick.Slot]);

    // Before opening a sale, Matches requires the approved display AND physical
    // slot. After a sale an empty cell can be renumbered. Only the original
    // physical cell may acknowledge the decrease, even with identical stacks.
    internal static bool ConfirmRemainder(DepositPick pick,SaleStack? remaining,DisplayOrder order,Stack?[] actual)
    {
        int current=order.DisplayAt(pick.Physical);
        if((uint)current>=actual.Length)return false;
        var item=actual[current];
        if(remaining==null)return item==null;
        return item!=null && remaining==new SaleStack(item.Id,item.Hq,item.Count);
    }

    // A stale finished item must not cancel material protection. Only rely
    // on the live backpack and the source verified for this operation.
    internal static SupplyTree Reservations(Options settings,Stack?[] live,Store? source,
        Func<string,bool> included,Dictionary<uint,List<Formula>> recipes)
    {
        List<Store> scope=[new("bag","背包",live,DateTime.Now)];
        if(source is {Cached:false,Key:not "bag"} && SaddleLayout.Complete(source.Key,source.Slots.Length))
            scope.Add(source);
        return SupplyTree.Calculate(new StockIndex(scope,included),settings,recipes);
    }

    // The sell list can be re-ordered and may contain several indistinguishable
    // stacks. A successful receipt is exactly one new offer AND the matching
    // decrease at the approved source. Either notification may arrive first.
    internal static ListingResult Check(SaleStack source,SaleStack? remaining,
        IReadOnlyList<SaleStack> before,IReadOnlyList<SaleStack> after)
    {
        if(source.Id<=19 || !source.Valid || !CanStart(1,before.Count) || after.Count<before.Count ||
            after.Count>before.Count+1 || before.Any(x=>!x.Valid) || after.Any(x=>!x.Valid) ||
            remaining is {} r && (!r.Valid || r.Id!=source.Id || r.Hq!=source.Hq || r.Count>source.Count))
            return ListingResult.Mismatch;
        var extra=after.ToList();
        foreach(var stack in before)
            if(!extra.Remove(stack))return ListingResult.Mismatch;
        if(extra.Count==0)return ListingResult.Waiting;
        var offer=extra[0];
        if(offer.Id!=source.Id || offer.Hq!=source.Hq || offer.Count>source.Count)
            return ListingResult.Mismatch;
        int sold=source.Count-(remaining?.Count??0);
        if(sold==0)return ListingResult.Waiting;
        return sold==offer.Count?ListingResult.Listed:ListingResult.Mismatch;
    }
}
