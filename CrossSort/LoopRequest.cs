using System.Globalization;

namespace CrossSort;

// V2 的调用者只能指定动作，不能传入物品、数量或清单覆盖角色授权。
internal sealed record LoopRequest(string Id,ulong Owner,int Action,LoopAccess Access)
{
    internal static LoopRequest? Parse(string? raw,ulong owner,LoopAccess? access)
    {
        if(raw is not {Length: >=36 and <=55} || access==null || owner==0)return null;
        var parts=raw.Split('|');
        if(parts.Length!=3 || !Guid.TryParseExact(parts[0],"N",out var id) || id==Guid.Empty ||
            !ulong.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out var user) || user!=owner ||
            parts[2].Length!=1)return null;
        var action=parts[2][0]-'0';
        bool allowed=action switch
        {
            2=>access.AllowMateria,
            3=>access.AllowCoffer && access.CofferId>0 && access.CofferLimit is >=1 and <=99,
            4=>access.AllowDesynth && access.DesynthId>0 && access.DesynthLimit is >=1 and <=99,
            5=>access.AllowRestock && Guid.TryParseExact(access.Kit,"N",out var kit) && kit!=Guid.Empty,
            _=>false
        };
        return allowed?new(parts[0],owner,action,access with {}):null;
    }
}
