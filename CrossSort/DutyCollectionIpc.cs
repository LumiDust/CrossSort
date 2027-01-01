using System.Globalization;
using System.Text.Json;

namespace CrossSort;

internal static class DutyCollectionIpc
{
    internal const string Unknown="unknown";

    internal static bool TryParse(string? request,ulong owner,out uint condition)
    {
        condition=0;
        if(owner==0 || request is not {Length:>=3 and <=31})return false;
        var input=request.AsSpan();
        int split=input.IndexOf('|');
        if(split is <1 or >20 || input.Length-split-1 is <1 or >10)return false;
        var who=input[..split];
        var duty=input[(split+1)..];
        return !who.ContainsAnyExceptInRange('0','9') && !duty.ContainsAnyExceptInRange('0','9') &&
            ulong.TryParse(who,NumberStyles.None,CultureInfo.InvariantCulture,out var id) && id==owner &&
            uint.TryParse(duty,NumberStyles.None,CultureInfo.InvariantCulture,out condition) && condition!=0;
    }

    internal static string Progress(int collected,int total)=>total>0 && collected>=0 && collected<=total
        ?FormattableString.Invariant($"{collected}|{total}"):Unknown;

    // V2 返回同一副本的完整目录，不使用本地窗口的搜索或自选范围。
    internal static string Details(ulong owner,DutySet duty,DutyGear[] gear,CollectionBook? book)
    {
        if(owner==0 || book==null || book.Owner!=owner || duty.Id==0 ||
           gear.Length==0 || gear.Length!=duty.Items.Length)return Unknown;
        uint last=0;
        for(int i=0;i<gear.Length;i++)
        {
            var item=gear[i];
            if(item.Id!=duty.Items[i] || item.Id<=last || item.Id>=500000 || item.Slot==0 ||
               item.Group==0 || string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.GroupName))
                return Unknown;
            last=item.Id;
        }
        return JsonSerializer.Serialize(new
        {
            owner=owner.ToString(CultureInfo.InvariantCulture),
            duty=duty.Id,
            items=gear.Select(g=>new
            {
                id=g.Id,name=g.Name,group=g.Group,groupName=g.GroupName,collected=book.Has(g.Id)
            })
        });
    }
}
