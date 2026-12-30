namespace CrossSort;

internal static class LoopRequestTests
{
    public static void Run(Action<bool,string> test)
    {
        var id=Guid.NewGuid().ToString("N");
        var access=new LoopAccess();
        LoopRequest? Read(int action)=>LoopRequest.Parse($"{id}|123|{action}",123,access);
        test(Enumerable.Range(0,6).All(i=>Read(i)==null),"loop actions denied by default");
        access.AllowMateria=access.AllowCoffer=access.AllowDesynth=access.AllowRestock=true;
        var task=Read(2);
        test(task!=null && Read(3)==null && Read(4)==null && Read(5)==null,"loop permissions require explicit target");
        access.CofferId=998;
        access.DesynthId=1234;
        access.Kit=id;
        test(task!.Access!=access && Enumerable.Range(2,4).All(i=>Read(i)!=null),"loop request captures current authorization");
        test(Read(0)==null && Read(1)==null && Read(6)==null &&
            LoopRequest.Parse($"{id}|123|2",12,access)==null &&
            LoopRequest.Parse($"{id}|123|2|999",123,access)==null,"reject company, unknown, different owner and extra arguments");
        access.CofferLimit=0;
        access.DesynthLimit=100;
        access.Kit=Guid.Empty.ToString("N");
        test(Read(3)==null && Read(4)==null && Read(5)==null,"invalid limits and kit rejected");
    }
}
