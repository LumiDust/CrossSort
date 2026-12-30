using CrossSort;

internal static class CompanyExchangeTests
{
    internal static void Run()
    {
        static void Check(bool value,string message)
        {
            if(!value)throw new InvalidOperationException("军票兑换 · "+message);
        }
        var before=new CompanyBalance(12450,17);
        Check(CompanyExchangeRules.Quantity(before,10000,99,200,500)==12,"只使用超出保留值的军票");
        Check(CompanyExchangeRules.Quantity(before,10000,2,200,500)==2,"尊重单次上限");
        Check(CompanyExchangeRules.Quantity(before,10000,99,200,3)==3,"按实际空位限制");
        Check(CompanyExchangeRules.Quantity(before,12400,99,200,3)==0,"不足一件不购买");
        foreach(int limit in new[]{-1,0,100,int.MaxValue})
            Check(CompanyExchangeRules.Quantity(before,0,limit,1,999)==0,"无效数量不购买");
        Check(CompanyExchangeRules.Quantity(before,-1,1,200,1)==0 &&
              CompanyExchangeRules.Quantity(before,0,1,0,1)==0,"错误预算和单价均拒绝");
        var expected=new CompanyBalance(10050,29);
        Check(CompanyExchangeRules.Settlement(before,expected,expected)==CompanySettlement.Exact,"金额与到账数量一致");
        Check(CompanyExchangeRules.Settlement(before,expected,before)==CompanySettlement.Pending &&
              CompanyExchangeRules.Settlement(before,expected,new(10050,17))==CompanySettlement.Pending &&
              CompanyExchangeRules.Settlement(before,expected,new(12450,29))==CompanySettlement.Pending,"不得在延迟到账时重新提交");
        Check(CompanyExchangeRules.Settlement(before,expected,new(10049,29))==CompanySettlement.Invalid &&
              CompanyExchangeRules.Settlement(before,expected,new(10050,30))==CompanySettlement.Invalid,"多扣或额外入包均停止");
        const string prompt="“探险币”×12需要提交2,400张军票。\n要交换吗？";
        Check(CompanyExchangeRules.Matches(prompt,"探险币",12,2400),"国服 3290 模板");
        Check(!CompanyExchangeRules.Matches(prompt,"探险币",1,2400) &&
              !CompanyExchangeRules.Matches(prompt,"探险币",12,400) &&
              !CompanyExchangeRules.Matches(prompt,"币",12,2400) &&
              !CompanyExchangeRules.Matches(prompt+"请确认","探险币",12,2400) &&
              !CompanyExchangeRules.Matches("确定要交换吗？","探险币",12,2400),"不确认无关、内容不同或带警告的弹窗");
    }
}
