using CrossSort;

internal static class ExchangeCatalogTests
{
    internal static void Run(LiveRules rules,Action<bool,string> test)
    {
        int scans=0,warnings=0;
        var failed=new LiveRules(_=>null,()=>[],()=>{scans++;throw new InvalidOperationException();},_=>warnings++);
        test(scans==0 && failed.Exchanges.ForToken(21197).Count==0 &&
            failed.Exchanges.ForReward(20959).Count==0 && scans==1 && warnings==1,
            "Exchange table is lazy and a failed read stays unavailable without repeated scans");

        var catalog=rules.Exchanges;
        var dragon=catalog.ForReward(20959).Single();
        test(ReferenceEquals(catalog,rules.Exchanges) && dragon is {Token:21197,Cost:1,Rewards:[20959,20974]} &&
            catalog.ForReward(20974).Single()==dragon && catalog.ForToken(21197).Count(x=>x==dragon)==1,
            "CN dragon totem buys both paladin weapons once, including the shield in the second reward slot");

        var sword=catalog.ForReward(11510);
        var shield=catalog.ForReward(11523);
        test(sword.Count==2 && shield.Count==2 &&
            sword.Any(x=>x is {Token:12684,Cost:5,Rewards:[11510]}) &&
            shield.Any(x=>x is {Token:12684,Cost:3,Rewards:[11523]}) &&
            sword.Intersect(shield).Single() is {Token:12684,Cost:8,Rewards:[11510,11523]},
            "CN Gordian sword, shield and complete set remain three separate payment options");
        test(catalog.ForReward(52320).Single() is {Token:52321,Cost:1,Rewards:[52299,52320]} &&
            catalog.ForReward(49679).Single() is {Token:49763,Cost:8,Rewards:[49658,49679]} &&
            catalog.ForReward(52611).Any(o=>o.Token==21784),
            "CN latest ultimate and savage shields have no invented single trade, later jobs are indexed");

        uint[] ultimate=[21197,23175,28633,36810,38951,44743,52321];
        uint[] savage=[12684,14311,16556,19121,21784,23973,27403,29030,32143,35826,38384,40306,43552,46735,49763];
        int Check(uint[] tokens)
        {
            HashSet<uint> complete=[];
            foreach(uint id in tokens)
            {
                var choices=catalog.ForToken(id);
                if(choices.Count==0 || choices.DistinctBy(o=>(o.Cost,o.Rewards[0],o.Rewards.ElementAtOrDefault(1))).Count()!=choices.Count)
                    throw new Exception($"CN duplicate or missing offers for token {id}");
                foreach(var offer in choices)
                {
                    if(offer.ShopId==0 || offer.Token!=id || offer.Rewards.Length is <1 or >2 ||
                       offer.Rewards.Distinct().Count()!=offer.Rewards.Length ||
                       offer.Cost is <=0 or >999)
                        throw new Exception($"CN invalid exchange row for token {id}");
                    foreach(var reward in offer.Rewards)
                    {
                        if(reward==0 || !catalog.ForReward(reward).Contains(offer))
                            throw new Exception($"CN missing reward index for token {id}, item {reward}");
                        complete.Add(reward);
                    }
                }
            }
            return complete.Count;
        }
        int ultimates=Check(ultimate),raids=Check(savage);
        test(ultimates>=136 && raids>=292,
            $"CN gallery covers {ultimates} ultimate and {raids} savage weapons and shields");
        test(new uint[]{0,11524,11566,1665,30785,47006,51088,51788,49504,27015,1602}.All(id=>catalog.ForReward(id).Count==0) &&
            new uint[]{0,1,19,1665,11510,20959,30785}.All(id=>catalog.ForToken(id).Count==0),
            "CN exchange planning excludes armor, relics, replicas, tools, currencies and prerequisite equipment");
    }
}
