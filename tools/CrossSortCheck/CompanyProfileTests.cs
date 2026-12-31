using CrossSort;
using Newtonsoft.Json;

internal static class CompanyProfileTests
{
    internal static void Run(Action<bool,string> test)
    {
        var profile=new CompanyProfile();
        var first=CompanyTask.ParseGeneral(profile.Request(21,1,false)!)!;
        test(first.Slots==140 && first.Delivery(null).Limit==1 && first.Delivery(null).Target(34815,548) &&
             profile.Request(21,1,true)==null,"company page defaults to a single bag delivery and no purchase");
        profile.Blacklist.Add(34815);
        profile.MinLevel=540;
        profile.MaxLevel=550;
        profile.UseSlots=true;
        profile.AtMostSlots=0;
        var encoded=JsonConvert.SerializeObject(new Dictionary<ulong,CompanyProfile>{{21,profile},{22,new()}});
        var saved=JsonConvert.DeserializeObject<Dictionary<ulong,CompanyProfile>>(encoded)!;
        var next=CompanyTask.ParseGeneral(saved[21].Request(21,1,false)!)!;
        var rules=next.Delivery(null);
        test(first.Id!=next.Id && !rules.Target(34815,548) && rules.Target(34816,540) &&
             rules.Target(34816,550) && !rules.Target(34816,551) && saved[22].Blacklist.Count==0,
             "company page keeps per-character exclusion IDs and inclusive level bounds after reload");
        test(next.Slots==1 && next.NeedsDelivery(null,0,0) && !next.NeedsDelivery(null,0,1),
             "company page full bag threshold stops after a slot is freed");
        profile.AtMostSlots=140;
        test(profile.Request(21,1,false)==null,"company page rejects invalid slot limit");
        profile.UseSlots=false;
        profile.Blacklist=Enumerable.Range(1,513).Select(i=>(uint)i).ToHashSet();
        test(profile.Request(21,1,false)==null,"company page never truncates exclusions");
        profile.Blacklist=null!;
        test(profile.Request(21,1,false)==null,"company page refuses missing exclusion list");
        profile.Product=21072;
        profile.Reserve=36882;
        profile.Threshold=37082;
        var purchase=CompanyTask.ParseGeneral(profile.Request(21,1,true)!);
        test(purchase is {Product:21072,Quantity:1,Reserve:36882,Threshold:37082,Slots:0} &&
             purchase.Allowed(null,21,1) && !purchase.Allowed(null,22,1),
             "company page purchase passes its own product and limits through the common request parser");
        profile.Threshold=profile.Reserve;
        test(profile.Request(21,1,true)==null,"company page rejects purchase threshold at reserve");
    }
}
