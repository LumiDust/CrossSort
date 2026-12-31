using CrossSort;

internal static class DutyCollectionIpcTests
{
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
    }
}
