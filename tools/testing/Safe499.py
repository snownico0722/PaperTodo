"""Windows Release only. Never use the host's installed data or plugin directory."""
from pathlib import Path
import shutil, subprocess, tempfile
root=Path(__file__).resolve().parents[2]
exe='PaperTodo.MarkdownEditingChecks.exe'
build=next((root/'tests/PaperTodo.MarkdownEditingChecks/bin/Release').rglob(exe)).parent
with tempfile.TemporaryDirectory(prefix='wpf499_') as d:
    target=Path(d)/'host'
    shutil.copytree(build,target,ignore=shutil.ignore_patterns('*.json.bak','data.json','plugins'))
    (target/'.owned499').write_text('isolated host')
    subprocess.run([str(target/exe),'--safe499','4095adc','check'],cwd=target,timeout=140,check=True)
