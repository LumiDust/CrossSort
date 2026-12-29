using System.Text.Json;

namespace CrossSort;

internal readonly record struct CabinetCounts(int Stored,int Missing,int Unknown)
{
    internal int Total=>Stored+Missing+Unknown;
    internal bool Complete=>Stored>0 && Stored==Total;
    internal static CabinetCounts Read(GearAdvice advice,Func<GearUse,bool?> status)
    {
        int stored=0,missing=0,unknown=0;
        foreach(var use in advice.Uses)
        {
            if(use.Cabinet==null)continue;
            switch(status(use)){case true:stored++;break;case false:missing++;break;default:unknown++;break;}
        }
        return new(stored,missing,unknown);
    }
}

// Snapshot by item ID, never by cabinet row position. New items stay unknown
// until this character next opens the armoire. Deposits always require live data.
internal sealed class CabinetCache(string directory,ulong owner)
{
    private sealed record Snapshot(int Version,ulong Owner,DateTimeOffset ReadAt,uint[] Known,uint[] Stored);
    private string FileName=>Path.Combine(directory,"cabinet",owner+".json");
    private Snapshot? saved;
    private uint[]? candidate;
    private byte[] observedState=[];
    private long observedAt;
    private bool first=true;
    internal DateTimeOffset? ReadAt=>saved?.ReadAt;
    internal IReadOnlyList<uint> Stored=>saved?.Stored??[];
    internal int Count=>Stored.Count;
    internal bool? Contains(uint id)=>saved==null || Array.BinarySearch(saved.Known,id)<0
        ?null:Array.BinarySearch(saved.Stored,id)>=0;

    // This flag is deliberately absent from the serialized snapshot.
    internal bool ReadThisLogin {get;private set;}
    internal void InvalidateRead()
    {
        ReadThisLogin=false;
        ResetObservation();
    }
    internal bool CanOpen(GearOrder box)=>ReadThisLogin && box.Leve==null && box.Source.Box && box.Outputs.Length>0 &&
        box.Outputs.All(x=>x.Cabinet!=null && Contains(x.Id)==false);

    private static bool Valid(uint[] ids)=>ids is {Length:<=20000} &&
        ids.All(x=>x is >0 and <=1000000) && ids.Zip(ids.Skip(1)).All(x=>x.First<x.Second);

    internal void Load()
    {
        InvalidateRead();
        if(owner==0 || !File.Exists(FileName))return;
        if(new FileInfo(FileName).Length>400000)throw new InvalidDataException();
        var s=JsonSerializer.Deserialize<Snapshot>(File.ReadAllBytes(FileName));
        if(s==null || s.Version!=1 || s.Owner!=owner || s.ReadAt==default || s.ReadAt>DateTimeOffset.Now.AddMinutes(5) ||
           !Valid(s.Known) || s.Known.Length==0 || !Valid(s.Stored) || s.Stored.Except(s.Known).Any())
            throw new InvalidDataException("收藏柜缓存无效。");
        saved=s;
    }

    private void Publish(uint[] known,uint[] stored)
    {
        if(owner==0 || !Valid(known) || known.Length==0 || !Valid(stored) || stored.Except(known).Any())
            throw new InvalidDataException("收藏柜数据不完整。");
        var s=new Snapshot(1,owner,DateTimeOffset.Now,known,stored);
        // Keep the current session correct even if the disk is temporarily unavailable.
        saved=s;
        first=true;
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        File.WriteAllBytes(FileName+".tmp",JsonSerializer.SerializeToUtf8Bytes(s));
        File.Move(FileName+".tmp",FileName,true);
        first=false;
    }

    internal void ResetObservation()
    {
        first=true;candidate=null;observedState=[];
    }

    // The byte vector only skips work within an uninterrupted observation.
    // A reloaded window must pass both reads again, even for identical bytes.
    internal bool CanReuse(ReadOnlySpan<byte> state,bool open)=>
        (!open || ReadThisLogin) && !state.IsEmpty && state.SequenceEqual(observedState);

    // Two matching reads protect against a partially loaded game window.
    // Ignore an empty vector first seen during teardown.
    internal bool Observe(uint[] known,uint[] stored,long now,bool open,ReadOnlySpan<byte> state=default)
    {
        observedState=[];
        if(candidate==null || !candidate.AsSpan().SequenceEqual(stored))
        {
            if(open || stored.Length!=0 && (saved==null || !stored.AsSpan().SequenceEqual(saved.Stored)))
                InvalidateRead();
            if(!open && stored.Length==0){candidate=null;return false;}
            candidate=stored;observedAt=now;
            return false;
        }
        if(now-observedAt<70)return false;
        if(first || saved==null || !stored.AsSpan().SequenceEqual(saved.Stored) || !known.AsSpan().SequenceEqual(saved.Known))
            Publish(known,stored);
        if(open)ReadThisLogin=true;
        observedState=state.ToArray();
        return true;
    }

    // A verified operation may finish just before the cabinet closes.
    // Update only its proven item, without inferring the rest of the list.
    internal void ConfirmStored(uint item)
    {
        candidate=null;
        if(Contains(item)==true)return;
        Publish((saved?.Known??[]).Append(item).Distinct().Order().ToArray(),
            (saved?.Stored??[]).Append(item).Order().ToArray());
    }

    internal static bool Eligible(GearAdvice source,Func<GearUse,bool?> status)
    {
        var targets=source.Uses.Where(x=>x.Cabinet!=null);
        return source.ByJob?targets.Any(x=>status(x)!=true):targets.Any() && targets.All(x=>status(x)!=true);
    }
}
