using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using PlayerState=FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;

namespace CrossSort;

public sealed partial class Plugin
{
    private readonly Dictionary<uint,uint> leveChoices=[];
    private Dictionary<uint,GearDestination>? leveIssuers;
    private int keepAllowances=>Math.Clamp(settings.ReserveLeveAllowances,0,100);
    private LeveBatch? levePreview;
    private string leveProblem="";
    private bool leveConsent;
    private long leveReviewAt;
    private ulong leveOwner;

    private unsafe int Allowances()
    {
        if(demo || !client.IsLoggedIn || character==0 || character!=player.ContentId)return -1;
        var q=QuestManager.Instance();
        return q==null?-1:q->NumLeveAllowances;
    }

    private GearDestination? LeveIssuer(uint task)
    {
        if(leveIssuers==null)
        {
            var actors=data.GetExcelSheet<ENpcBase>().SelectMany(x=>x.ENpcData
                .Where(d=>d.RowId>=393217 && d.RowId<=393252)
                .Select(d=>(npc:x.RowId,handler:d.RowId))).ToLookup(x=>x.npc,x=>x.handler);
            var names=data.GetExcelSheet<ENpcResident>();
            leveIssuers=data.GetExcelSheet<Level>().Where(x=>x.Territory.RowId!=0 && actors.Contains(x.Object.RowId))
                .SelectMany(p=>actors[p.Object.RowId].Select(h=>(handler:h,place:p)))
                .GroupBy(x=>x.handler).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>{
                    var p=g.Single().place;
                    return new GearDestination(p.Object.RowId,names.GetRow(p.Object.RowId).Singular.ToString(),
                        p.Territory.RowId,new(p.X,p.Y,p.Z));
                });
        }
        return leveIssuers.GetValueOrDefault(LeveBatch.Handler(data.GetExcelSheet<Leve>().GetRow(task).PlaceNameIssued.RowId));
    }

    private unsafe void CheckLeveJob(GearOrder order)
    {
        var task=order.Leve!;
        var job=data.GetExcelSheet<ClassJob>().FirstOrDefault(j=>j.Name.ToString()==task.Crafter);
        var state=PlayerState.Instance();
        if(state==null || job.RowId==0 || state->GetClassJobLevel((int)job.RowId,false)<task.Level)
            throw new InvalidOperationException(task.Crafter+"等级不足");
        // Another row can change the current job, so a batch needs reusable sets.
        Gearset(task.Crafter);
        if(order.Target.OpeningJob is {} opener)Gearset(opener);
    }

    private static bool BatchEligible(GearLeve task)=>task is {Amount:1,Rounds:1,Cost:1};
    private LeveLine ChooseLeve(GearAdvice source,uint selected,List<Store> scope,HashSet<uint> preceding)
    {
        var candidates=source.Uses.SelectMany(u=>u.Leves.Where(t=>BatchEligible(t) &&
            (selected==0 || t.Id==selected)).Select(t=>(use:u,task:t,active:Accepted(t.Id))))
            .OrderByDescending(x=>x.active).ThenByDescending(x=>x.use.OpeningJob==CurrentJob())
            .ThenBy(x=>x.task.Id);
        string reason="没有支持的单件单轮理符";
        foreach(var c in candidates)
        {
            try
            {
                var order=GearOrder.Create(source,c.use,c.task,DeliveryTarget(c.task),scope);
                if(order.Item.Hq)throw new InvalidOperationException("批量只处理普通品质装备箱");
                var issuer=c.active?null:LeveIssuer(c.task.Id);
                if(!c.active && issuer==null)throw new InvalidOperationException("发行人无法核对");
                CheckLeveJob(order);
                CheckGearStart(order,false,c.active,preceding);
                return new(order,issuer,c.active);
            }
            catch(InvalidOperationException ex){reason=ex.Message;}
        }
        throw new InvalidOperationException(reason);
    }

    private void ReviewLeves(List<Store> scope)
    {
        leveConsent=false;levePreview=null;leveTrip=null;leveProblem="";
        try
        {
            List<LeveLine> lines=[];List<string> skipped=[];
            HashSet<uint> preceding=[];
            bool HasActive(KeyValuePair<uint,uint> pair)=>gearIndex!.Get(pair.Key).Uses.SelectMany(x=>x.Leves)
                .Any(x=>(pair.Value==0 || x.Id==pair.Value) && BatchEligible(x) && Accepted(x.Id));
            foreach(var (id,choice) in leveChoices.OrderByDescending(HasActive))
            {
                try
                {
                    var line=ChooseLeve(gearIndex!.Get(id),choice,scope,preceding);
                    if(line.Accepted && !preceding.Add(line.Task.Id))throw new InvalidOperationException("同一份已接理符只能安排一次");
                    lines.Add(line);
                }
                catch(InvalidOperationException ex){skipped.Add(Name(id)+" · "+ex.Message);}
            }
            levePreview=LeveBatch.Plan(lines,Allowances(),keepAllowances,client.TerritoryType,scope,skipped);
            leveTrip=PlanTrip(LeveStops(levePreview));
            leveReviewAt=Environment.TickCount64;leveOwner=character;
        }
        catch(Exception ex){leveProblem=ex.Message;}
    }

    private void StartLeves(LeveBatch batch,List<Store> scope)
    {
        if(leveTrip==null || !Affordable(leveTrip) || !leveTrip.Current(client.TerritoryType,settings) || !leveConsent || !ReferenceEquals(batch,levePreview) || leveOwner!=character ||
           Environment.TickCount64-leveReviewAt is <1000 or >=60000 || batch.Lines.Length==0 ||
           Running || native!=null || production!=null || demo || Allowances()!=batch.Allowances ||
           batch.Pickup!=null && requiresRead)
            throw new InvalidOperationException("库存、额度或任务状态已变化，请重新规划。");
        HashSet<uint> preceding=[];
        foreach(var row in batch.Lines)
        {
            var o=row.Order;
            if(Accepted(row.Task.Id)!=row.Accepted ||
               scope.Single(s=>s.Key==o.From.Key).Slots[o.From.Slot]!=o.Item ||
               scope.Sum(s=>s.Slots.Count(x=>x?.Id==o.Item.Id))!=1)
                throw new InvalidOperationException("理符或箱子发生变化，请重新规划。");
            CheckLeveJob(o);CheckGearStart(o,false,row.Accepted,preceding);
            if(row.Accepted)preceding.Add(row.Task.Id);
        }
        var sequence=new LeveRun(batch);
        foreach(var row in batch.Lines.Where(x=>x.Order.From.Key=="bag"))
            if(!sequence.Bind(BatchPiece(row.Order.Item.Id,false)))
                throw new InvalidOperationException("无法核实背包中的装备箱。");
        var job=new GearJob(sequence.Current.Order,character){Sequence=sequence,Trip=leveTrip};
        BeginGearPickup(job,batch.Pickup);
        levePreview=null;leveChoices.Clear();leveConsent=false;
    }
}
