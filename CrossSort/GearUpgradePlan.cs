using System.Globalization;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace CrossSort;

internal readonly record struct GearUpgradeMove(InventoryType Source,int Slot,int Target,
    uint ItemId,uint PreviousId,int OldLevel,int NewLevel)
{
    public string Encode()=>FormattableString.Invariant(
        $"{(uint)Source}|{Slot}|{Target}|{ItemId}|{PreviousId}|{OldLevel}|{NewLevel}");
}

// 一次读取只给出一步。下一次查询必须根据换装后的真实穿戴重新规划，尤其是两枚戒指。
internal sealed class GearUpgradePlan
{
    public uint[] Equipped { get; }=new uint[14];
    public HashSet<uint> ProtectedIds { get; }=[];
    public GearUpgradeMove? Next { get; private set; }
    private readonly int[] levels=new int[14];
    private uint mainHand;
    private bool multiSlotArmor;

    public static bool Accepts(string? request,ulong owner,uint job)
    {
        if(request is not {Length:>=3 and <=24} || owner==0 || job is 0 or >255)return false;
        int p=request.IndexOf('|');
        // 数字解析器会忽略结尾的 NUL，先限定两段十进制字段的字符和长度。
        return p is >=1 and <=20 && request.Length-p-1 is >=1 and <=3 &&
            !request.AsSpan(0,p).ContainsAnyExceptInRange('0','9') &&
            !request.AsSpan(p+1).ContainsAnyExceptInRange('0','9') &&
            ulong.TryParse(request.AsSpan(0,p),NumberStyles.None,CultureInfo.InvariantCulture,out var who) && who==owner &&
            uint.TryParse(request.AsSpan(p+1),NumberStyles.None,CultureInfo.InvariantCulture,out var which) && which==job;
    }

    public static int Level(Item row,int cap)
    {
        int level=(int)row.LevelItem.RowId;
        // 成长耳坠的表值是满级装等。55/56 为随等级和职业变化的主、副属性。
        for(int i=0;i<row.BaseParam.Count;i++)
            if(row.BaseParam[i].RowId is 55 or 56)
                return cap>0?Math.Min(cap,level):throw new InvalidOperationException("无法核实成长装备的实际品级。");
        return level;
    }

    private static int Target(uint category)=>category switch
    {
        13=>0,12=>11,
        >=1 and <=5 or >=7 and <=11=>(int)category-1,
        15 or 16 or >=19 and <=23=>3,18=>6, // 连体装仅参与保护
        _=>-1
    };

    internal static bool MatchesPage(InventoryType page,uint category)=>(uint)page<4 || Target(category) switch
    {
        0=>page==InventoryType.ArmoryMainHand,1=>page==InventoryType.ArmoryOffHand,
        2=>page==InventoryType.ArmoryHead,3=>page==InventoryType.ArmoryBody,
        4=>page==InventoryType.ArmoryHands,6=>page==InventoryType.ArmoryLegs,
        7=>page==InventoryType.ArmoryFeets,8=>page==InventoryType.ArmoryEar,
        9=>page==InventoryType.ArmoryNeck,10=>page==InventoryType.ArmoryWrist,
        11=>page==InventoryType.ArmoryRings,
        _=>false
    };

    internal static bool Eligible(Item row,uint job,uint parent,int level)
    {
        if(Target(row.EquipSlotCategory.RowId)<0 || row.LevelEquip==0 || row.LevelEquip>level ||
           row.ClassJobCategory.RowId==0 || row.RequiredPvpRank>0 || row.IsPvP || row.Name.IsEmpty)return false;
        // 主手可能引起换职。只接受当前职业或其基础职业的武器，仍须由客户端核实可穿。
        return row.EquipSlotCategory.RowId is not (1 or 13) ||
            row.ClassJobUse.RowId!=0 && (row.ClassJobUse.RowId==job || row.ClassJobUse.RowId==parent);
    }

    public void Wear(int target,uint itemId,uint category,int level)
    {
        int slot=Target(category);
        if(target!=13 && (slot<0 || target!=slot && !(target==12 && slot==11) || level<=0))
            throw new InvalidOperationException("当前穿戴部位与物品数据不符。");
        Equipped[target]=itemId;
        levels[target]=level;
        if(target==0)mainHand=category;
        if(category>13 && target!=13)multiSlotArmor=true;
    }

    public void Consider(InventoryType source,int slot,uint itemId,uint category,int level,bool unique,bool usable)
    {
        int target=Target(category);
        if(target<0)return;
        uint id=itemId%1_000_000;
        if(category==12 && levels[12]<levels[11])target=12;
        if(level<=levels[target])return;
        // 保护比自动换装更保守。即使是暂时损坏的装备、备选、不同品质也保护同编号全部副本。
        ProtectedIds.Add(id);
        if(!usable || category>13 || multiSlotArmor && target is >=2 and <=7 ||
           category==12 && unique && Equipped[23-target]%1_000_000==id ||
           category==13 && Equipped[1]!=0 || category is 1 or 2 && mainHand==13)return;

        // 先换提升最大的部位，品级相同优先 HQ。相同品级绝不换下当前装备。
        int gain=level-levels[target];
        if(Next is {} best)
        {
            int bestGain=best.NewLevel-best.OldLevel;
            if(gain<bestGain || gain==bestGain && (level<best.NewLevel ||
               level==best.NewLevel && (itemId<1_000_000 || best.ItemId>=1_000_000)))return;
        }
        Next=new(source,slot,target,itemId,Equipped[target],levels[target],level);
    }
}
