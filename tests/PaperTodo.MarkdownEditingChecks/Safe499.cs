using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Rendering;
using PaperTodo;

internal static partial class Program
{
    private static string variant499 = "";
    private static int mismatches499, unstable499, checks499;
    private const BindingFlags Instance499 = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static object Member499(object x, string name) =>
        x.GetType().GetField(name,Instance499)?.GetValue(x) ??
        x.GetType().GetProperty(name,Instance499)?.GetValue(x) ??
        throw new Exception("Missing " + name);
    private static void Log499(string x) => Console.WriteLine($"W499 {variant499} {x}");
    private static string Fill499(string paragraph,int n=98000) =>
        string.Concat(Enumerable.Repeat(paragraph,n/paragraph.Length+1))[..n];
    private const string Body499 = "这是一段用于长文编辑的正文，每一轮都在相同位置插入和删除同一个字。\n\n" +
        "## Heading\n\n有 **粗体**、*斜体*、[链接](https://example.org) 和 `code`。\n\n";

    private sealed class Note499 : IDisposable
    {
        internal readonly PaperWindow Window;
        internal readonly MarkdownTextBox Box;
        internal readonly AppController Controller;
        internal readonly PaperData Paper;
        internal readonly LineCounter Counter = new();
        internal readonly double Open;
        internal readonly long Bytes;
        internal int Hits
        {
            get
            {
                var presentation=Member499(Member499(Window,"_markdownBodySession"),"_semanticPresentation");
                return (int?)presentation.GetType().GetProperty("SafeLocalHits",Instance499)?.GetValue(presentation)??0;
            }
        }
        internal Note499(AppController c, string source, string mode, bool animation=false)
        {
            Controller=c;
            c.State.MarkdownRenderMode=mode;
            c.State.MarkdownEditAnimationEnabled=animation;
            Paper=new PaperData { Type=PaperTypes.Note, Width=800,Height=600,X=10,Y=10,Content=source };
            c.State.Papers.Add(Paper);
            var allocated=GC.GetAllocatedBytesForCurrentThread();
            var t=Stopwatch.GetTimestamp();
            Window=new PaperWindow(Paper,c);
            Window.ShowActivated=false;
            Window.Show();
            Box=(MarkdownTextBox)Member499(Window,"_noteBox");
            Layout();
            Open=Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Bytes=GC.GetAllocatedBytesForCurrentThread()-allocated;
            Require(Box.MaxLength==100000 && Box.TextArea.TextView.VisualLines.Count>0,"real note / visible view");
            Box.TextArea.TextView.LineTransformers.Add(Counter);
        }
        internal void Edit(int pos)
        {
            Box.SetPreviewMode(false);
            Box.CaretOffset=pos;
            Box.Select(pos,0);
            Layout();
            Require(!Box.IsReadOnly && !Box.IsPreviewMode,"host editor not writable");
        }
        internal void Layout()
        {
            Pump();
            Window.UpdateLayout();
            Box.TextArea.TextView.EnsureVisualLines();
        }
        internal void Settle(bool animation)
        {
            Layout();
            if(animation) { var timer=Stopwatch.StartNew(); do{Thread.Sleep(16);Layout();}while(timer.ElapsedMilliseconds<210); }
            Layout();
        }
        internal string[] Signature()
        {
            return Box.TextArea.TextView.VisualLines.Select(v =>
            {
                string contents=string.Join(";", v.Elements.Select(e=>
                {
                    var props=e.TextRunProperties;
                    var type=props.Typeface;
                    var color=props.ForegroundBrush is SolidColorBrush b ? b.Color.ToString()+"/"+b.Opacity.ToString("F3") : props.ForegroundBrush?.ToString();
                    return $"{e.GetType().Name}:{e.RelativeTextOffset},{e.DocumentLength},{e.VisualLength},{type?.FontFamily.Source},{type?.Weight},{type?.Style},{props.FontRenderingEmSize:F3},{color}";
                }));
                return $"{v.FirstDocumentLine.LineNumber}:{v.FirstDocumentLine.Offset}-{v.LastDocumentLine.EndOffset}:{v.VisualLength}:"+
                    string.Join(",", v.TextLines.Select(t=>$"{t.WidthIncludingTrailingWhitespace:F3}/{t.Height:F3}"))+":"+contents;
            }).ToArray();
        }
        internal void CheckView(string why,bool animation=false)
        {
            Settle(animation);
            var natural=Signature();
            string[] Reference()
            {
                Box.TextArea.TextView.Redraw(DispatcherPriority.Render); Settle(false); return Signature();
            }
            var one=Reference();var two=Reference();
            checks499++;
            var result="PASS";
            if(one.Length==0 || !one.SequenceEqual(two)){unstable499++;result="UNSTABLE";}
            else if(!natural.SequenceEqual(one)){mismatches499++;result="STALE";}
            var changes=Enumerable.Range(0,Math.Max(one.Length,natural.Length)).Where(i=>one.ElementAtOrDefault(i)!=natural.ElementAtOrDefault(i)).ToList();
            Log499($"check={why} result={result} rows={natural.Length} changed={changes.Count} hits={Hits}");
            if(changes.Count>0)
            {
                var k=changes[0];Log499("observed="+natural.ElementAtOrDefault(k));Log499("forced="+one.ElementAtOrDefault(k));
            }
        }
        public void Dispose()
        {
            Window.CloseForReal();Controller.State.Papers.Remove(Paper);Pump();
        }
    }
    private static void Check499(AppController controller)
    {
        var repeated=string.Concat(Enumerable.Repeat("~~~\n**a**\n\n",1000));
        foreach(var mode in new[]{MarkdownRenderModes.Basic,MarkdownRenderModes.Full})
        {
            using var n=new Note499(controller,repeated,mode);
            n.Edit(0);n.CheckView(mode+".before");
            n.Box.Document.Remove(0,11);
            Equal(repeated[11..],n.Box.Text,"repeat delete");
            n.CheckView(mode+".repeatDelete");
            Require(n.Box.Undo(),"repeat undo");Equal(repeated,n.Box.Text,"repeat undo");
            n.CheckView(mode+".repeatUndo");
        }
        foreach(var anim in new[]{false,true})
        {
            foreach(var undo in new[]{false,true})
            {
                var prefix=undo?"0123456789"+new string('a',540)+"\n\n**foo**\n\n":"X**foo\nbar**\n\n";
                using var n=new Note499(controller,prefix+Fill499("plain paragraph\n\n",12000),MarkdownRenderModes.Full,anim);
                n.Edit(0);n.Settle(anim);
                n.Box.Document.Remove(0,undo?10:1);
                if(undo)
                {
                    n.Box.CaretOffset=n.Box.Document.GetLineByNumber(3).Offset+2;
                    n.Settle(anim);Require(n.Box.Undo(),"undo failed");
                }
                n.CheckView("strong."+undo+"."+anim,anim);
            }
            using var p=new Note499(controller,Fill499(Body499,13000),MarkdownRenderModes.Full,anim);
            p.Edit(7);
            p.Box.TextArea.PerformTextInput("测");p.CheckView("plain."+anim,anim);
            EditingCommands.Backspace.Execute(null,p.Box.TextArea);
            p.CheckView("back."+anim,anim);
            Equal(Fill499(Body499,13000),p.Box.Text,"backspace command");
            p.Box.TextArea.PerformTextInput("甲");p.Box.TextArea.PerformTextInput("乙");
            p.CheckView("sameFrame."+anim,anim);
            p.Box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
            p.Box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
            p.Box.SetMarkdownRenderMode(MarkdownRenderModes.Full);
            p.CheckView("mode."+anim,anim);
        }
    }
    private static int RunSafe499(string variant,string job)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        variant499=variant;
        if(!File.Exists(Path.Combine(AppContext.BaseDirectory,".owned499")))throw new Exception("fresh fixture only");
        using var c=new AppController();
        Log499("windows="+Environment.OSVersion+" dotnet="+Environment.Version+" fixture="+job);
        if(job=="check") {Check499(c);Controls499(c);Remote499();}
        else if(job=="off") Off499(c);
        else Hot499(c,job);
        Log499($"summary checks={checks499} unstable={unstable499} stale={mismatches499}");
        return unstable499==0 && (mismatches499==0 || variant is "base" or "phase" or "images")?0:2;
    }
}
