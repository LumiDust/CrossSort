using System.Globalization;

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
}
