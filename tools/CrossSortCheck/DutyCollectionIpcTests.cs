using CrossSort;
using System.Text.Json;

internal static class DutyCollectionIpcTests
{
    internal static void Rows(Action<bool,string> test,Lumina.GameData sheets)
    {
        var items=sheets.GetExcelSheet<Lumina.Excel.Sheets.Item>()!;
        var duties=sheets.GetExcelSheet<Lumina.Excel.Sheets.ContentFinderCondition>()!;
        var book=new CollectionBook("",91);
        test(DutyGearCatalog.Items.All(entry=>
        {
            var row=duties.GetRow(entry.Key);
            var duty=new DutySet(entry.Key,row.Name.ToString(),row.ContentType.RowId,row.ClassJobLevelRequired,entry.Value);
            var gear=entry.Value.Select(items.GetRow).Select(DutyGear.From).ToArray();
            var payload=DutyCollectionIpc.Details(91,duty,gear,book);
            if(payload=="unknown" || payload.Length>524288 || gear.Length>1024)return false;
            using var response=JsonDocument.Parse(payload);
            return response.RootElement.GetProperty("items").EnumerateArray()
                .Select(item=>item.GetProperty("id").GetUInt32()).SequenceEqual(entry.Value);
        }),"Collection V2 preserves every CN duty checklist with valid wearable job group names");
    }

    internal static void Run(Action<bool,string> test)
    {
        test(DutyCollectionIpc.TryParse("22|786",22,out uint id) && id==786,
            "collection query uses character and ContentFinderCondition ID");
        test(DutyCollectionIpc.TryParse("18446744073709551615|4294967295",ulong.MaxValue,out id) && id==uint.MaxValue,
            "collection query accepts full unsigned identifiers");
        test(!DutyCollectionIpc.TryParse("22|786",23,out _) && !DutyCollectionIpc.TryParse("0|786",0,out _),
            "collection query rejects other or logged-out characters");
        string?[] invalid=[null,"","22|","22","22|0","|786","22|+1","22|1\0","22| 786","22||786",
            "22|786|1","22|-1","22|4294967296","18446744073709551616|786","22|７８６","22|\n786"];
        test(invalid.All(x=>!DutyCollectionIpc.TryParse(x,22,out _)),
            "malformed collection requests are rejected");
        test(DutyCollectionIpc.Progress(0,20)=="0|20" && DutyCollectionIpc.Progress(19,20)=="19|20" &&
            DutyCollectionIpc.Progress(20,20)=="20|20","collection IPC separates zero, partial and complete");
        test(DutyCollectionIpc.Progress(0,0)=="unknown" && DutyCollectionIpc.Progress(-1,5)=="unknown" &&
            DutyCollectionIpc.Progress(5,4)=="unknown","empty or invalid collection progress stays unknown");

        var duty=new DutySet(786,"寻因星晶镜",2,89,[34810,34815,34820]);
        DutyGear[] gear=[new(34810,"剑",38,"剑术师 骑士",1),new(34815,"项环",59,"治疗",10),new(34820,"盾",38,"剑术师 骑士",2)];
        var book=new CollectionBook("",ulong.MaxValue);
        book.Record([34810,34820,99999]);
        string Query(DutyGear[] rows)=>DutyCollectionIpc.Details(ulong.MaxValue,duty,rows,book);
        using var doc=JsonDocument.Parse(Query(gear));
        var result=doc.RootElement;
        var items=result.GetProperty("items");
        test(result.GetProperty("owner").GetString()=="18446744073709551615" &&
             result.GetProperty("duty").GetUInt32()==786 && items.GetArrayLength()==3 &&
             items[1].GetProperty("id").GetUInt32()==34815 && items[1].GetProperty("name").GetString()=="项环" &&
             items[1].GetProperty("group").GetUInt32()==59 && items[1].GetProperty("groupName").GetString()=="治疗" &&
             !items[1].GetProperty("collected").GetBoolean() && items[0].GetProperty("collected").GetBoolean() &&
             items[2].GetProperty("collected").GetBoolean(),
            "Collection V2 returns exact names, groups and evidence for every duty item without unrelated history");
        test(Query([])=="unknown" && Query(gear[..2])=="unknown" &&
             Query([gear[0],gear[0],gear[2]])=="unknown" && Query([gear[0],gear[2],gear[1]])=="unknown" &&
             Query([gear[0],gear[1] with {Group=0},gear[2]])=="unknown" &&
             Query([gear[0],gear[1] with {Name=" "},gear[2]])=="unknown" &&
             Query([gear[0],gear[1] with {GroupName=""},gear[2]])=="unknown",
            "Collection V2 rejects incomplete, duplicate, misaligned or unlabeled gear");
        test(DutyCollectionIpc.Details(1,duty,gear,book)=="unknown" &&
             DutyCollectionIpc.Details(ulong.MaxValue,duty,gear,null)=="unknown" &&
             DutyCollectionIpc.Details(0,duty,gear,new CollectionBook("",0))=="unknown",
            "Collection V2 rejects missing, stale or logged-out characters");
        book.Record([34815]);
        using var updated=JsonDocument.Parse(Query(gear));
        test(updated.RootElement.GetProperty("items").EnumerateArray().All(x=>x.GetProperty("collected").GetBoolean()),
            "Collection V2 refreshes after the final drop is recorded");
    }
}
