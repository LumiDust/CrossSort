using Lumina.Text;

namespace CrossSort;

internal static class StockHints
{
    internal const string Heading="[跨仓整理]";
    // HQ and collectable markers can be rendered as private-use font glyphs.
    // Never use a substring match: related items can share a name prefix.
    internal static bool MatchesTitle(string expected,string rendered)
    {
        var value=rendered.AsSpan().Trim();
        while(!value.IsEmpty && value[0] is >= '\uE000' and <= '\uF8FF')value=value[1..].TrimStart();
        while(!value.IsEmpty && value[^1] is >= '\uE000' and <= '\uF8FF')value=value[..^1].TrimEnd();
        return !value.IsEmpty && value.SequenceEqual(expected.AsSpan().Trim());
    }

    internal readonly record struct Location(string Name,int Count,bool Cached=false);

    internal readonly record struct Collection(int Dresser,bool Cabinet,bool Cached);
    internal static byte[] Section(IReadOnlyList<Location> stores,int high,bool incomplete,StockHintMode mode,
        Collection collection=default)
    {
        int total=stores.Sum(x=>x.Count);
        bool stored=collection.Dresser>0 || collection.Cabinet;
        if(!Show(mode,stored?1:total))return [];
        // Use the game's theme-aware UI colors. Always close each span before
        // any other text, including sections appended by other plugins.
        const uint green=45,muted=3,amber=32;
        var text=new SeStringBuilder();
        text.Append("\n\n").Append(Heading);
        if(incomplete)text.PushColorType(amber).Append("（未读全）").PopColorType();
        else if(stores.Any(x=>x.Cached) || stored && collection.Cached)text.PushColorType(muted).Append("（含缓存）").PopColorType();

        int width=0;
        void Add(string label,int number)
        {
            string value=number.ToString("N0",System.Globalization.CultureInfo.InvariantCulture);
            // Allow 22 full-width characters after indentation. Move the whole
            // location and its count to the next line when they won't fit.
            int size=label.Sum(c=>c<128?1:2)+1+value.Length;
            if(width==0 || width+2+size>44)
            {
                text.Append("\n　");
                width=0;
            }
            else {text.Append("　");width+=2;}
            text.Append(label).Append(" ").PushColorType(number>0?green:muted).Append(value).PopColorType();
            width+=size;
        }
        void Place(Location store)=>Add(new string(store.Name.Where(c=>!char.IsControl(c)).ToArray()),store.Count);
        if(stores.Count==1)Place(stores[0]);
        else if(stores.Count!=0 || !stored)Add(incomplete?"已读":"合计",total);
        if(high>0 && high<total)
        {
            Add("NQ",total-high);
            Add("HQ",high);
            width=0;
        }
        if(stores.Count>1)
            foreach(var store in stores)Place(store);
        if(stored)
        {
            text.Append("\n　").PushColorType(green);
            if(collection.Dresser>0)text.Append("投影台 ").Append(collection.Dresser.ToString());
            if(collection.Cabinet)text.Append(collection.Dresser>0?"　收藏柜已收录":"收藏柜已收录");
            text.PopColorType();
        }
        return text.ToArray();
    }

    // Native strings contain binary SeString payloads. Never round-trip the
    // host text through a decoder. Only the returned write buffer includes NUL.
    internal static byte[]? Append(ReadOnlySpan<byte> text,ReadOnlySpan<byte> section)
    {
        if(text.IsEmpty || section.IsEmpty || text.Length+section.Length>8192 ||
           text.Contains((byte)0) || text.IndexOf("[跨仓整理]"u8)>=0)return null;
        return [..text,..section,0];
    }

    internal static byte[]? Remove(ReadOnlySpan<byte> text,ReadOnlySpan<byte> section)
    {
        int at=text.IndexOf(section);
        if(at<0 || section.IsEmpty || text[(at+section.Length)..].IndexOf(section)>=0)return null;
        return [..text[..at],..text[(at+section.Length)..],0];
    }

    internal static uint Item(ulong raw)=>raw switch
    {
        >0 and <500000=>(uint)raw,
        >500000 and <1000000=>(uint)raw-500000,
        >1000000 and <1500000=>(uint)raw-1000000,
        _=>0
    };

    internal static bool Show(StockHintMode mode,int total)=>
        mode!=StockHintMode.Off && (mode!=StockHintMode.Owned || total>0);

    // ItemDetail fields received by GenerateItemTooltip, before line wrapping.
    internal const int Title=0,Description=13,Vendor=63;
    internal static int Target(int flags,bool vendor,bool description,bool preferDescription)
    {
        if(description && (flags&2)!=0 && preferDescription)return Description;
        if(vendor && (flags&4)!=0)return Vendor;
        if(description && (flags&2)!=0)return Description;
        return vendor?Vendor:description?Description:-1;
    }
}
