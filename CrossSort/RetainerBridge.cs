using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace CrossSort;

public sealed partial class Options
{
    // This is the per-character preference, not the current owner of the IPC.
    // Profiles without this field use automatic mode. A saved false stays off.
    public bool RetainerIpcBridge { get; set; }=true;
}

// A read-only compatibility surface. No fake plugin identity, inventory events,
// DataShare, native window control, or transfer requests.
internal sealed class RetainerBridge : IDisposable
{
    private const string All="AllaganTools.ItemCount", High="AllaganTools.ItemCountHQ",
        Owned="AllaganTools.ItemCountOwned", Characters="AllaganTools.GetCharactersOwnedByActive",
        Ready="AllaganTools.IsInitialized";
    private static readonly string[] Channels=[All,High,Owned,Characters,Ready];
    internal sealed class ChannelBusy(string name):InvalidOperationException(name+" 已被占用");
    private enum Ownership { Own,Replaced,Unknown }
    private readonly List<(Func<Ownership> Probe,Action Remove)> leases=[];
    private volatile BridgeStock? snapshot;
    internal BridgeStock? Snapshot {get=>snapshot;set=>snapshot=value;}
    internal static string? Conflict(IDalamudPluginInterface pi,RetainerBridge? current)
    {
        // An installed but disabled copy may be enabled at any time.
        if(pi.InstalledPlugins.Any(p=>string.Equals(p.InternalName,"InventoryTools",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.InternalName,"AllaganTools",StringComparison.OrdinalIgnoreCase)))
            return "已安装 Allagan Tools，兼容桥已暂停";
        // Do not repeatedly register and roll back four providers when the fifth is busy.
        foreach(var name in Channels)
        {
            var gate=pi.GetIpcSubscriber<object>(name);
            if(gate.HasAction || (current==null && gate.HasFunction))return name+" 已被占用，兼容桥已暂停";
        }
        if(current!=null && (current.leases.Count!=Channels.Length || !current.leases.All(l=>l.Probe()==Ownership.Own)))
            return "雇员库存接口已变化，兼容桥已暂停";
        return null;
    }

    // Dalamud unregisters by name, even when a provider has since been replaced.
    // Verify the callback on the current thread with an empty read before releasing it.
    private sealed class Lease
    {
        [ThreadStatic] private static Lease? checking;
        [ThreadStatic] private static bool observed;
        internal bool Probing
        {
            get
            {
                if(checking!=this)return false;
                observed=true;return true;
            }
        }
        internal Ownership Probe(Action read)
        {
            checking=this;observed=false;
            try{read();return observed?Ownership.Own:Ownership.Replaced;}
            catch{return Ownership.Unknown;}
            finally{checking=null;observed=false;}
        }
    }

    internal RetainerBridge(IDalamudPluginInterface pi)
    {
        string Channel(string name)
        {
            var gate=pi.GetIpcSubscriber<object>(name);
            if(gate.HasAction || gate.HasFunction)throw new ChannelBusy(name);
            return name;
        }
        void Keep(Lease lease,ICallGateProvider provider,Action check)=>
            leases.Add((()=>lease.Probe(check),provider.UnregisterFunc));

        void RegisterCounts(string channel,bool hq)
        {
            var name=Channel(channel);
            var get=pi.GetIpcSubscriber<uint,ulong,int,uint>(name);
            var put=pi.GetIpcProvider<uint,ulong,int,uint>(name);
            var gate=new Lease();
            put.RegisterFunc((id,retainer,type)=>gate.Probing?0:snapshot?.Count(id,retainer,type,hq)??0);
            Keep(gate,put,()=>get.InvokeFunc(0,0,10000));
        }
        try
        {
            RegisterCounts(All,false);
            RegisterCounts(High,true);
            var owned=Channel(Owned);
            var ownedRead=pi.GetIpcSubscriber<uint,bool,uint[],uint>(owned);
            var ownedWrite=pi.GetIpcProvider<uint,bool,uint[],uint>(owned);
            var a=new Lease();
            ownedWrite.RegisterFunc((id,_,types)=>a.Probing?0:snapshot?.Owned(id,types)??0);
            Keep(a,ownedWrite,()=>ownedRead.InvokeFunc(0,true,[]));

            var ids=Channel(Characters);
            var idsRead=pi.GetIpcSubscriber<bool,HashSet<ulong>>(ids);
            var idsWrite=pi.GetIpcProvider<bool,HashSet<ulong>>(ids);
            var b=new Lease();
            idsWrite.RegisterFunc(include=>b.Probing?[]:snapshot?.Owners(include)??[]);
            Keep(b,idsWrite,()=>idsRead.InvokeFunc(false));

            // Publish readiness last; unload in reverse order.
            var status=Channel(Ready);
            var statusRead=pi.GetIpcSubscriber<bool>(status);
            var statusWrite=pi.GetIpcProvider<bool>(status);
            var c=new Lease();
            statusWrite.RegisterFunc(()=>!c.Probing && snapshot!=null);
            Keep(c,statusWrite,()=>statusRead.InvokeFunc());
        }
        catch{Dispose();throw;}
    }

    public void Dispose()
    {
        snapshot=null;
        // A failed unregister must not strand the other providers on reload.
        // Probe again before retrying in case a different provider took over.
        Exception? failure=null;
        for(int pass=0;pass<2 && leases.Count>0;pass++)
            for(int i=leases.Count-1;i>=0;i--)
            {
                var (probe,remove)=leases[i];
                try
                {
                    var ownership=probe();
                    if(ownership==Ownership.Unknown)continue;
                    if(ownership==Ownership.Own)remove();
                    leases.RemoveAt(i);
                }
                catch(Exception e){failure=e;}
            }
        if(leases.Count>0)throw new InvalidOperationException("雇员库存兼容桥未能释放全部接口",failure);
    }
}
