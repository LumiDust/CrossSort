using CrossSort;
using Lumina.Excel.Sheets;

internal static class WeaponCatalogTests
{
    internal static void Run(IEnumerable<Item> items,Func<uint,ItemFacts> facts,Action<bool,string> test)
    {
        Dictionary<uint,WeaponEntry> entries=[];
        foreach(var row in items)
        {
            if(row.EquipSlotCategory.RowId==0 || row.Name.IsEmpty)continue;
            var f=facts(row.RowId);
            var entry=WeaponCatalog.Identify(row,f);
            bool tool=f.Category is >=12 and <=32 && row.EquipSlotCategory.RowId==1;
            if(tool)
            {
                string description=row.Description.ToString();
                bool upgrade=description.StartsWith("天钢工具") || description.StartsWith("莫雯卓越工具") ||
                    description.StartsWith("宇宙工具");
                if(upgrade!=(entry is {Family:"生产采集",Replica:false}) || entry is {Replica:false} &&
                    !description.StartsWith(entry.Series+entry.Stage,StringComparison.Ordinal))
                    throw new Exception($"CN tool stage {row.RowId} {f.Name} {entry}");
            }
            else if((entry!=null)!=(f.Weapon && (f.Ultimate || f.Sub==173 || RelicWeapons.Branch(f.Sub)!=null)))
                throw new Exception($"CN weapon source {row.RowId} {f.Name} {entry}");
            if(entry==null)continue;
            if((!tool && !Groups.Weapons.Contains(f.Category)) || (entry.Job=="骑士")!=(f.Category is 2 or 11))
                throw new Exception($"CN weapon prefilter and paladin job {row.RowId} {f.Name} {entry}");
            if(entry.Id!=f.Id || entry.Job is "" or "未知职业" || entry.Job.Contains(' ') ||
               entry.Stage is "" or "阶段待核对" || entry.Rank<=0 || entry.Replica!=f.Name.Contains("（复制品）"))
                throw new Exception($"CN weapon metadata {row.RowId} {f.Name} {entry}");
            entries.Add(entry.Id,entry);
        }

        var relics=entries.Values.Where(e=>e.Family=="战斗肝武").ToArray();
        test(relics.Count(e=>!e.Replica)>=764 && relics.Count(e=>e.Replica)>=616 &&
            relics.Select(e=>e.Series).Distinct().Count()>=6 && entries[1665].Rank==1 && entries[12206].Rank==2 &&
            entries[7824].Rank<entries[7834].Rank && entries[24691].Rank<entries[24707].Rank &&
            entries[30767].Rank<entries[30785].Rank && entries[47869].Rank<entries[47006].Rank,
            $"CN battle relics {relics.Length}, same-level upgrades and first shield stage");

        var tools=entries.Values.Where(e=>e.Family=="生产采集").ToArray();
        test(tools.Count(e=>!e.Replica)>=363 && tools.Count(e=>e.Replica)>=132 &&
            tools.Select(e=>e.Job).Distinct().Count()==11 && entries[45591] is {Job:"刻木匠",Rank:1} &&
            entries[51788] is {Job:"捕鱼人",Rank:20} && !entries.ContainsKey(30440) && !entries.ContainsKey(52582),
            $"CN crafting and gathering relic tools {tools.Length}, from prototypes through final stages");

        var ultimates=entries.Values.Where(e=>e.Family=="绝武").ToArray();
        var savage=entries.Values.Where(e=>e.Family=="零式武器").ToArray();
        test(ultimates.Length>=136 && ultimates.Select(e=>e.Series).Distinct().Count()>=7 &&
            savage.Length>=292 && savage.Select(e=>e.Series).Distinct().Count()>=15 &&
            entries[52299].Series=="妖星乱舞绝境战" && entries[49658].Series=="阿卡狄亚 · 重量级" &&
            entries[52320].Job=="骑士" && entries[49679].Job=="骑士" && entries[52611].Series==entries[21493].Series &&
            !entries.ContainsKey(11524) && !entries.ContainsKey(11566) && !entries.ContainsKey(14884),
            $"CN ultimate {ultimates.Length}, savage {savage.Length}, shields and late job additions without armor");

        var paladins=entries.Values.Where(e=>e.Job=="骑士").ToArray();
        var pairs=paladins.Where(e=>e.Stage!="半成品").GroupBy(e=>(e.Series,e.Replica,e.Rank));
        test(paladins.Length>=214 && pairs.All(g=>g.Count(e=>facts(e.Id).Category==2)==g.Count(e=>facts(e.Id).Category==11)),
            $"CN {paladins.Length} paladin weapons, matching sword and shield counts per stage except unfinished blades");

        // Check every copy against its matching original independently of the
        // batch IDs, including both placements of 哑光 in localized names.
        var originals=entries.Values.Where(e=>!e.Replica).ToLookup(e=>facts(e.Id).Name);
        var copies=entries.Values.Where(e=>e.Replica).ToArray();
        foreach(var copy in copies)
        {
            string name=facts(copy.Id).Name.Replace("（复制品）","").Replace("·哑光","").Replace("哑光","");
            if(!originals[name].Any(o=>o.Job==copy.Job && o.Series==copy.Series && o.Family==copy.Family &&
                o.Rank==copy.Rank && o.Stage==copy.Stage))
                throw new Exception($"CN unmatched replica {copy.Id} {name} {copy}");
        }
        test(copies.Length>=748,$"CN {copies.Length} copies match original job, series and stage");
        var tracks=WeaponTrack.Group(entries.Values);
        test(tracks.Length>=534 && tracks.All(t=>t.Final.Length==(t.Job=="骑士"?2:1) &&
            t.Entries.All(e=>e.Job==t.Job && e.Series==t.Series && e.Rank>0 && !string.IsNullOrEmpty(e.Job))) &&
            tracks.Select(x=>x.Series).Distinct().Count()>=31,
            $"Gallery CN {entries.Count} pieces, {tracks.Length} job tracks across {tracks.Select(t=>t.Series).Distinct().Count()} series");
    }
}
