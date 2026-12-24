using System.Numerics;

namespace CrossSort;

public enum NotePosition { Auto, Left, Below, Above, Right, Free, Summary, Inline }

public sealed partial class Options
{
    public bool InlineNoteMigrated {get;set;}
    public NotePosition NotebookPosition {get;set;}=NotePosition.Inline;
    public float NotebookX {get;set;}=-1;
    public float NotebookY {get;set;}=-1;
}

internal readonly record struct NoteHeader(float Right,float Center,float Left)
{
    public static NoteHeader Measure(Vector2 screen,Vector2 origin,float width,float scale,
        float logicalWidth,float rootScale,Vector2? job,float jobHeight)
    {
        // RecipeNote's unscaled window can describe only a small part of
        // the book. Anchor to the outer root in screen pixels.
        if(logicalWidth>400 && rootScale>0 && float.IsFinite(logicalWidth*rootScale))
        {
            width=logicalWidth*rootScale;
            scale=rootScale;
        }
        if(!float.IsFinite(scale) || scale<=0)scale=1;
        float x=origin.X,y=origin.Y;
        float right=x+width-246*scale,center=y+20*scale;
        if(job is {} anchor && anchor.X>x+width*0.50f && anchor.X<x+width &&
           anchor.Y>=y && anchor.Y<y+42*scale)
        {
            right=anchor.X-12*scale;
            center=anchor.Y+jobHeight*scale/2;
        }
        return new(Math.Min(right,screen.X-6),center,Math.Max(6,x+width*0.20f));
    }
    public Vector2 Place(Vector2 size,Vector2 extent)=>
        Vector2.Clamp(new(Right-extent.X,Center-extent.Y/2),new(3),Vector2.Max(new(3),size-extent-new Vector2(3)));
}

internal sealed class NotePeek
{
    internal bool Pinned {get;private set;}
    internal bool Open {get;private set;}
    private long enter=-1,lastInside;
    private bool suppress;
    internal void Reset(){Pinned=Open=suppress=false;enter=-1;}
    internal bool Update(long now,bool overBadge,bool click,bool overPanel)
    {
        if(click)
        {
            if(Pinned){Reset();suppress=true;return false;}
            Pinned=Open=true;
        }
        if(!overBadge){enter=-1;suppress=false;}
        if(overBadge && !suppress)
        {
            if(enter<0)enter=now;
            if(now-enter>=95)Open=true;
        }
        if(overBadge || overPanel)lastInside=now;
        if(!Pinned && now-lastInside>270)Open=false;
        return Open;
    }
}

internal readonly record struct NoteArea(Vector2 At,Vector2 Size)
{
    internal bool Hits(Vector2 p,Vector2 size,float gap=0)=>
        p.X<At.X+Size.X+gap && p.Y<At.Y+Size.Y+gap &&
        p.X+size.X+gap>At.X && p.Y+size.Y+gap>At.Y;
}

internal readonly record struct NotebookLayout(Vector2 At,Vector2 Size,bool Compact=false)
{
    // Stay attached to the badge. In a crowded notebook keep the stock
    // actions visible and let the ingredients table scroll first.
    internal static NotebookLayout UnderBadge(Vector2 screen,NoteArea badge,NoteArea book,Vector2 desired,
        float scale,IReadOnlyList<NoteArea> windows)
    {
        float gap=4*scale;
        var bounds=Vector2.Max(Vector2.One,screen-new Vector2(4));
        var size=Vector2.Min(bounds,desired);
        float center=badge.At.X+badge.Size.X/2;
        float left=Math.Clamp(book.At.X+gap,0,bounds.X-size.X);
        float right=Math.Clamp(book.At.X+book.Size.X-size.X-gap,left,bounds.X-size.X);
        float wanted=Math.Clamp(center-size.X/2,left,right);
        float below=badge.At.Y+badge.Size.Y+gap,above=badge.At.Y-gap;
        float best=float.NegativeInfinity;
        NotebookLayout? selected=null;
        void Consider(float x,bool down)
        {
            x=Math.Clamp(x,left,right);
            if(x>center || x+size.X<center)return;
            float room=down?bounds.Y-below:above;
            foreach(var obstacle in windows)
            {
                if(obstacle.At.X>=x+size.X+gap || obstacle.At.X+obstacle.Size.X<=x-gap)continue;
                float top=obstacle.At.Y-gap,bottom=obstacle.At.Y+obstacle.Size.Y+gap;
                if(down && bottom>below)room=Math.Min(room,top-below);
                if(!down && top<above)room=Math.Min(room,above-bottom);
            }
            float h=Math.Min(room,size.Y);
            if(h<Math.Min(size.Y,288*scale))return;
            float score=h-Math.Abs(x-wanted)*0.1f-(down?0:20*scale);
            if(score<=best)return;
            best=score;selected=new(new(x,down?below:above-h),new(size.X,h));
        }
        Consider(wanted,true);Consider(wanted,false);
        foreach(var w in windows)
        {
            Consider(w.At.X-size.X-gap,true);
            Consider(w.At.X+w.Size.X+gap,true);
        }
        if(selected is {} found)return found;
        bool under=bounds.Y-below>=above;
        size.Y=Math.Min(size.Y,Math.Max(1,under?bounds.Y-below:above));
        return new(Vector2.Clamp(new(wanted,under?below:above-size.Y),Vector2.Zero,bounds-size),size);
    }

    internal static NotebookLayout Place(Vector2 screen,Vector2 origin,Vector2 book,Vector2 panel,
        float scale,bool artisan,NotePosition mode,IReadOnlyList<NoteArea>? windows=null,Vector2? summary=null)
    {
        var maximum=Vector2.Max(Vector2.One,screen-new Vector2(12));
        var size=Vector2.Min(panel,maximum);
        float gap=8*scale;
        float right=origin.X+book.X+gap, bottom=origin.Y+book.Y+gap;
        float minimum=Math.Min(size.Y,275*scale);
        var blocked=new List<NoteArea>{new(origin,book)};
        if(windows!=null)blocked.AddRange(windows);
        // A third-party overlay can use an independent draw context. Reserve
        // its usual anchor only when no visible window already describes it.
        if(artisan && !blocked.Skip(1).Any(a=>a.Hits(new(right,origin.Y),new(100*scale,100*scale))))
            blocked.Add(new(new(right,origin.Y),new(480*scale,640*scale)));

        NotebookLayout Fit(Vector2 p,Vector2 extent,bool compact=false)=>
            new(Vector2.Clamp(p,Vector2.Zero,Vector2.Max(Vector2.Zero,screen-extent)),extent,compact);
        if(mode==NotePosition.Left)return Fit(new(origin.X-size.X-gap,origin.Y),size);
        if(mode==NotePosition.Right)return Fit(new(right,origin.Y),size);
        if(mode is NotePosition.Below or NotePosition.Above)
        {
            bool below=mode==NotePosition.Below;
            float height=Math.Clamp(below?screen.Y-bottom-6:origin.Y-gap-6,minimum,size.Y);
            return Fit(new(origin.X+(book.X-size.X)/2,below?bottom:origin.Y-gap-height),new(size.X,height));
        }

        // Try each aligned edge, then slide along it past obstructing windows.
        NotebookLayout? Find(Vector2 extent,bool compact)
        {
            float left=origin.X-extent.X-gap,top=origin.Y-extent.Y-gap;
            float middle=origin.X+(book.X-extent.X)/2;
            NotebookLayout? best=null;
            float score=float.MaxValue;
            void Try(float x,float y,float cost)
            {
                if(cost>=score)return;
                var p=Fit(new(x,y),extent,compact);
                foreach(var a in blocked)if(a.Hits(p.At,extent,gap*0.5f))return;
                best=p;score=cost;
            }
            void Side(float y)
            {
                float distance=Math.Abs(y-origin.Y);
                Try(right,y,distance);
                Try(left,y,distance+1);
            }
            void Across(float x)
            {
                float distance=Math.Abs(x-middle)+gap*2;
                Try(x,bottom,distance);
                Try(x,top,distance+1);
            }
            Side(origin.Y);Across(middle);
            foreach(var a in blocked)
            {
                Side(a.At.Y+a.Size.Y+gap);Side(a.At.Y-gap-extent.Y);
                Across(a.At.X+a.Size.X+gap);Across(a.At.X-gap-extent.X);
                Try(a.At.X+a.Size.X+gap,origin.Y,screen.Y+Math.Abs(a.At.X-right));
                Try(a.At.X-gap-extent.X,origin.Y,screen.Y+Math.Abs(a.At.X-left));
            }
            return best;
        }
        if(mode!=NotePosition.Summary)
        {
            if(Find(size,false) is {} full)return full;
            if(size.Y>minimum && Find(new(size.X,minimum),false) is {} shortPanel)return shortPanel;
        }
        var small=Vector2.Min(summary??new Vector2(255,44)*scale,maximum);
        return Find(small,true)??Fit(new(origin.X+(book.X-small.X)/2,origin.Y),small,true);
    }
}
