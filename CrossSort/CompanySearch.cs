using TinyPinyin;

namespace CrossSort;

internal readonly record struct CompanySearchRow(uint Id,string Name,int Value);

// 名称可直接检索，首次输入拼音时分帧准备索引。搜索只返回候选，不修改已选物品。
internal sealed class CompanySearch
{
    private IReadOnlyList<CompanySearchRow>? catalog;
    private (string Full,string Initials)[]? keys;
    private int indexed;
    private string? lastQuery;
    private readonly List<CompanySearchRow> matches=[];
    internal string Query="";
    internal bool ResetScroll;
    internal IReadOnlyList<CompanySearchRow> Results {get;private set;}=[];

    internal bool Update(IReadOnlyList<CompanySearchRow> source)
    {
        if(!ReferenceEquals(catalog,source))
        {
            catalog=source;
            keys=null;
            indexed=0;
            lastQuery=null;
        }
        if(lastQuery==Query)return true;
        ResetScroll=true;
        matches.Clear();
        string text=Query.Trim();
        if(text.Length==0)
        {
            Results=source;
            lastQuery=Query;
            return true;
        }
        Results=matches;
        bool latin=text.AsSpan().IndexOfAnyInRange('a','z')>=0 || text.AsSpan().IndexOfAnyInRange('A','Z')>=0;
        if(latin)
        {
            keys??=new (string,string)[source.Count];
            int end=Math.Min(indexed+1024,source.Count);
            for(;indexed<end;indexed++)
            {
                string name=source[indexed].Name;
                keys[indexed]=(PinyinHelper.GetPinyin(name,""),PinyinHelper.GetPinyinInitials(name));
            }
            if(indexed<source.Count)
            {
                lastQuery=null;
                return false;
            }
        }
        var phonetic=latin?text.Replace(" ","").Replace("'",""):"";
        for(int i=0;i<source.Count;i++)
        {
            if(source[i].Name.Contains(text,StringComparison.OrdinalIgnoreCase) ||
               latin && (keys![i].Full.Contains(phonetic,StringComparison.OrdinalIgnoreCase) ||
                         keys[i].Initials.Contains(phonetic,StringComparison.OrdinalIgnoreCase)))
                matches.Add(source[i]);
        }
        lastQuery=Query;
        return true;
    }
}
