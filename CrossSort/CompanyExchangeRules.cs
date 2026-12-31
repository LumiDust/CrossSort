using System.Globalization;

namespace CrossSort;

internal readonly record struct CompanyBalance(int Seals,int Items);
internal enum CompanySettlement { Pending,Exact,Invalid }

internal static class CompanyExchangeRules
{
    internal const uint Venture=21072;

    // 国服商店按 0 起算的军衔索引存储，GCScripShopItem 的军衔行号从 1 开始。
    internal static bool MatchesRank(uint index,int rank)=>rank is >=1 and <=18 && index==(uint)(rank-1);
    internal static int Quantity(CompanyBalance before,int keep,int limit,int price,int room)
    {
        if(keep<0 || before.Seals<=keep || before.Items<0 || price<=0 || room<=0 || limit is <1 or >99)return 0;
        return Math.Min(Math.Min(limit,room),(before.Seals-keep)/price);
    }

    internal static CompanySettlement Settlement(CompanyBalance before,CompanyBalance expected,CompanyBalance live)
    {
        if(live==expected)return CompanySettlement.Exact;
        if((live.Seals!=before.Seals && live.Seals!=expected.Seals) ||
           (live.Items!=before.Items && live.Items!=expected.Items))return CompanySettlement.Invalid;
        return CompanySettlement.Pending;
    }

    // 国服 Addon 3290 使用物品名称、数量、带千分位的总价。不可仅搜索关键字。
    internal static bool Matches(string prompt,string name,int quantity,int cost)
    {
        if(name.Length==0 || quantity is <1 or >99 || cost<=0)return false;
        string expected=$"“{name}”×{quantity}需要提交{cost.ToString("N0",CultureInfo.InvariantCulture)}张军票。\n要交换吗？";
        return prompt.ReplaceLineEndings("\n")==expected;
    }
}
