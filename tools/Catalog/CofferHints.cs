using Lumina;
using Lumina.Excel.Sheets;

internal static class CofferHints
{
    // Public ItemSupplement.csv from LuminaSupplemental. Only keep ID pairs
    // for equipment with a matching CN leve requirement or cabinet entry.
    public static void Export(GameData game,string csv,string directory)
    {
        var items=game.GetExcelSheet<Item>()!;
        var eligible=game.GetExcelSheet<Cabinet>()!.Select(row=>row.Item.RowId).ToHashSet();
        foreach(var row in game.GetExcelSheet<CraftLeve>()!)
            if(row.Leve.RowId!=0)
                foreach(var ingredient in row.Item)eligible.Add(ingredient.RowId);
        using var source=File.OpenText(csv);
        if(source.ReadLine()?.StartsWith("ItemId,SourceItemId,ItemSupplementSource,")!=true)
            throw new InvalidDataException("Expected ItemSupplement.csv");
        Dictionary<uint,SortedSet<uint>> contents=new();
        while(source.ReadLine() is {} line)
        {
            var fields=line.Split(',');
            if(fields.Length<3 || fields[2] is not ("3" or "7"))continue;
            uint id=uint.Parse(fields[0]),box=uint.Parse(fields[1]);
            if(items.GetRowOrDefault(id) is not {} reward || reward.EquipSlotCategory.RowId==0 || reward.Name.IsEmpty)continue;
            if(!contents.TryGetValue(box,out var drops))contents[box]=drops=[];
            drops.Add(id);
        }
        // Manually checked on Huiji Wiki: 原型宇宙工具箱, 兽主护臂.
        contents[48750]=[45591,45592,45593,45594,45595,45596,45597,45598,45599,45600,45601];
        contents[52652]=[50744,50745,50746,50747,50748];
        List<string> lines=[];
        foreach(var item in items)
        {
            if(!contents.TryGetValue(item.RowId,out var ids) || item.ItemAction.Value.Action.RowId is not (4647 or 29153))continue;
            string name=item.Name.ToString();
            if(!name.Contains('箱') && !name.Contains("武具"))continue;
            lines.Add(string.Join(",",new uint[]{item.RowId,(uint)ids.Count}.Concat(ids.Where(eligible.Contains))));
        }
        Directory.CreateDirectory(directory);
        File.WriteAllLines(Path.Combine(directory,"CofferHints.csv"),lines);
        Console.WriteLine($"Indexed {lines.Count} CN equipment coffers");
    }
}
