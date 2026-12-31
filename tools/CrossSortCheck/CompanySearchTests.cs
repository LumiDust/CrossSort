using CrossSort;

internal static class CompanySearchTests
{
    internal static void Run(Action<bool,string> test)
    {
        CompanySearchRow[] gear=
        [
            new(34815,"亚伊太利斯御敌项环",548),
            new(34818,"亚伊太利斯治愈项环",548),
            new(34820,"亚伊太利斯御敌手环",548)
        ];
        var search=new CompanySearch();
        foreach(var query in new[]{"项环","xianghuan","Xiang Huan","XH"})
        {
            search.Query=query;
            test(search.Update(gear) && search.Results.SequenceEqual(gear.Take(2)),
                $"company gear name and pinyin match {query}");
        }
        search.Query="yytlsydxh";
        test(search.Update(gear) && search.Results.Single()==gear[0],
            "company blacklist initials identify the correct necklace");
        search.Query="34815";
        test(search.Update(gear) && search.Results.Count==0,"company gear excludes internal ids from search");
        CompanySearchRow[] offers=[new(21072,"探险币",200),new(1,"军用战斗指南",1000)];
        foreach(var query in new[]{"探险","tanxianbi","Tan Xian Bi","tXb"})
        {
            search.Query=query;
            test(search.Update(offers) && search.Results.Single()==offers[0],
                $"company offer keeps the exact item and price for {query}");
        }
        CompanySearchRow[] changed=[offers[1]];
        test(search.Update(changed) && search.Results.Count==0,
            "company or rank changes discard previous offers even with identical search text");
        search.Query="";
        test(search.Update(changed) && search.Results.SequenceEqual(changed),
            "clearing the query restores only the current catalog");
        CompanySearchRow[] many=[..Enumerable.Repeat(gear[2],3000),gear[1]];
        search.Query="shouhuan";
        test(!search.Update(many) && search.Results.Count==0,"no stale results during pinyin indexing");
        search.Query="治愈";
        test(search.Update(many) && search.Results.Single()==gear[1],
            "Chinese gear lookup does not wait for pinyin indexing");
        search.Query="zyxh";
        for(int i=0;i<8 && !search.Update(many);i++){}
        test(search.Results.Single()==gear[1],"a match past the first screen remains searchable");
    }
}
