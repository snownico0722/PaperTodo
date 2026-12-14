"""Only isolated detached copies are instrumented. Never launch a browser.
Event coordinates are the center of actual AvalonEdit glyphs; use synthetic WPF routes.
"""
from pathlib import Path
from tempfile import TemporaryDirectory
import shutil, subprocess, sys, platform, hashlib
root=Path(__file__).resolve().parents[2]
checks=Path('tests/PaperTodo.MarkdownEditingChecks')
vendor=Path('vendor/wpf-notifyicon')
exe='PaperTodo.MarkdownEditingChecks.exe'
base='0a6d7f656870781ea39953ca52704edf72edf396'
candidate='170b2e2f0d7cf225dbcb59a771d56a002e935e61'
def git(folder,*args):
    return subprocess.check_output(['git','-C',str(folder),*args],encoding='utf-8').strip()

def copy(folder,src,pin):
    subprocess.run(['git','clone','-q','--local','--no-checkout','--no-hardlinks',str(src),str(folder)],check=True)
    git(folder,'-c','advice.detachedHead=false','checkout','-q','--detach',pin)
    assert git(folder,'rev-parse','HEAD')==pin

def change(path,old,new):
    s=path.read_text(encoding='utf-8-sig')
    if s.count(old)!=1: raise ValueError(str(path)+' unexpected source '+old)
    path.write_text(s.replace(old,new),encoding='utf-8',newline='\n')

def stage(temp,tag,pin):
    folder=temp/tag
    copy(folder,root,pin)
    copy(folder/vendor,root/vendor,git(folder,'rev-parse','HEAD:'+vendor.as_posix()))
    shutil.copyfile(Path(__file__).with_name('OffSafe.cs.txt'),folder/checks/'OffSafe.cs')
    change(folder/checks/'Program.cs','        if (args is ["--benchmark"])',
           '        if (args is ["--off-safe", var experiment, var trial]) return RunOffSafe(experiment,trial);\n        if (args is ["--benchmark"])')
    p=folder/'src/PaperWindow.Note.cs'
    s=p.read_text(encoding='utf-8-sig')
    i=s.index('        static void OpenMarkdownLink(string url)')
    j=s.index('        box.TextChanged +=',i)
    s=s[:i]+'''        static void OpenMarkdownLink(string url) => OffSafeProbe.Opened = url;

'''+s[j:]
    assert 'Process.Start(new ProcessStartInfo(url)' not in s
    s=s.replace('        _showNotePreview = ShowPreview;', '''        _showNotePreview = ShowPreview;
        OffSafeProbe.Edit = () => ShowEditor(false);
        OffSafeProbe.Preview = ShowPreview;''')
    # Leave real mode selection and Ctrl predicates in their original handlers.
    # Inject only relative pointer coordinates (and a flagged modifier if no desktop key state).
    start=s.index('        MouseButtonEventHandler noteMouseDown')
    end=s.index('        box.MouseLeave +=',start)
    h=s[start:end].replace('Keyboard.Modifiers & ModifierKeys.Control',
                            '(OffSafeProbe.Keys ?? Keyboard.Modifiers) & ModifierKeys.Control')
    assert h.count('OffSafeProbe.Keys')==2
    h=h.replace('e.GetPosition(box.TextArea.TextView)','(OffSafeProbe.Point ?? e.GetPosition(box.TextArea.TextView))')
    h=h.replace('var point = e.GetPosition(box);','var point = OffSafeProbe.Point is { } pt ? box.TextArea.TextView.TranslatePoint(pt,box) : e.GetPosition(box);')
    h=h.replace('                out _);\n            if (isPreviewing)','                out var observedUrl);\n            if (OffSafeProbe.Point != null) OffSafeProbe.Hovered = isOverLink ? observedUrl : "";\n            if (isPreviewing)')
    assert 'OffSafeProbe.Hovered =' in h
    s=s[:start]+h+s[end:]+'''
internal static class OffSafeProbe
{
    internal static Action Edit=null!,Preview=null!;
    internal static Point? Point;
    internal static ModifierKeys? Keys;
    internal static string? Opened,Hovered;
    internal static int Full,Cache,Local,UrlCache,Rejected;
    internal static bool Bypass;
    internal static double FullMs,GuardMs;
    internal static void Reset() { Full=Cache=Local=UrlCache=Rejected=0; FullMs=GuardMs=0; }
}
'''
    p.write_text(s,encoding='utf-8')
    p=folder/'src/MarkdownSemanticDocument.cs'
    change(p,'            snapshot = _snapshot ??= MarkdownSemanticSnapshot.Parse(_document.Text);',
        '''            var timed = !_tracking && _snapshot == null;
            if(!_tracking) { if(timed) OffSafeProbe.Full++; else OffSafeProbe.Cache++; }
            var before = System.Diagnostics.Stopwatch.GetTimestamp();
            snapshot = _snapshot ??= MarkdownSemanticSnapshot.Parse(_document.Text);
            if(timed)OffSafeProbe.FullMs += System.Diagnostics.Stopwatch.GetElapsedTime(before).TotalMilliseconds;''')
    if tag=='candidate':
        p=folder/'src/MarkdownTextBox.SemanticEditing.cs'
        change(p,'out plan))\n                return true;', 'out plan)) { OffSafeProbe.Local++; return true; }')
        change(p,'if (_semanticDocument is { HasCurrentSnapshot: false }','if (!OffSafeProbe.Bypass && _semanticDocument is { HasCurrentSnapshot: false }')
        change(p,'PlainDashItem(text) && IsIsolatedDashTail(Document.Text) &&','PlainDashItem(text) && ProbeDashGuard() &&')
        change(p,'    private static bool IsIsolatedDashTail(','''    private bool ProbeDashGuard()
    {
        var before = System.Diagnostics.Stopwatch.GetTimestamp();
        bool answer = IsIsolatedDashTail(Document.Text);
        OffSafeProbe.GuardMs += System.Diagnostics.Stopwatch.GetElapsedTime(before).TotalMilliseconds;
        return answer;
    }
    private static bool IsIsolatedDashTail(''')
        p=folder/'src/MarkdownTextBox.LinkHover.cs'
        change(p,'if (_offOpeningUrl != null) return _offOpeningUrl;',
               'if (_offOpeningUrl != null) { OffSafeProbe.UrlCache++; return _offOpeningUrl; }')
        change(p,'return _offOpeningUrl = single;','OffSafeProbe.Local++; return _offOpeningUrl = single;')
        change(p,'if (!MayContainHttpLink(line) || !MayHitBareHttpToken(line, offset))\n                    return false;',
            '''if (!MayContainHttpLink(line)) return false;
                if (!OffSafeProbe.Bypass && !MayHitBareHttpToken(line, offset)) { OffSafeProbe.Rejected++; return false; }''')
        change(p,"if (!MayContainHttpLink(line)) return false;", "if (!MayContainHttpLink(line)) return false; var started = System.Diagnostics.Stopwatch.GetTimestamp();")
        change(p,"snapshot = IsolatedOpeningUrl(line);", "if(!OffSafeProbe.Bypass){ snapshot = IsolatedOpeningUrl(line); OffSafeProbe.GuardMs+=System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds; }")
    print('SAFE499 PIN',tag,pin,'probe-only-diff:',git(folder,'diff','--name-only','--','src') or 'none',flush=True)
    output=subprocess.run(['dotnet','build',checks.as_posix(),'-c','Release','-v:q','--nologo'],cwd=folder,
       text=True,encoding='utf-8',errors='replace',stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
    if output.returncode:
        print(output.stdout[-5000:]);output.check_returncode()
    return next((folder/checks/'bin/Release').rglob(exe)).parent


def run(temp,build,tag,job):
    target=temp/(tag+'-'+job)
    shutil.copytree(build,target,ignore=shutil.ignore_patterns('*.json.bak','data.json','plugins'))
    (target/'.owned499').write_text('isolated host')
    result=subprocess.run([str(target/exe),'--off-safe',tag,job],cwd=target,timeout=175)
    print('SAFE499 RESULT',tag,job,result.returncode,flush=True)
    result.check_returncode()
    if job=='control':
        import json
        return json.loads((target/'control.json').read_text(encoding='utf-8-sig'))

with TemporaryDirectory(prefix='safeoff_') as tmp:
    temp=Path(tmp)
    builds={tag:stage(temp,tag,sha) for tag,sha in [('base',base),('candidate',candidate)]}
    if '--diagnose' in sys.argv:
        for key,build in builds.items():
            try:run(temp,build,key,'diagnose')
            except Exception as exc:print('SAFE499 DIAGNOSE',key,exc)
        sys.exit(1)
    basefacts=run(temp,builds['base'],'base','control')
    facts=run(temp,builds['candidate'],'candidate','control')
    diff=[k for k in set(basefacts)|set(facts) if facts.get(k)!=basefacts.get(k)]
    print('SAFE499 MATRIX',len(facts),'deltas',diff,flush=True)
    if diff:raise RuntimeError('semantic mismatch')
    for tag,test in [('base','early'),('candidate','early'),('candidate','matched'),('base','matched'),('candidate','paired')]:
        run(temp,builds[tag],tag,test)
    print('SAFE499 COMPLETE')
