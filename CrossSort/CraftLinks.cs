namespace CrossSort;

internal enum SourceType { Other, Collect, Fish, Craft }
internal enum CraftPartner { Artisan, Vulcan, Gather, Fish, FullRun, Prepare }

internal sealed record PartnerOrder(CraftPartner Partner,uint Item,string Name,int Count,uint Recipe=0,int Yield=1)
{
    public bool Linked=>Partner is CraftPartner.FullRun or CraftPartner.Prepare;
    public bool Craft=>Linked || Partner is CraftPartner.Artisan or CraftPartner.Vulcan;
    public bool Valid=>Item>0 && Count>0 && !string.IsNullOrWhiteSpace(Name) && !Name.Any(char.IsControl) &&
        (Craft?Recipe>0 && Count<=RecipeBatch.Limit && Yield>0 &&
            (Partner!=CraftPartner.Artisan || Recipe<=ushort.MaxValue):
            Partner is CraftPartner.Gather or CraftPartner.Fish && Name is not ("next" or "alarm"));
    public string Command=>!Valid?"":Partner switch
    {
        CraftPartner.Vulcan=>$"/vulcan craft {Recipe} {Count}",
        CraftPartner.Fish=>"/gatherfish "+Name,
        CraftPartner.Gather=>"/gather "+Name,
        _=>""
    };
    public string Teamcraft=>Craft && Valid?$"{(long)Count*Yield}x {Name}":"";
}
internal readonly record struct CraftStatus(bool Artisan,bool Vulcan,bool Gather,bool? ArtisanBusy,bool? Gathering)
{
    public string Busy=>ArtisanBusy==true?"Artisan 正在制作或处理队列":
        Gathering==true?"GatherBuddy 或 Vulcan 正在执行任务":"";
    public string Block=>Busy!=""?Busy:Artisan && !ArtisanBusy.HasValue?"Artisan 状态未知":
        Gather && !Gathering.HasValue?"GatherBuddy 状态未知":"";
}

internal sealed record RecipeNeeds(Dictionary<uint,Restock.Demand> Items,int Ready,int Take,int Short,int Craftable)
{
    internal static RecipeNeeds Read(RecipeBatch batch,StockIndex index,Options options,
        IReadOnlyDictionary<uint,int> crystals,IReadOnlyDictionary<uint,int> held)
    {
        var supplies=batch.DirectNeeds().Needs;
        var rows=supplies.ToDictionary(p=>p.Key,p=>Restock.Count(index,options,p.Key,p.Value));
        int crafts=batch.Recipe.Materials.Where(p=>p.Value>0).Select(p=>rows[p.Key].Bag/p.Value)
            .Concat(crystals.Where(p=>p.Value>0).Select(p=>held.GetValueOrDefault(p.Key)/p.Value)).DefaultIfEmpty().Min();
        return new(rows,rows.Count(p=>p.Value.Bag>=supplies[p.Key]),
            rows.Count(p=>p.Value.Take>0),rows.Count(p=>p.Value.Short>0),crafts);
    }
    internal string MissingText(Func<uint,string> name)=>string.Join("\n",Items.Where(p=>p.Value.Short>0)
        .Select(p=>$"{p.Value.Short}x {name(p.Key)}"));
}
