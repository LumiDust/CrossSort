using System.Numerics;

namespace CrossSort;

public enum RepairMethod { Self, Vendor, Manual }
public sealed partial class Options
{
    public RepairMethod CabinetRepair {get;set;}
}

internal sealed record RepairLine(GearOrder Order,GearPiece Piece,int Grade,int ReferenceCost,string Requirement)
{
    internal bool Matches(GearPiece current,bool repaired)=>repaired
        ? !CabinetDurability.NeedsRepair(current.Condition) && (Piece with {Condition=current.Condition})==current
        : current==Piece && CabinetDurability.NeedsRepair(current.Condition);

    internal static uint[] Worn(IReadOnlyDictionary<uint,ushort> records,IEnumerable<uint> selection)=>
        selection.Distinct().Where(id=>records.TryGetValue(id,out var condition) &&
            CabinetDurability.NeedsRepair(condition)).ToArray();

    // Only the exact items in the confirmed repair plan may be handed over.
    internal static CabinetRun Storage(RepairLine[] lines,Func<GearOrder,GearPiece> read)
    {
        if(lines.Length==0 || lines.Select(l=>l.Piece.Id).Distinct().Count()!=lines.Length)
            throw new InvalidOperationException("修理清单为空或重复。");
        var run=new CabinetRun(new(lines.Select(l=>l.Order).ToArray(),[],null));
        foreach(var line in lines)
        {
            var order=line.Order;
            if(order.From.Key!="bag" || order.Source.Box || order.Leve!=null || order.Item.Hq ||
               order.Item.Id!=line.Piece.Id || order.Outputs.Length!=1 ||
               order.Outputs[0].Id!=line.Piece.Id || order.Outputs[0].Cabinet==null)
                throw new InvalidOperationException("仅可收纳已确认的背包普通品质装备。");
            var current=read(order);
            if(!line.Matches(current,true) || !run.Bind(current))
                throw new InvalidOperationException(order.Target.Name+" 的位置、耐久或属性与修理计划不符。");
        }
        return run;
    }

    // Reserve the lowest suitable grade for each item. Never count one dark matter twice.
    internal static int Reserve(int minimum,int[] stock)
    {
        if(minimum<=0)return 0;
        for(int i=minimum;i<stock.Length;i++)
            if(stock[i]>0){stock[i]--;return i;}
        return 0;
    }

    internal const uint Service=720915;
    // CN town placements. Only walk to a marker. The spawned actor and service
    // are verified independently before interacting or spending gil.
    internal static readonly (uint Zone,uint Actor,Vector3 At)[] Shops=[
        (132,1000394,new(24.85f,-8,93.20f)), (133,1001277,new(152.76f,15.67f,-129.41f)),
        (133,1000395,new(-184.74f,9.30f,-98.28f)), (128,1003251,new(17.72f,40.2f,3.95f)),
        (128,1003255,new(10.80f,44.5f,160.33f)), (129,1001206,new(-247.12f,16.19f,51.87f)),
        (130,1004416,new(32.88f,7,-81.30f)), (130,1004415,new(-155.95f,12.1f,-24.50f)),
        (131,1004420,new(135.89f,4.01f,0.44f)), (628,1018992,new(36.79f,4,70.57f)),
        (628,1019010,new(-4.24f,0.06f,-63.99f)), (819,1027851,new(-3.83f,-7.70f,124.28f)),
        (819,1031421,new(55.56f,1.71f,249.22f)), (962,1037095,new(-90.05f,3.90f,7.95f)),
        (962,1037051,new(60.77f,5.13f,-75.32f)), (1185,1048379,new(-18.11f,-9.54f,69.50f))];
}
