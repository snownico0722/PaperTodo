"""Single Windows Release runner. Isolated products, test files and per-run data; no user profile.
Never mutates source checkout. Optional L and E changes exist ONLY in disposable probe copies.
"""
from pathlib import Path
from tempfile import TemporaryDirectory
import shutil, subprocess, sys, platform, hashlib
root=Path(__file__).resolve().parents[2]
checks=Path('tests/PaperTodo.MarkdownEditingChecks')
vendor=Path('vendor/wpf-notifyicon')
exe='PaperTodo.MarkdownEditingChecks.exe'
base='4095adcd51a51ee139de9de24c40285155468f71'
phase='42758f5268a163346b8fabffbaecff0f47336337'
images='92326a8015dd2f496c1b859af4c90db58529a8f2'
candidate='65cfc2bcc48854bf66bfa3b002f7547ed24a51e5'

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
    for name in ['Program.cs','Safe499.cs','Measure499.cs','Cache499.cs']:
        shutil.copyfile(root/checks/name,folder/checks/name)
    if tag=='line':
        p=folder/'src/MarkdownSemanticCollapseLayout.cs'
        change(p,'ShiftCandidate(_candidates[index], delta, newLineStarts)','ShiftCandidate(_candidates[index], delta, newLineStarts.Length - _lineStarts.Length)')
        change(p,'int[] newLineStarts) =>','int lineDelta) =>')
        change(p,'LineZero = MarkdownSemanticCollapseLayout.FindLine(newLineStarts, candidate.Start + delta),','LineZero = candidate.LineZero + lineDelta,')
    elif tag=='ends':
        p=folder/'src/PaperWindow.Note.cs'
        change(p,'''        ScriptExecutionService.IsMarker(box.Document.GetText(box.Document.GetLineByNumber(1)));''','''        (box.Document.GetCharAt(0) is '!' || char.IsWhiteSpace(box.Document.GetCharAt(0))) &&
        ScriptExecutionService.IsMarker(box.Document.GetText(box.Document.GetLineByNumber(1)));''')
        p=folder/'src/MarkdownTextBox.cs'
        change(p,'        if (!MarkdownImageReferences.TryParseReferenceLine(Document.GetText(lastLine), out _))','''        if (lastLine.Length == 0) return false;
        var first = Document.GetCharAt(lastLine.Offset);
        if (first != '!' && !char.IsWhiteSpace(first)) return false;
        if (!MarkdownImageReferences.TryParseReferenceLine(Document.GetText(lastLine), out _))''')
    print('W499 PIN',tag,pin,'probe-only-diff:',git(folder,'diff','--name-only','--','src') or 'none',flush=True)
    output=subprocess.run(['dotnet','build',checks.as_posix(),'-c','Release','-v:q','--nologo'],cwd=folder,
       text=True,encoding='utf-8',errors='replace',stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
    if output.returncode:
        print(output.stdout[-5000:]);output.check_returncode()
    return next((folder/checks/'bin/Release').rglob(exe)).parent

def run(temp,build,tag,job,round=0):
    target=temp/(tag+'-'+job+str(round))
    shutil.copytree(build,target,ignore=shutil.ignore_patterns('*.json.bak','data.json','plugins'))
    (target/'.owned499').write_text('isolated host')
    result=subprocess.run([str(target/exe),'--safe499',tag,job],cwd=target,timeout=160)
    print('W499 RESULT',tag,job,result.returncode,flush=True)
    return result.returncode

print('W499 platform',platform.platform(),subprocess.check_output(['dotnet','--version'],text=True).strip())
with TemporaryDirectory(prefix='w499_') as tmp:
    temp=Path(tmp);builds={};failures=[]
    pins={'base':base,'phase':phase,'images':images,'line':candidate,'ends':candidate}
    if candidate!=images:pins['guard']=candidate
    for tag,pin in pins.items():
        try:
            builds[tag]=stage(temp,tag,pin)
            if run(temp,builds[tag],tag,'check'):failures.append(tag)
        except Exception as ex:
            failures.append(tag); print('W499 ERROR',tag,ex,flush=True)
    if failures:
        print('W499 failed correctness; no timing:',failures);sys.exit(2)
    for tag in ['base','phase','images','guard','line','ends']:
        job=tag if tag in ('line','ends') else ('primary' if tag=='guard' else 'normal')
        if run(temp,builds[tag],tag,job):failures.append(tag+'.'+job)
    if run(temp,builds['base'],'base','off'):failures.append('off')
    if failures:raise RuntimeError(str(failures))
    print('W499 DONE')
