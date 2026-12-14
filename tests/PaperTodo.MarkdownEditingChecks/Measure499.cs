using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using PaperTodo;

internal static partial class Program
{
    // After preview, let AvalonEdit dispatch the real input transaction, not Document.Insert.
    // This is synchronous committed text, NOT a hardware or active IME measurement.
    private static void Type499(MarkdownTextBox box,string value)
    {
        var area=box.TextArea;
        var text=new TextComposition(InputManager.Current,area,value);
        var preview=new TextCompositionEventArgs(Keyboard.PrimaryDevice,text) {
            RoutedEvent=TextCompositionManager.PreviewTextInputEvent,Source=area };
        area.RaiseEvent(preview);
        Require(!preview.Handled,"preview rejected text");
        var input=new TextCompositionEventArgs(Keyboard.PrimaryDevice,text) {
            RoutedEvent=TextCompositionManager.TextInputEvent,Source=area };
        area.RaiseEvent(input);
        Require(input.Handled,"text not handled");
    }
    private static void Sample499(string key, double[] times, long bytes, int lines=-1,int hits=-1)
    {
        var raw=string.Join(",",times.Select(t=>t.ToString("F4")));
        Array.Sort(times);
        double Q(double q)=>times[(int)Math.Ceiling(q*times.Length)-1];
        Log499($"data={key} n={times.Length} p50={Q(.50):F3} p95={Q(.95):F3} p99={Q(.99):F3} bytes={bytes/times.Length} lines={lines} hits={hits}");
        Log499($"raw={key} {raw}");
    }
    private static void Edits499(AppController controller, string tag, string source, int pos, string mode, int count=100, bool animation=false)
    {
        using var n=new Note499(controller,source,mode,animation);
        var box=n.Box;
        n.Edit(pos);n.Settle(animation);
        void One(int i)
        {
            if(i%2==0) Type499(box,"测");
            else Require(box.TryHandleSemanticBackspace(),"Backspace handled");
            n.Layout();
        }
        Require(count>0 && count%2==0,"paired edits");
        for(int i=0;i<12;i++)One(i);
        Equal(source,box.Text,"warmup source");
        int startHits=n.Hits;
        n.Counter.Lines=0;
        long bytes=0;
        var times=new double[count];
        for(int i=0;i<count;i++)
        {
            var b=GC.GetAllocatedBytesForCurrentThread();
            long t=Stopwatch.GetTimestamp();One(i);
            times[i]=Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            bytes+=GC.GetAllocatedBytesForCurrentThread()-b;
            Equal(pos+1-i%2,box.CaretOffset,"final caret");
        }
        int lines=n.Counter.Lines, hits=n.Hits-startHits;
        Equal(source,box.Text,"text round-trip");
        Sample499($"{mode}.{tag}.{source.Length}",times,bytes,lines,hits);
    }
    private static void Open499(AppController controller)
    {
        foreach(var (tag,addition,expected) in new[]{
            ("empty","",false),("noImage","plain tail",false),("api","api: sample",false),
            ("fenced","~~~\n![image](i:123)\n~~~",false),("valid","![image](i:123)\n\nend",true),
            ("trimmed","![image](i: 123)\n\nend",true)})
        {
            string source=tag=="empty"?"":Fill499(Body499,96000)+"\n\n"+addition;
            foreach(var mode in tag=="noImage"?new[]{MarkdownRenderModes.Off,MarkdownRenderModes.Full}:new[]{MarkdownRenderModes.Off})
            {
                var times=new double[tag=="noImage"?10:4]; long bytes=0;
                for(int i=-2;i<times.Length;i++)
                {
                    using var n=new Note499(controller,source,mode);
                    Equal(expected,(bool)Member499(n.Box,"_hadInternalImageReferences"),"host image detection: "+tag);
                    if(i>=0){times[i]=n.Open;bytes+=n.Bytes;}
                }
                Sample499("open."+mode+"."+tag,times,bytes);
            }
        }
    }
    private static void Controls499(AppController c)
    {
        foreach (var (src,expected) in new[]{("  !power  \nbody",true),("\t!ps7\n",true),(" !other\n",false),("\n",false),("",false)})
        {
            using var n=new Note499(c,src,MarkdownRenderModes.Off);
            Equal(expected,(bool)Member499(n.Window,"_liveIsScriptCapsule"),"script prefix");
        }
        foreach(var s in new[]{"", " ", "  ![image](i: 123)", "x\r\n", "\t![image](i:123)"})
        {
            using var n=new Note499(c,s,MarkdownRenderModes.Off);
            bool image=s.Contains("i:",StringComparison.Ordinal);
            Require(image ? n.Box.Text.StartsWith(s) && n.Box.Text.Length>s.Length : n.Box.Text==s,"trailing anchor");
        }
        using var ordinary=new Note499(c,Fill499(Body499,98000),MarkdownRenderModes.Full);
        ordinary.Edit(7);int before=ordinary.Hits;
        Type499(ordinary.Box,"测");
        ordinary.CheckView("realInput");
        Require(ordinary.Box.TryHandleSemanticBackspace(),"note Backspace");
        ordinary.CheckView("realBack");
        Log499($"regularHits={ordinary.Hits-before}/2");
        before=ordinary.Hits;
        Type499(ordinary.Box,"丙");
        ordinary.Box.CaretOffset=ordinary.Box.Document.GetLineByNumber(3).Offset+4;
        ordinary.CheckView("caretMoved");
        ordinary.Box.CaretOffset=6;ordinary.Layout();
        ordinary.Box.TextArea.PerformTextInput("甲乙");
        ordinary.CheckView("multiChar");
        using(ordinary.Box.Document.RunUpdate()){
            ordinary.Box.Document.Insert(5,"a");ordinary.Box.Document.Insert(11,"b");}
        ordinary.CheckView("batch");
        ordinary.Box.CaretOffset=7;ordinary.Layout();
        Type499(ordinary.Box,"测");Type499(ordinary.Box,"试");
        ordinary.CheckView("pairedBeforeFlush");
        Require(ordinary.Hits==before,"unsafe local redraw");
        Log499("controls=PASS script/anchor/caret/batch/multiChar");
    }
    private static void Remote499()
    {
        int cases=0;
        foreach(var nl in new[]{"\n","\r\n"})
        {
            var s="abcdef"+nl+nl+string.Concat(Enumerable.Repeat("plain **x** [link](https://example.org)"+nl+nl,275))+
                "# remote ##"+nl+nl+"far \\* escape"+nl;
            var doc=new TextDocument(s);
            var prev=MarkdownSemanticSnapshot.Parse(s);
            var table=MarkdownCollapseTable.Build(prev,s,MarkdownCaretReveal.None);
            void Verify()
            {
                var nextText=doc.Text;
                Require(MarkdownSemanticSnapshot.TryParseIncrementalLocal(s,prev,nextText,out var next,out var w),"remote parse");
                table=table.Rebase(next,nextText,w,MarkdownCaretReveal.None)!;
                Require(table!=null,"table rebase");
                var oracle=MarkdownSemanticSnapshot.Parse(nextText);
                var rebuilt=MarkdownCollapseTable.Build(oracle,nextText,MarkdownCaretReveal.None);
                Require(table!.Candidates.OrderBy(x=>x.Start).ThenBy(x=>x.End).SequenceEqual(
                    rebuilt.Candidates.OrderBy(x=>x.Start).ThenBy(x=>x.End)),"changed remote candidates");
                int idx=nextText.LastIndexOf("# remote",StringComparison.Ordinal);
                Require(idx>w.NewEnd,"remote suffix not independent");
                foreach(int pos in new[]{idx,idx+4,idx+9,nextText.LastIndexOf('\\'),0})
                {
                    var caret=new MarkdownCaretReveal(pos,MarkdownSemanticCollapseLayout.FindLine(oracle.LineStarts,pos));
                    table.SyncTo(caret);
                    Require(table.Runs.SequenceEqual(MarkdownSemanticCollapseLayout.ComputeCollapsedRuns(oracle,nextText,caret)),"remote fold");
                    cases++;
                }
                prev=next;s=nextText;
            }
            doc.Insert(2,"k"); Verify();
            doc.Insert(3,nl); Verify();
            doc.Remove(3,nl.Length); Verify();
            doc.UndoStack.Undo(); Verify();
            doc.UndoStack.Undo(); Verify();
            doc.UndoStack.Redo(); Verify();
        }
        Log499($"remote=PASS checks={cases} LF CRLF insert delete undo redo");
    }
    private static void Hot499(AppController c,string groups)
    {
        var src=Fill499(Body499);
        if(groups is "normal" or "line" or "primary")
        {
            Edits499(c,"head",src,7,MarkdownRenderModes.Full);
            var end=src+"\n\ntext final paragraph";
            Edits499(c,"tail",end,end.Length-3,MarkdownRenderModes.Full,60);
            Edits499(c,"dense","abcdefg xyz\n\n"+Fill499("**foo** *x* `y` ~~abc~~\n\n"),5,MarkdownRenderModes.Full,60);
        }
        if(groups=="normal")
        {
            Edits499(c,"animation",src,7,MarkdownRenderModes.Full,60,true);
            Edits499(c,"inline","hello **bold** here\n\n"+src,3,MarkdownRenderModes.Full,40);
            Edits499(c,"head",src,7,MarkdownRenderModes.Basic,60);
            Edits499(c,"head",src,7,MarkdownRenderModes.Off,60);
            Open499(c);
        }
        if(groups is "normal" or "ends")
        {
            Edits499(c,"single",new string('a',98000),7,MarkdownRenderModes.Off,40);
            Edits499(c,"twoLong",new string('b',48000)+"\n\nabcdefg\n\n"+new string('x',48000),48005,MarkdownRenderModes.Full,40);
        }
    }
}
