using ICSharpCode.AvalonEdit.Document;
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
    private const BindingFlags Instance499 = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static object Member499(object x, string name) =>
        x.GetType().GetField(name,Instance499)?.GetValue(x) ??
        x.GetType().GetProperty(name,Instance499)?.GetValue(x) ??
        throw new Exception("Missing " + name);
    private static string Fill499(string paragraph,int n=98000) =>
        string.Concat(Enumerable.Repeat(paragraph,n/paragraph.Length+1))[..n];
    private sealed class Note499 : IDisposable
    {
        internal readonly PaperWindow Window;
        internal readonly MarkdownTextBox Box;
        internal readonly AppController Controller;
        internal readonly PaperData Paper;
        internal Note499(AppController c, string source, string mode, bool animation=false)
        {
            Controller=c;
            c.State.MarkdownRenderMode=mode;
            c.State.MarkdownEditAnimationEnabled=animation;
            Paper=new PaperData { Type=PaperTypes.Note, Width=800,Height=600,X=10,Y=10,Content=source };
            c.State.Papers.Add(Paper);
            Window=new PaperWindow(Paper,c);
            Window.ShowActivated=false;
            Window.Show();
            Box=(MarkdownTextBox)Member499(Window,"_noteBox");
            Layout();
            Require(Box.MaxLength==100000 && Box.TextArea.TextView.VisualLines.Count>0,"real note / visible view");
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
        public void Dispose()
        {
            Window.CloseForReal();Controller.State.Papers.Remove(Paper);Pump();
        }
    }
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

    private static void Log499(string message) => Console.WriteLine($"OFF499 {Off499Probe.Mode} {message}");
    private static MarkdownSemanticDocument Semantic(Note499 n) =>
        (MarkdownSemanticDocument)Member499(n.Box,"_semanticDocument");

    private sealed record Observation(double Wall, double Text, double Ast, double Parse, double Splice,
        double Scan, long Bytes, int Full, int Local, int Window, int Project, int Cached, int LineCache,
        int Reject, int Fallback);

    private sealed class Samples(string name)
    {
        private readonly List<Observation> _samples = new();
        internal void Measure(int i, Action run)
        {
            Off499Probe.Reset();
            var b = GC.GetAllocatedBytesForCurrentThread();
            var t = Stopwatch.GetTimestamp();
            run();
            var ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread()-b;
            if (i < 0) return;
            _samples.Add(new(ms,Off499Probe.Materialize,Off499Probe.Ast,Off499Probe.Parse,
                Off499Probe.Splice,Off499Probe.Scan,bytes,Off499Probe.Full,Off499Probe.Local,
                Off499Probe.Window,Off499Probe.Project,Off499Probe.Cached,Off499Probe.ProjectCached,
                Off499Probe.Reject,Off499Probe.Fallback));
        }
        internal void Print()
        {
            var s = _samples;
            double Q(Func<Observation,double> f,double p=.5) =>
                s.Select(f).Order().ElementAt((int)Math.Ceiling(s.Count*p)-1);
            int windows=s.Sum(x=>x.Project+x.Local);
            Log499($"group={name} n={s.Count} p50={Q(x=>x.Wall):F4} p95={Q(x=>x.Wall,.95):F4} bytes={s.Sum(x=>x.Bytes)/s.Count} " +
                $"get={Q(x=>x.Text):F4} semantic={Q(x=>x.Parse):F4} ast={Q(x=>x.Ast):F4} splice={Q(x=>x.Splice):F4} " +
                $"scan={Q(x=>x.Scan):F4} rest={Q(x=>x.Wall-x.Text-x.Parse-x.Scan):F4} full={s.Sum(x=>x.Full)} local={s.Sum(x=>x.Local)} " +
                $"project={s.Sum(x=>x.Project)} cache={s.Sum(x=>x.Cached)} lineCache={s.Sum(x=>x.LineCache)} reject={s.Sum(x=>x.Reject)} " +
                $"fallback={s.Sum(x=>x.Fallback)} meanChars={(windows==0?0:s.Sum(x=>x.Window)/windows)}");
            Log499("raw="+name+" "+string.Join(",",s.Select(x=>x.Wall.ToString("F4"))));
        }
    }

    private const string Url = "hTtPs://example.com/test";
    private const string Plain = "plain paragraph\n\n";
    private const string Rich = "段落含 **粗体** 和 [链接](https://example.org)\n\n";
    private static string Intro(string paragraph=Plain) =>
        string.Concat(Enumerable.Repeat(paragraph,96000/paragraph.Length));
    private static Point Over(Note499 n,int p)
    {
        var view=n.Box.TextArea.TextView;
        var segment=new TextSegment { StartOffset=p, Length=2 };
        var rect=BackgroundGeometryBuilder.GetRectsForSegment(view,segment,true).First();
        return new Point(rect.X+rect.Width/2,rect.Y+rect.Height/2);
    }
    private static string Query(Note499 n,Point p,bool hover)
    {
        string url;
        bool ok=hover ? n.Box.TryGetOpenableLinkFromTextViewPointFast(p,out url) :
            n.Box.TryGetOpenableLinkFromTextViewPoint(p,out url);
        return ok?url:"";
    }
    private static void Enter499(AppController c, string name,string source,bool list)
    {
        using var n=new Note499(c,source,MarkdownRenderModes.Off);
        n.Edit(source.Length);
        var box=n.Box;
        var enter=new Samples("enter."+name);
        var typing=new Samples("type."+name);
        for(int i=-4;i<32;++i)
        {
            int start=box.CaretOffset;
            bool handled=false;
            enter.Measure(i,() => { handled=box.TryHandleSemanticEnter(); n.Layout(); });
            Require(handled && box.CaretOffset>start,"Enter "+name);
            var addition=box.Document.GetText(start,box.CaretOffset-start);
            Require(addition.TrimEnd(' ','-') is "\r\n" or "\n" or "\r","newline: "+name);
            Require(addition.EndsWith("- ")==list,"list continuation: "+name);
            typing.Measure(i,() => { Type499(box,"x");n.Layout(); });
        }
        enter.Print();typing.Print();
        Log499($"retained={name} chars={Semantic(n).RetainedChars} current={Semantic(n).HasCurrentSnapshot} len={box.Document.TextLength}");
    }
    private static void NewLink499(AppController c, bool preview, bool hover)
    {
        var source=Url+"\n\n"+Intro()+"tail";
        var tag=(preview?"preview":"edit")+"."+(hover?"hover":"click");
        var samples=new Samples(tag+".open");
        var warmed=new Samples(tag+".warm");
        for(int i=-2;i<20;++i)
        {
            using var n=new Note499(c,source,MarkdownRenderModes.Off);
            if(!preview)n.Edit(1);else {n.Box.SetPreviewMode(true);n.Layout();}
            var p=Over(n,10);
            string url="";
            Require(!Semantic(n).HasCurrentSnapshot,"cold on first link");
            samples.Measure(i,() => {url=Query(n,p,hover);n.Layout();});
            Require(url.Contains("example.com/test"),"open "+tag+" "+url);
            warmed.Measure(i,() => {url=Query(n,p,hover);n.Layout();});
            Require(url.Contains("example.com/test"),"warm "+tag);
        }
        samples.Print();warmed.Print();
    }
    private static void Link499(AppController c,string name,string head,int at,bool preview,
        bool hover,bool expected,bool changeUrl=false,bool afterSwitch=false,string paragraph=Plain)
    {
        var source=head+"\n\n"+Intro(paragraph)+"tail";
        using var n=new Note499(c,source,MarkdownRenderModes.Off);
        var box=n.Box;
        if(!preview)n.Edit(1);else {box.SetPreviewMode(true);n.Layout();}
        var samples=new Samples(name);
        string actual="";
        for(int i=-4;i<24;++i)
        {
            var tail=i%2==0?"x":"y";
            if(afterSwitch)
            {
                box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);n.Layout();
                box.SetMarkdownRenderMode(MarkdownRenderModes.Off);n.Layout();
            }
            else
            {
                box.Document.Replace(changeUrl?head.Length-1:box.Document.TextLength-1,1,tail);
                n.Layout();
            }
            Require(!Semantic(n).HasCurrentSnapshot,"invalidated before "+name);
            var p=Over(n,at);
            samples.Measure(i,()=>{actual=Query(n,p,hover);n.Layout();});
            Require((actual.Length>0)==expected && (!changeUrl || actual.EndsWith(tail)),"hit "+name+" "+actual);
        }
        samples.Print();
    }

    private static bool Fresh499(MarkdownSemanticSnapshot value,string source)
    {
        var actual=MarkdownSemanticSnapshot.Parse(source);
        return value.Spans.SequenceEqual(actual.Spans) && value.Links.SequenceEqual(actual.Links)
            && actual.LineStarts.SequenceEqual(value.LineStarts)
            && Enumerable.Range(0,actual.LineCount).All(i=>actual.GetLine(i)==value.GetLine(i));
    }
    private static void State499(AppController c)
    {
        string old=Intro()+"- item one\n- item two";
        using(var n=new Note499(c,old,MarkdownRenderModes.Off))
        {
            n.Edit(old.Length);
            var doc=Semantic(n);
            Require(doc.TryGetCurrent(out var before),"original");
            Require(doc.TryGetCurrent(out var cached) && ReferenceEquals(cached,before),"same cache");
            n.Box.Document.Insert(old.Length,"\n- x");
            Require(!doc.HasCurrentSnapshot && doc.TryGetCurrent(out var after) &&
                Fresh499(after,n.Box.Text),"changed short list");
            n.Box.Undo(); n.Layout();
            Require(doc.TryGetCurrent(out var undo) && Fresh499(undo,old),"undo");
            n.Box.Document.Insert(0,"~~~\n");
            n.Box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
            Require(doc.TryGetCurrent(out var switched) && switched.GetLine(2).IsCode &&
                Fresh499(switched,n.Box.Text),"switch to Basic");
            n.Box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
            Require(!doc.HasCurrentSnapshot && doc.RetainedChars==0 && doc.Projection==null,"clear on switch");
            Require(doc.TryGetCurrent(out _),"prime stale");
            for(int k=0;k<33;k++)n.Box.Document.Insert(n.Box.Document.TextLength,"z");
            Require(!doc.HasCurrentSnapshot && doc.RetainedChars==0,"budget eviction");
            Log499($"lifecycle=PASS lines={before.LineCount} spans={before.Spans.Count} chars={old.Length}");
        }

        // Before/after full semantic oracle for edits outside the target token.
        // A successful locality return is not evidence of semantic equivalence.
        foreach(var pair in new[]{
            ("longCode","header\n"+Fill499("some text\n",5600)+Url+"\nmore words\x60\n\n"+Intro()[..4600],"\x60"),
            ("fence",Intro()+"- old","~~~\n"),
            ("def","[x][ref]\n\n"+Intro()+"[ref]: https://example.com","\n"),
            ("normal",Intro()+"- before","x")})
        {
            var (name,text,insertion)=pair;
            using var n=new Note499(c,text,MarkdownRenderModes.Off);
            var doc=Semantic(n);
            Require(doc.TryGetCurrent(out var a),"warm");
            n.Box.Document.Insert(0,insertion);
            Off499Probe.Reset();
            Require(doc.TryGetCurrent(out var b),"new");
            bool same=Fresh499(b,n.Box.Text);
            Log499($"oracle={name} same={same} linksBefore={a.Links.Count} after={b.Links.Count} fresh={MarkdownSemanticSnapshot.Parse(n.Box.Text).Links.Count} local={Off499Probe.Local} full={Off499Probe.Full} window={Off499Probe.Window}");
            if(Off499Probe.Mode!='B')Require(same,name);
        }
    }

    private static Dictionary<string,string> Facts499(AppController c)
    {
        var facts=new Dictionary<string,string>();
        foreach(string tail in new[] {"- text","- ","- 中文","1. first","2) next","* abc","+ plus",
            "- [ ] task","2026 title","-no","--","---","- one\n  - inner","> - quote","- > quote",
            "    - code","~~~\n- fenced","\\- escaped","[ref]: http://example.org\n\n- [ref]",
            "sentence\n- second","- abc\r\n- after","- one\n    1. one","   - leading"})
        {
            string source=Intro(Rich)[..9000]+"\n\n"+tail;
            using var n=new Note499(c,source,MarkdownRenderModes.Off);
            n.Edit(source.Length);
            var b=n.Box;
            Require(b.TryHandleSemanticEnter(),"check Enter");
            n.Layout();
            facts["enter."+facts.Count]=b.Text[9000..]+"@"+b.CaretOffset;
            b.Undo();n.Layout();
            Require(b.Text==source,"Enter undo "+tail);
        }
        foreach(string head in new[]{Url,"http://example.com/a","abc "+Url+" xyz","\x60"+Url+"\x60","~~~\n"+Url+"\n~~~",
            "    "+Url,"["+Url+"](http://example.org)","<"+Url+">","\\"+Url,"**"+Url+"**",
            "> "+Url,"- "+Url,"text here "+Url+" extra","other\n\n"+Url,"\u3000"+Url,
            Url+".","first\n\n"+Url+"?k=a&v=2",Url+" "+Url,"[ref]: "+Url})
        {
            var source=head+"\n\n"+Intro(Rich)[..9000];
            using var n=new Note499(c,source,MarkdownRenderModes.Off);
            n.Edit(0);
            var b=n.Box;
            var at=head.IndexOf("example.",StringComparison.Ordinal);
            foreach(int offset in new[]{at,0})
            {
                var p=Over(n,offset);
                string first=Query(n,p,true), second=Query(n,p,false);
                Require(first==second,"hover/click disagree");
                facts["url."+facts.Count]=first;
            }
            b.Document.Insert(0,"~~~\n"); n.Layout();
            facts["urlFence."+facts.Count]=Query(n,Over(n,at+4),false);
            b.Undo(); n.Layout();
            facts["urlUndo."+facts.Count]=Query(n,Over(n,at),true);
        }
        return facts;
    }
    // A remote delimiter can turn a link which the old snapshot recognized into
    // inline code. The source is ONE paragraph, not a paragraph interrupted by a blank.
    private static void RemoteInline499(AppController c)
    {
        string prefix="\x60link "+Url+"\n"+Fill499("some text\n",5600)+"more words";
        string source=prefix+"x\n\n"+Intro()[..5000];
        using var n=new Note499(c,source,MarkdownRenderModes.Off);
        n.Edit(0);
        var doc=Semantic(n);
        string first=Query(n,Over(n,15),true);
        Require(first.Contains("example.com/test"),"remote link starts open");
        n.Box.Document.Replace(prefix.Length,1,"\x60");n.Layout();
        Off499Probe.Reset();
        string hover=Query(n,Over(n,15),true),click=Query(n,Over(n,15),false);
        var fresh=MarkdownSemanticSnapshot.Parse(n.Box.Text);
        var freshLinks=fresh.Links.Count;
        int local=Off499Probe.Local, window=Off499Probe.Window;
        n.Box.Undo();n.Edit(0);n.Box.ScrollToLine(1);n.Layout();
        string undo=Query(n,Over(n,15),true);
        Log499($"remoteInline=case first={first.Length>0} hover={hover.Length>0} click={click.Length>0} freshLinks={freshLinks} local={local} window={window} undo={undo.Length>0}");
        Require(freshLinks==0 && undo==first,"oracle/Undo");
        if(Off499Probe.Mode!='B')Require(hover=="" && click=="","remote code must block link");
    }

    private static int RunOffLatency()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        if(!File.Exists(Path.Combine(AppContext.BaseDirectory,".owned499")))throw new Exception("fresh fixture only");
        using var c=new AppController();
        Log499($"os={Environment.OSVersion} dotnet={Environment.Version} ordinary={Intro().Length} rich={Intro(Rich).Length}");
        Dictionary<string,string>? oracle=null;
        int errors=0;
        void Try(string name,Action run)
        {
            try {run();}
            catch(Exception ex){Log499("ERROR "+name+" "+ex); errors++;}
        }
        foreach(var mode in "ABCD")
        {
            Off499Probe.Mode=mode;
            Try("State",()=>State499(c));
            Try("remoteInline",()=>RemoteInline499(c));
            Try("Cases",()=>
            {
                var facts=Facts499(c);
                oracle??=facts;
                var diff=facts.Where(p=>!oracle.TryGetValue(p.Key,out var other)||other!=p.Value).Select(p=>p.Key).ToArray();
                Log499($"cases={facts.Count} differences={diff.Length} examples={string.Join(",",diff.Take(10))}");
                if(mode!='B')Require(diff.Length==0,"cases");
            });
        }
        foreach(var mode in "ACD")
        {
            Off499Probe.Mode=mode;
            Try("mixedList",()=>Enter499(c,"mixed",Intro(Rich)+"- item one\n- item two",true));
            Try("mixedLink",()=>Link499(c,"edit.hover.mixed",Url,10,false,true,true,paragraph:Rich));
            Try("code",()=>Link499(c,"preview.hover.inline","\x60"+Url+"\x60",10,true,true,false,paragraph:Rich));
            Try("remoteFence",()=>Enter499(c,"closedFence","~~~\ncode\n~~~\n\n"+Intro(Rich)+"- item one\n- item two",true));
        }
        Log499($"DONE errors={errors}");
        return errors==0?0:1;
    }
}
