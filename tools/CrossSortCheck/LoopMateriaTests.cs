namespace CrossSort;

internal static class LoopMateriaTests
{
    internal static void Run()
    {
        static void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("精炼魔晶石 · "+name);
        }
        var timer=new MateriaTiming(100);
        for(int now=100;now<12100;now+=150)
        {
            Check(timer.Step==MateriaStep.Preparing && !timer.Expired(now),"准备期轮询");
            timer.Next=now+150;
        }
        Check(!timer.Expired(12099) && timer.Expired(12100),"队列持续占用时轮询不能无限续期");
        timer=new MateriaTiming(13000);
        timer.Enter(MateriaStep.Opening,24000);
        Check(!timer.Expired(25000) && timer.Expired(36000),"新任务与打开窗口各自独立计时");
        var gear=new LoopMateriaPiece(12,815,true,22,10000);
        Check(gear.Eligible && !(gear with { Bond=9999 }).Eligible && !(gear with { Bond=10001 }).Eligible &&
            !(gear with { Slot=5 }).Eligible && !(gear with { Slot=13 }).Eligible && !(gear with { Id=0 }).Eligible,
            "只接收已装备且精炼度恰为 100% 的部位");
        Check(LoopMateriaRules.Matches("戒指","戒指",false) && LoopMateriaRules.Matches("戒指","戒指 \uE03C",true)
            && !LoopMateriaRules.Matches("戒指","戒指 \uE03C",false) && !LoopMateriaRules.Matches("戒指","其他戒指",true),
            "确认框完整装备名与品质");
        var after=gear with { Bond=100 };
        Dictionary<uint,int> oldBag=new(){[11]=2},stacked=new(){[11]=3},fresh=new(){[11]=2,[13]=1};
        LoopMateriaResult Read(LoopMateriaPiece current,Dictionary<uint,int> bag)=>LoopMateriaRules.Check(gear,current,oldBag,bag);
        Check(Read(gear,oldBag)==LoopMateriaResult.Pending && Read(gear,stacked)==LoopMateriaResult.Pending &&
            Read(after,oldBag)==LoopMateriaResult.Pending,"分帧到达时不重复提交");
        Check(Read(after,stacked)==LoopMateriaResult.Verified && Read(after,fresh)==LoopMateriaResult.Verified,
            "新格和合并已有堆叠均可核销");
        Check(Read(after with { Slot=11 },fresh)==LoopMateriaResult.Invalid &&
            Read(after with { Hq=false },fresh)==LoopMateriaResult.Invalid &&
            Read(after with { Id=816 },fresh)==LoopMateriaResult.Invalid &&
            Read(after with { Crafter=21 },fresh)==LoopMateriaResult.Invalid &&
            Read(after,new(){[11]=4})==LoopMateriaResult.Invalid && Read(after,new(){[13]=3})==LoopMateriaResult.Invalid,
            "换装、额外入包或同时移出魔晶石立即终止");
    }
}
