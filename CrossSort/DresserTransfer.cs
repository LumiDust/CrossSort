namespace CrossSort;

// Approval binds physical slots, not item names, a row index in the filtered
// native list, or the current order of a collection page.
internal sealed record DresserReview(ulong Owner,uint Zone,long Started,GearNavigation Path,
    DresserSlot[] Slots,int Free,bool CheckCabinet)
{
    internal int EstimatedWaves=>Free>0 && Slots.Length>0?1+(Slots.Length-1)/Free:0;

    private bool leftRoom;
    internal bool ObserveSession(ulong owner,uint zone,bool ready)
    {
        // The same territory ID can be loaded again during the consent window.
        if(!ready || Owner==0 || Owner!=owner || Zone==0 || Zone!=zone)leftRoom=true;
        return !leftRoom;
    }

    internal bool Valid(ulong owner,uint zone,GearNavigation path,long now,bool acknowledged)=>
        ObserveSession(owner,zone,true) && acknowledged && Path==path &&
        now-Started is >=1000 and <90000 && Slots.Length>0 && Free>0 &&
        Slots.All(s=>s.Restorable && s.Hq==false) &&
        Slots.DistinctBy(s=>s.Id).Count()==Slots.Length && Slots.DistinctBy(s=>s.Slot).Count()==Slots.Length;

    internal static string Block(DresserSlot entry,int copies,int carried,bool? stored,bool registered,bool reserved)
    {
        if(!entry.Restorable)return entry.RestoreBlock;
        if(entry.Hq!=false)return "仅支持普通品质";
        if(copies!=1)return "投影台有多件同款";
        if(carried!=0)return "身上已有同款";
        if(stored==true)return "收藏柜已收录";
        if(registered)return "已登记套装";
        return reserved?"保护、背包保留或备料":"";
    }
}

internal enum RestoreResult { Waiting, Received, Mismatch }

// Never submit the next restore until the source disappeared, the matching
// destination exists and every other selected slot is still accounted for.
internal sealed class DresserTransfer
{
    private readonly DresserSlot[] slots;
    private readonly List<GearPiece> received=[];
    private readonly HashSet<uint> stored=[];
    private CabinetRun? storage;
    internal IReadOnlyList<GearPiece> Received=>received;
    internal IEnumerable<GearPiece> WaveReceipts=>received.Skip(WaveStart);
    internal int Wave {get;private set;}=1;
    internal int WaveStart {get;private set;}
    internal int WaveEnd {get;private set;}
    internal bool WaveFull=>Index==WaveEnd;
    internal int Count=>slots.Length;
    internal int Index=>received.Count;
    internal bool Pending {get;private set;}
    internal bool Complete=>Index==Count;
    internal DresserSlot Current=>slots[Index];

    internal DresserTransfer(DresserReview review)
    {
        slots=review.Slots.ToArray();
        if(slots.Length==0 || review.Free<=0 || slots.Any(s=>!s.Restorable || s.Hq!=false) ||
           slots.DistinctBy(s=>s.Id).Count()!=Count || slots.DistinctBy(s=>s.Slot).Count()!=Count)
            throw new InvalidOperationException("转存清单含重复、受保护或无法确认的物品。");
        FitWave(review.Free);
    }

    // Re-read the budget at the dresser, then only shrink an active wave.
    // An armory delivery must not let us start the next wave before deposit.
    internal void FitWave(int free)
    {
        if(Pending || storage!=null || free<0)
            throw new InvalidOperationException("当前批次尚未核实，不能调整空位。");
        if(Index==WaveStart && free==0)
            throw new InvalidOperationException("背包已满，剩余装备未取出。请先腾出至少 1 格。");
        int end=Index+Math.Min(free,Count-Index);
        WaveEnd=Index==WaveStart?end:Math.Min(WaveEnd,end);
    }

    internal void AdvanceWave(CabinetRun completed,IReadOnlySet<uint> deposited,IReadOnlyDictionary<uint,int> counts,int free)
    {
        if(!ReferenceEquals(storage,completed) || !WaveFull || Complete || Pending ||
           completed.Index!=WaveEnd-WaveStart || completed.PendingCount!=0 ||
           completed.Stored+completed.Skipped+completed.Deferred!=completed.Index ||
           !stored.IsSubsetOf(deposited) || deposited.Count!=stored.Count+completed.Stored ||
           WaveReceipts.Count(p=>deposited.Contains(p.Id))!=completed.Stored ||
           received.Any(p=>counts.GetValueOrDefault(p.Id)!=(deposited.Contains(p.Id)?0:1)))
            throw new InvalidOperationException("本批收纳结果或身上装备与确认清单不符，未继续取出。");
        if(free<=0)throw new InvalidOperationException("本批收纳后背包已满，剩余装备未取出。请先腾出至少 1 格。");
        stored.UnionWith(deposited);
        storage=null;
        WaveStart=Index;
        Wave++;
        FitWave(free);
    }

    internal bool CanRequest(IReadOnlyList<DresserSlot> live,IReadOnlyDictionary<uint,int> counts,int free)=>
        !Pending && !WaveFull && free>=WaveEnd-Index && MatchesSelection(live,counts);

    // The next wave is covered by the same consent. Check its unmodified
    // source slots even as we leave for the cabinet with a full backpack.
    private bool MatchesSelection(IReadOnlyList<DresserSlot> live,IReadOnlyDictionary<uint,int> counts)
    {
        var bySlot=live.ToLookup(s=>s.Slot);
        var byId=live.ToLookup(s=>s.Id);
        for(int i=0;i<Count;i++)
        {
            var s=slots[i];
            if(i<Index)
            {
                if(bySlot.Contains(s.Slot) || byId.Contains(s.Id) || counts.GetValueOrDefault(s.Id)!=(stored.Contains(s.Id)?0:1))return false;
            }
            else if(counts.GetValueOrDefault(s.Id)!=0 || bySlot[s.Slot].Count()!=1 ||
                byId[s.Id].Count()!=1 || bySlot[s.Slot].First()!=s)return false;
        }
        return true;
    }

    internal void BeginRequest(DresserSlot item)
    {
        if(Pending || WaveFull || item!=Current)throw new InvalidOperationException("取出请求不在确认范围内。");
        Pending=true;
    }

    internal RestoreResult Check(IReadOnlyList<DresserSlot> live,int carried)
    {
        if(!Pending || Complete || carried is <0 or >1)return RestoreResult.Mismatch;
        var entry=Current;
        var matches=live.Where(s=>s.Slot==entry.Slot || s.Id==entry.Id).ToArray();
        if(matches.Length==0)return carried==1?RestoreResult.Received:RestoreResult.Waiting;
        return matches.Length==1 && matches[0]==entry?RestoreResult.Waiting:RestoreResult.Mismatch;
    }

    internal void Accept(IReadOnlyList<DresserSlot> live,int carried,GearPiece piece)
    {
        if(Check(live,carried)!=RestoreResult.Received || piece.Id!=Current.Id || piece.Hq ||
           piece.Slot<0 || WaveReceipts.Any(r=>r.Container==piece.Container && r.Slot==piece.Slot))
            throw new InvalidOperationException("取出结果与确认清单不符。");
        received.Add(piece);Pending=false;
    }

    internal void CheckReceipts(Func<uint,GearPiece> read)
    {
        foreach(var piece in WaveReceipts)
            if(read(piece.Id)!=piece)
                throw new InvalidOperationException("已取出的装备、格位或属性发生变化。");
    }

    internal void CheckRestored(IReadOnlyList<DresserSlot> live,IReadOnlyDictionary<uint,int> counts)
    {
        if(!WaveFull || Pending || !MatchesSelection(live,counts))
            throw new InvalidOperationException("已取装备、身上数量或待取装备的投影台格位与确认清单不符。");
    }

    internal CabinetRun BindStorage(GearOrder[] orders,Func<uint,GearPiece> read)
    {
        if(!WaveFull || Pending || storage!=null || orders.Length!=Count)
            throw new InvalidOperationException("本批取出结果尚未核实或已交给收藏柜。");
        CheckReceipts(read);
        var queue=new CabinetRun(new(orders[WaveStart..WaveEnd],[],null));
        for(int i=WaveStart;i<WaveEnd;i++)
        {
            var o=orders[i];
            var slot=slots[i];
            if(o.Source.Box || o.Item.Id!=slot.Id || o.Source.Id!=slot.Id || o.Item.Hq ||
               o.Item.Count!=1 || o.Item.Locked || o.Target.Id!=slot.Id || o.Target.Cabinet==null ||
               o.From!=new Cell("dresser",slot.Slot) || o.Leve!=null || o.Pickup!=null ||
               o.Destination!=null || o.Outputs.Length!=1 || o.Outputs[0]!=o.Target ||
               !queue.Bind(received[i]))
                throw new InvalidOperationException("已取出的装备、格位或收纳范围发生变化。");
        }
        storage=queue;
        return queue;
    }
}
