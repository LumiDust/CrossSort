using CrossSort;
using Lumina.Excel.Sheets;

internal static class DutyGearCatalogTests
{
    internal static void Run(Action<bool,string> test)
    {
        var catalog=DutyGearCatalog.Items;
        test(catalog.Count>=240 && catalog.All(p=>p.Key>0 && p.Value.Length>0 &&
            p.Value.All(id=>id is >=100 and <500000) && p.Value.SequenceEqual(p.Value.Distinct().Order())),
            "Duty gear catalog has stable nonempty checklists of unique base IDs");
        test(!catalog.ContainsKey(0) && !catalog.ContainsKey(uint.MaxValue) &&
            !catalog.ContainsKey(38) && !catalog.ContainsKey(101192),
            "Unknown duties, non-equipment-only rewards and non-CFC rows cannot report completion");
        test(catalog.TryGetValue(786,out var scope) &&
            scope.SequenceEqual(Enumerable.Range(34810,20).Select(id=>(uint)id)),
            "The Aitiascope has only its 20 equippable drops, excluding 12 other rewards");
        test(catalog[2].Contains(31420u) && catalog[3].Contains(31420u) && catalog[4].Contains(31420u),
            "Equipment shared by multiple dungeons counts toward each matching duty");
    }

    internal static void Rows(Action<bool,string> test,Lumina.GameData sheets)
    {
        var duties=sheets.GetExcelSheet<ContentFinderCondition>() ?? throw new InvalidDataException("Missing ContentFinderCondition sheet");
        var items=sheets.GetExcelSheet<Item>() ?? throw new InvalidDataException("Missing Item sheet");
        test(DutyGearCatalog.Items.Keys.All(id=>duties.GetRowOrDefault(id) is {} duty &&
             !duty.Name.IsEmpty && duty.ContentType.RowId is 2 or 4 or 5 or 28),
             "CN duty gear keys resolve to named local combat duties");
        test(DutyGearCatalog.Items.Values.SelectMany(ids=>ids).Distinct().All(id=>
             items.GetRowOrDefault(id) is {} item && !item.Name.IsEmpty && item.StackSize==1 &&
             item.EquipSlotCategory.RowId is not (0 or 6 or 17) && item.LevelEquip>0 && item.ClassJobCategory.RowId>0),
             "CN duty gear IDs resolve to wearable gear, without belts, soul crystals, currency or consumables");
    }
}
