namespace CrossSort;

// Approval binds physical slots, not item names, a row index in the filtered
// native list, or the current order of a collection page.
internal sealed record DresserReview(ulong Owner,uint Zone,long Started,GearNavigation Path,
    DresserSlot[] Slots,int Free,bool CheckCabinet)
{
    internal bool Valid(ulong owner,uint zone,GearNavigation path,long now,bool acknowledged)=>
        acknowledged && Owner!=0 && Owner==owner && Zone!=0 && Zone==zone && Path==path &&
        now-Started is >=1000 and <90000 && Slots.Length>0 && Slots.Length<=Free &&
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
        return reserved?"保护、常用或备料":"";
    }
}

internal enum RestoreResult { Waiting, Received, Mismatch }

// Never submit the next restore until the source disappeared, the matching
// destination exists and every other selected slot is still accounted for.
internal sealed class DresserTransfer
{
    private readonly DresserSlot[] slots;
    private readonly List<GearPiece> received=[];
    internal IReadOnlyList<GearPiece> Received=>received;
    internal int Count=>slots.Length;
    internal int Index=>received.Count;
    internal bool Pending {get;private set;}
    internal bool Complete=>Index==Count;
    internal DresserSlot Current=>slots[Index];

    internal DresserTransfer(DresserReview review)
    {
        slots=review.Slots.ToArray();
        if(slots.Length==0 || slots.Length>review.Free || slots.Any(s=>!s.Restorable || s.Hq!=false) ||
           slots.DistinctBy(s=>s.Id).Count()!=Count || slots.DistinctBy(s=>s.Slot).Count()!=Count)
            throw new InvalidOperationException("转存清单含重复、受保护或无法确认的物品。");
    }

    internal bool CanRequest(IReadOnlyList<DresserSlot> live,IReadOnlyDictionary<uint,int> counts,int free)
    {
        if(Pending || Complete || free<Count-Index)return false;
        var bySlot=live.ToLookup(s=>s.Slot);
        var byId=live.ToLookup(s=>s.Id);
        for(int i=0;i<Count;i++)
        {
            var s=slots[i];
            if(i<Index)
            {
                if(bySlot.Contains(s.Slot) || byId.Contains(s.Id) || counts.GetValueOrDefault(s.Id)!=1)return false;
            }
            else if(counts.GetValueOrDefault(s.Id)!=0 || bySlot[s.Slot].Count()!=1 ||
                byId[s.Id].Count()!=1 || bySlot[s.Slot].First()!=s)return false;
        }
        return true;
    }

    internal void BeginRequest(DresserSlot item)
    {
        if(Pending || Complete || item!=Current)throw new InvalidOperationException("取出请求不在确认范围内。");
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
           piece.Slot<0 || received.Any(r=>r.Container==piece.Container && r.Slot==piece.Slot))
            throw new InvalidOperationException("取出结果与确认清单不符。");
        received.Add(piece);Pending=false;
    }

    internal void CheckReceipts(Func<uint,GearPiece> read)
    {
        foreach(var piece in received)
            if(read(piece.Id)!=piece)
                throw new InvalidOperationException("已取出的装备、格位或属性发生变化。");
    }

    internal void CheckRestored(IReadOnlyList<DresserSlot> live,IReadOnlyDictionary<uint,int> counts)
    {
        if(!Complete || Pending || slots.Any(s=>counts.GetValueOrDefault(s.Id)!=1 ||
           live.Any(x=>x.Id==s.Id || x.Slot==s.Slot)))
            throw new InvalidOperationException("取出后的投影台格位或身上数量发生变化。");
    }

    internal CabinetRun BindStorage(GearOrder[] orders,Func<uint,GearPiece> read)
    {
        if(!Complete || Pending || orders.Length!=Count)
            throw new InvalidOperationException("尚未核实全部取出结果。");
        CheckReceipts(read);
        var queue=new CabinetRun(new(orders.ToArray(),[],null));
        for(int i=0;i<Count;i++)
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
        return queue;
    }
}
