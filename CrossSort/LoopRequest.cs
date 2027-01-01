using System.Globalization;

namespace CrossSort;

internal enum LoopChannel { Duty,Inventory,Desynth }

// 每种协议各自解析和轮询。低版本接口不能提交或驱动带分类的分解操作。
internal sealed record LoopRequest(string Id,ulong Owner,int Action,LoopAccess Access)
{
    internal LoopChannel Channel {get;private init;}
    internal bool IsInventory=>Channel!=LoopChannel.Duty;
    internal DesynthOptions? Desynth {get;private init;}
    internal SupplyKit? RestockKit {get;private init;}
    internal bool Accepts(string id,LoopChannel channel)=>Id==id && Channel==channel;

    // 未设置过目标的角色也可以按默认件数精炼已穿戴的装备。
    internal bool Matches(ulong owner,LoopAccess? access)=>Owner==owner &&
        (IsInventory || (Action==2 ? Access.MateriaLimit==(access?.MateriaLimit??LoopAccess.EquippedSlots) : Access==access));

    internal static LoopRequest? ParseInventory(string? raw,ulong owner,bool advanced=false)
    {
        if(owner==0 || raw is not {Length: >=36 and <=4096})return null;
        var p=raw.Split('|',16);
        if((advanced?p.Length!=15:p.Length is not (5 or 8)) || p[0].Length!=32 ||
           !Guid.TryParseExact(p[0],"N",out var id) || id==Guid.Empty ||
           p[1].Length is <1 or >20 || !p[1].All(char.IsAsciiDigit) ||
           !ulong.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out var user) || user!=owner)return null;
        if(p[2]=="4" && p.Length>=8)
        {
            DesynthOptions? options=null;
            if(advanced)
            {
                if(!Number(p[8],0,255,out int mask) || !Number(p[10],0,50,out int margin) ||
                   p[9] is not ("0" or "1") || p[11] is not ("0" or "1") ||
                   p[12] is not ("0" or "1") || p[13] is not ("0" or "1") ||
                   p[14] is not ("0" or "1") || p[13]=="1" && p[12]=="0")return null;
                options=new(mask,p[9]=="1",margin,p[11]=="1",p[12]=="1",p[13]=="1",p[14]=="1");
            }
            bool category=options is {Mask:>0};
            if(!Number(p[3],category?0:20,category?0:999999,out int item) ||
               !Number(p[4],category?0:1,99,out int limit) ||
               !Number(p[5],1,9999,out int min) || !Number(p[6],min,9999,out int max) ||
               p[7] is not ("0" or "1"))return null;
            return new(p[0],owner,4,new LoopAccess
            {
                DesynthId=(uint)item,DesynthLimit=limit,DesynthMinLevel=min,
                DesynthMaxLevel=max,DesynthCommonOnly=p[7]=="1"
            }){Channel=advanced?LoopChannel.Desynth:LoopChannel.Inventory,Desynth=options};
        }
        if(p[2]!="5" || p.Length!=5 || !Number(p[3],0,140,out int slots))return null;
        var rows=p[4].Split(',',141);
        if(rows.Length>140)return null;
        var kit=new SupplyKit{Id=id};
        foreach(var entry in rows)
        {
            var row=entry.Split(':',5);
            if(row.Length!=4 || !Number(row[0],20,999999,out int item) ||
               !Number(row[1],1,999999,out int total) || !Number(row[2],0,total,out int nq) ||
               !Number(row[3],0,total-nq,out int hq) ||
               !kit.Items.TryAdd((uint)item,new KitAmount(total,Hq:hq,Nq:nq)))return null;
        }
        return new(p[0],owner,5,new LoopAccess{RestockFreeSlots=slots}){Channel=LoopChannel.Inventory,RestockKit=kit};

        static bool Number(string s,int min,int max,out int value)
        {
            value=0;
            return s.Length is >=1 and <=6 && s.All(char.IsAsciiDigit) &&
                int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out value) && value>=min && value<=max;
        }
    }

    internal static LoopRequest? Parse(string? raw,ulong owner,LoopAccess? access)
    {
        if(raw is not {Length: >=36 and <=55} || owner==0)return null;
        var parts=raw.Split('|');
        if(parts.Length!=3 || parts[0].Length!=32 || !Guid.TryParseExact(parts[0],"N",out var id) || id==Guid.Empty ||
            !ulong.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out var user) || user!=owner ||
            parts[2].Length!=1)return null;
        var action=parts[2][0]-'0';
        access??=new();
        bool allowed=action switch
        {
            2=>access.CanExtract(0),
            3=>access.CofferId is >0 and <1000000 && access.CofferLimit is >=1 and <=99,
            4=>access.DesynthId is >0 and <1000000 && access.DesynthLimit is >=1 and <=99 &&
                LoopAccess.ValidRange(access.DesynthMinLevel,access.DesynthMaxLevel),
            5=>access.RestockFreeSlots is >=0 and <=140 &&
                Guid.TryParseExact(access.Kit,"N",out var kit) && kit!=Guid.Empty,
            _=>false
        };
        return allowed?new(parts[0],owner,action,access with {}):null;
    }
}
