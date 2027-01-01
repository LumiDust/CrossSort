namespace CrossSort;

internal sealed record DutySet(uint Id,string Name,uint Type,int Level,uint[] Items);

internal readonly record struct DutyGear(uint Id,string Name,uint Group,string GroupName,uint Slot)
{
    internal static DutyGear From(Lumina.Excel.Sheets.Item row)=>new(row.RowId,row.Name.ToString(),
        row.ClassJobCategory.RowId,row.ClassJobCategory.ValueNullable?.Name.ToString().Trim()??"",
        row.EquipSlotCategory.RowId);
}

public sealed partial class Options
{
    // 角色设置按副本独立保存。相同装备可能来自多个副本。
    public Dictionary<uint,DutySelection> DutySelections {get;set;}=[];
}

public sealed class DutySelection
{
    public uint Group {get;set;}
    public bool OnlyPicked {get;set;}
    public HashSet<uint> Picks {get;set;}=[];

    internal bool Includes(uint id,uint group)=>OnlyPicked?Picks.Contains(id):Group==0 || Group==group;

    internal void Pick(uint id,bool selected)
    {
        if(selected)Picks.Add(id);
        else Picks.Remove(id);
        if(Picks.Count==0)OnlyPicked=false;
    }

    // 搜索、待收集等显示筛选不改变分母。目录更新后不能把失效自选项当作收齐。
    internal DutyProgress Progress(ReadOnlySpan<DutyGear> gear,Func<uint,bool> seen)
    {
        int collected=0,total=0;
        foreach(var item in gear)
        {
            if(!Includes(item.Id,item.Group))continue;
            total++;
            if(seen(item.Id))collected++;
        }
        return OnlyPicked && total!=Picks.Count?default:new(collected,total);
    }
}

internal readonly record struct DutyProgress(int Collected,int Total)
{
    internal bool Complete=>Total>0 && Collected==Total;

    // 按装备基础编号去重。目录必须非空且严格递增，不能把损坏或缺页的目录视作已收齐。
    internal static DutyProgress Count(ReadOnlySpan<uint> items,Func<uint,bool> seen)
    {
        int collected=0;
        uint last=0;
        foreach(uint id in items)
        {
            if(id<=last || id>=500000)return default;
            last=id;
            if(seen(id))collected++;
        }
        return new(collected,items.Length);
    }
}

// 设置预览和自动化可能交替查询不同副本。只为已核实的目录创建观察记录。
internal sealed class DutyObservations
{
    private readonly Dictionary<uint,DutyObservation> observations=[];
    internal DutyObservation For(uint duty)
    {
        if(!observations.TryGetValue(duty,out var entry))observations[duty]=entry=new();
        return entry;
    }
    internal void Reset()=>observations.Clear();
}

// 退本后不能沿用上一轮的仓库快照。只向收藏簿写入本轮实物核对过的正向记录。
internal sealed class DutyObservation
{
    private (ulong Owner,uint Zone,uint Duty,long Stamp) key;
    private long observedAt,nextRead;
    private bool confirmed;
    private uint[]? prior;
    internal void Reset(){prior=null;confirmed=false;nextRead=0;}

    // 返回 null 时才需遍历实物。已确认结果只复用 200 ms，人物、区域或库存发生变化立即失效。
    internal bool? Cached(ulong owner,uint zone,uint duty,long stamp,long now,CollectionBook? book)
    {
        if(owner==0 || zone==0 || duty==0 || book==null || book.Owner!=owner || now-stamp<600)
        {
            Reset();
            return false;
        }
        var current=(owner,zone,duty,stamp);
        if(key!=current || now-observedAt>2500 && prior!=null)Reset();
        if(now<nextRead)return confirmed;
        key=current;
        nextRead=now+200;
        return null;
    }
    internal void Unavailable(){prior=null;confirmed=false;}
    internal bool Accept(ulong owner,uint zone,uint duty,long stamp,long now,uint[] items,CollectionBook? book)
    {
        var current=(owner,zone,duty,stamp);
        if(owner==0 || zone==0 || duty==0 || book==null || book.Owner!=owner || now-stamp<600)
        {
            Reset();
            return false;
        }
        if(prior==null || current!=key || now-observedAt>2500 || !prior.AsSpan().SequenceEqual(items))
        {
            key=current;
            observedAt=now;
            prior=items;
            confirmed=false;
            return false;
        }
        if(now-observedAt<200)return false;
        book.Record(items);
        return confirmed=true;
    }
}

internal sealed record DutySetRow(DutySet Duty,DutyProgress Progress,HashSet<uint>? Matches)
{
    internal bool Visible(uint id,int filter,bool seen)=>
        (Matches==null || Matches.Contains(id)) && (filter==0 || filter==(seen?2:1));
}

// 检索结果只影响列表和详情的可见条目，套装进度始终以完整目录为分母。
internal sealed class DutySetSearch
{
    private readonly CompanySearch search=new();
    private readonly List<CompanySearchRow> source=[];
    private readonly IReadOnlyList<DutySet> sets;
    internal DutySetSearch(IReadOnlyList<DutySet> sets,Func<uint,string> name)
    {
        this.sets=sets;
        foreach(var duty in sets)
        {
            source.Add(new(duty.Id,duty.Name,0));
            foreach(uint item in duty.Items)source.Add(new(duty.Id,name(item),(int)item));
        }
    }

    internal DutySetRow[]? Find(string query,int filter,uint type,Func<uint,bool> seen)
    {
        Dictionary<uint,HashSet<uint>>? hits=null;
        if(!string.IsNullOrWhiteSpace(query))
        {
            search.Query=query;
            if(!search.Update(source))return null;
            hits=[];
            foreach(var row in search.Results)
            {
                if(!hits.TryGetValue(row.Id,out var match))hits[row.Id]=match=[];
                match.Add((uint)row.Value);
            }
        }
        List<DutySetRow> result=[];
        foreach(var duty in sets)
        {
            if(type!=0 && type!=duty.Type)continue;
            HashSet<uint>? matches=null;
            if(hits!=null && !hits.TryGetValue(duty.Id,out matches))continue;
            if(matches?.Contains(0)==true)matches=null;
            var progress=DutyProgress.Count(duty.Items,seen);
            if(progress.Total==0 || filter switch
            {
                1=>progress.Complete,
                2=>!progress.Complete,
                3=>progress.Complete || progress.Collected==0,
                _=>false
            })continue;
            result.Add(new(duty,progress,matches));
        }
        return result.ToArray();
    }
}
