namespace CrossSort;

public sealed partial class Options
{
    public int ReserveLeveAllowances {get;set;}
}

internal sealed record LeveLine(GearOrder Order,GearDestination? Issuer,bool Accepted)
{
    internal GearLeve Task=>Order.Leve!;
    internal int Cost=>Accepted?0:Task.Cost;
}

internal sealed record LeveBatch(LeveLine[] Lines,int Allowances,int Reserve,string[] Skipped,Schedule? Pickup)
{
    // CN PlaceNameIssued to GuildleveAssignment handlers. Resolve actual
    // NPCs and coordinates from ENpcBase and Level, never by proximity.
    internal static uint Handler(uint place)=>place switch
    {
        94=>393217,107=>393218,129=>393219,39=>393220,27=>393221,51=>393222,
        271=>393223,300=>393224,218=>393225,223=>393226,90=>393227,385=>393230,
        402=>393231,263=>393234,200=>393235,206=>393236,416=>393238,
        2300=>393248,2404=>393249,2951=>393250,3706=>393251,4504=>393252,_=>0
    };
    internal int Spend=>Lines.Sum(x=>x.Cost);
    internal static LeveBatch Plan(IEnumerable<LeveLine> choices,int available,int reserve,uint zone,
        List<Store> scope,List<string> skipped)
    {
        if(available<0 || reserve<0)throw new InvalidOperationException("受理限额未就绪。");
        int remaining=Math.Max(0,available-reserve);
        var bag=scope.Single(s=>s.Key=="bag").Slots;
        int free=bag.Count(x=>x==null),fetch=0,spare=0;
        List<LeveLine> lines=[];
        // Already accepted work spends no new allowances. Group paid jobs by
        // city, then profession, without changing the selected output.
        foreach(var line in choices.OrderBy(x=>x.Cost)
            .ThenByDescending(x=>x.Order.Destination!.Territory==zone)
            .ThenBy(x=>x.Order.Destination!.Territory).ThenBy(x=>x.Task.Crafter))
        {
            var order=line.Order;
            if(!order.Source.Box || order.Leve==null || order.Destination==null ||
               order.Outputs.Length!=1 || order.Outputs[0]!=order.Target ||
               line.Task.Amount!=1 || line.Task.Rounds!=1 || line.Task.Cost!=1 ||
               !line.Accepted && line.Issuer==null || lines.Any(x=>x.Order.Item.Id==order.Item.Id))
                throw new InvalidOperationException("理符清单包含重复或不支持的来源。");
            int needs=Math.Max(spare,order.Source.ByJob?1:order.Source.Known-1);
            int pulls=fetch+(order.From.Key=="bag"?0:1);
            if(line.Cost>remaining || free<pulls+needs)
            {
                skipped.Add(order.Target.Name+" · "+(line.Cost>remaining?"额度不足或已预留":"背包空间不足"));
                continue;
            }
            fetch=pulls;spare=needs;remaining-=line.Cost;lines.Add(line);
        }
        var path=GearOrder.Pickups(lines.Select(x=>x.Order),scope,spare);
        return new(lines.ToArray(),available,reserve,skipped.ToArray(),path);
    }
}

internal sealed class LeveRun(LeveBatch plan)
{
    internal readonly LeveBatch Plan=plan;
    internal int Index {get;private set;}
    internal int Spent {get;private set;}
    internal LeveLine Current=>Plan.Lines[Index];
    private readonly Dictionary<uint,GearPiece> sources=[];
    internal bool Bind(GearPiece piece)
    {
        if(piece.Hq || !Plan.Lines.Skip(Index).Any(l=>l.Order.Item.Id==piece.Id))return false;
        return sources.TryAdd(piece.Id,piece) || sources[piece.Id]==piece;
    }
    internal bool NewlyAccepted {get;private set;}
    internal bool NeedsIssue=>!Current.Accepted && !NewlyAccepted;
    internal int Expected=>Plan.Allowances-Spent;
    internal bool CanIssue(int live,bool active)=>NeedsIssue && !active && live==Expected &&
        Current.Cost>0 && live-Current.Cost>=Plan.Reserve;
    internal bool ConfirmIssue(int live,bool active)
    {
        if(!active || !NeedsIssue || live!=Expected-Current.Cost || live<Plan.Reserve)return false;
        Spent+=Current.Cost;NewlyAccepted=true;return true;
    }
    internal bool Allows(GearOrder order,GearAction action,int live,bool active,GearPiece[] pieces)=>
        ReferenceEquals(Current.Order,order) && !NeedsIssue && active && Expected==live &&
        pieces.Length==1 && !pieces[0].Hq && (action switch
        {
            GearAction.Open=>pieces[0].Id==order.Item.Id && sources.TryGetValue(order.Item.Id,out var source) && source==pieces[0],
            GearAction.HandIn=>pieces[0].Id==order.Target.Id,
            _=>false
        });
    internal bool Complete(GearOrder order,bool accepted,bool itemPresent)
    {
        if(NeedsIssue || !ReferenceEquals(order,Current.Order) || !order.HandInVerified(accepted,itemPresent))
            throw new InvalidOperationException("未核实本项理符，不能继续下一项。");
        NewlyAccepted=false;
        return ++Index<Plan.Lines.Length;
    }
}
