using System.Diagnostics;
using ICSharpCode.AvalonEdit.Document;
using PaperTodo;

internal static partial class Program
{
    // Prototype only: compare a dirty snapshot at next demand, not on every keystroke.
    // The prior string/snapshot must stay alive; do not install the prototype in the editor.
    private static void Off499(AppController c)
    {
        foreach(var pair in new[]{
            ("shortList",Fill499("plain paragraph\n\n",96000)+"\n\n- item one\n- item two"),
            ("oneList",string.Concat(Enumerable.Repeat("- entry\n",12000))+"- item two")})
        {
            var (label,old)=pair;
            using(var n=new Note499(c,old,MarkdownRenderModes.Off))
            {
                var box=n.Box;
                n.Edit(old.Length);
                var times=new double[32];
                long alloc=0;
                for(int i=-4;i<times.Length;i++)
                {
                    var b=GC.GetAllocatedBytesForCurrentThread();var t=Stopwatch.GetTimestamp();
                    Require(box.TryHandleSemanticEnter(),"Off Enter");n.Layout();
                    var ms=Stopwatch.GetElapsedTime(t).TotalMilliseconds;var consumed=GC.GetAllocatedBytesForCurrentThread()-b;
                    if(i>=0){times[i]=ms;alloc+=consumed;}
                    Require(box.Document.GetText(box.CaretOffset-2,2)=="- ","Off list prefix");
                    Type499(box,"x");n.Layout();
                }
                Sample499("offEnter."+label,times,alloc);
                var semantic=(MarkdownSemanticDocument)Member499(box,"_semanticDocument");
                Require(!semantic.HasCurrentSnapshot,"Off snapshot dropped after edit");
                Require(semantic.TryGetCurrent(out var first) && semantic.TryGetCurrent(out var same) && ReferenceEquals(first,same),"same version cache");
                box.Document.Insert(0,"~~~\n");
                Require(!semantic.HasCurrentSnapshot,"not stale after fence");
                box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
                Require(semantic.TryGetCurrent(out var switched) && !ReferenceEquals(first,switched) && switched.GetLine(2).IsCode,"fresh on enabling styles");
                box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
                Require(!semantic.HasCurrentSnapshot,"cleared on Off");
                Log499("offLifetime="+label+" PASS");
            }
            var snapshot=MarkdownSemanticSnapshot.Parse(old);
            var changed=old+"\n- x";
            var full=MarkdownSemanticSnapshot.Parse(changed);
            bool ok=MarkdownSemanticSnapshot.TryParseIncrementalLocal(old,snapshot,changed,out var next,out var win);
            bool sameResult=ok && full.Spans.SequenceEqual(next.Spans) && full.Links.SequenceEqual(next.Links) &&
                full.LineStarts.SequenceEqual(next.LineStarts) && Enumerable.Range(0,full.LineCount).All(i=>full.GetLine(i)==next.GetLine(i));
            Log499($"offPrototype={label} old={old.Length} window={win.NewEnd-win.NewStart} equivalent={sameResult} retainedSourceBytesLowerBound={2*old.Length} retainedSpans={snapshot.Spans.Count} retainedLines={snapshot.LineCount}");
            if(!sameResult)continue;
            var a=new double[40];var b2=new double[40];long ba=0,bb=0;
            for(int i=-6;i<a.Length;i++)
            {
                void Trial(bool local)
                {
                    var b=GC.GetAllocatedBytesForCurrentThread();var t=Stopwatch.GetTimestamp();
                    MarkdownSemanticSnapshot result;
                    if(local)
                    {
                        if(!MarkdownSemanticSnapshot.TryParseIncrementalLocal(old,snapshot,changed,out result,out _))
                            throw new InvalidOperationException("missed incremental");
                    }
                    else result=MarkdownSemanticSnapshot.Parse(changed);
                    var ms=Stopwatch.GetElapsedTime(t).TotalMilliseconds;var bytes=GC.GetAllocatedBytesForCurrentThread()-b;
                    GC.KeepAlive(result);
                    if(i>=0){if(local){b2[i]=ms;bb+=bytes;}else {a[i]=ms;ba+=bytes;}}
                }
                Trial(i%2==0);Trial(i%2!=0);
            }
            Sample499("parseFull."+label,a,ba);Sample499("parseRetained."+label,b2,bb);
        }
    }
}
