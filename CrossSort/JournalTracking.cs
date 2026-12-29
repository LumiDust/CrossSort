using System.IO;

namespace CrossSort;

public sealed partial class Plugin
{
    private InventoryJournal? journal;
    private string journalNotice="",journalSearch="";
    private long nextJournalWrite,bagDue;
    private bool trackBag,bagStorageChange;
    private readonly JournalBag journalBag=new();
    private int activityPage;
    private string JournalPath(ulong owner)=>Path.Combine(pi.ConfigDirectory.FullName,"History",owner+".json");
    private void ResetJournal(bool example)
    {
        SaveJournal();
        journal=null;journalNotice=journalSearch="";activityPage=0;
        activitySource=null;usageSource=null;bandEditing=0;activityNotice="";suggestedPicks.Clear();
        cleanupKey=null;cleanupRows=[];cleanupPicks.Clear();cleanupFilter=0;
        trends=[];adviceRows=null;stockNeeds=null;pendingAdvice.Clear();adviceTab=0;
        recentEvents=[];activityFilter="";eventLimit=100;
        nextJournalWrite=bagDue=0;trackBag=true;bagStorageChange=false;journalBag.Clear();
        if(character==0 || example)return;
        try{journal=InventoryJournal.Load(JournalPath(character),character);}
        catch(Exception e)
        {
            journalNotice="本地记录读取失败，已暂停记录并保留原文件。";
            log.Warning(e,journalNotice);
        }
    }
    private void SaveJournal()
    {
        if(journal is not {Dirty:true} j)return;
        try{j.Save(JournalPath(j.Owner));journalNotice="";}
        catch(Exception e)
        {
            if(journalNotice=="")log.Warning(e,"CrossSort 写入出入库记录失败");
            journalNotice="记录暂存在内存，下次自动重试。";
        }
    }
    private void JournalRead(string key,Stack?[] slots,bool changed)
    {
        if(journal==null || demo || journal.Owner!=character || player.ContentId!=character)return;
        var now=DateTime.UtcNow;
        if(!changed && journal.Latest.TryGetValue(key,out var old) && now-old.Seen<TimeSpan.FromHours(1))return;
        try{journal.Observe(key,slots,now,storageOpen:key=="bag" && bagStorageChange);}
        catch(Exception e){log.Warning(e,"CrossSort 本次库存变化未记录");}
    }
    private void JournalConfirmed(TransferRun job,int number)
    {
        job.Notebook?.Approval?.Confirm(job.Current.Moves.Skip(job.Index).Take(number));
        if(journal==null || job.Owner!=journal.Owner || job.Owner!=character || demo)return;
        try{journalBag.Clear();journal.Verified(job,number,DateTime.UtcNow);trackBag=true;}
        catch(Exception e){log.Warning(e,"CrossSort 本批移动未记录");}
    }
    private void JournalPulse(bool changed,long now)
    {
        if(journal==null)return;
        if(now>=nextJournalWrite){nextJournalWrite=now+10000;SaveJournal();}
        if(changed)
        {
            bagStorageChange|=BellOpen() || Visible("InventoryBuddy") || manual.Key!=null;
            journalBag.Clear();trackBag=true;bagDue=now+800;
        }
        if(!trackBag && journal.Latest.TryGetValue("bag",out var bag) &&
            DateTime.UtcNow-bag.Seen>=TimeSpan.FromHours(1))trackBag=true;
        if(!trackBag || now<bagDue)return;
        bagDue=now+300;
        try
        {
            var slots=SorterBusy("bag")?null:Read(Bag,140);
            if(!journalBag.Accept(slots!=null && Ordered("bag")?slots:null) || slots==null)return;
            JournalRead("bag",slots,true);trackBag=bagStorageChange=false;
        }
        catch(Exception e){journalBag.Clear();trackBag=false;log.Warning(e,"CrossSort 背包变化未记录");}
    }
}
