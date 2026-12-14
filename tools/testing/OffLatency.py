"""Experiment-only. Run the existing Release checks build in a new isolated test folder."""
from pathlib import Path
import shutil,subprocess,tempfile

root=Path(__file__).resolve().parents[2]
exe='PaperTodo.MarkdownEditingChecks.exe'
build=next((root/'tests/PaperTodo.MarkdownEditingChecks/bin/Release').rglob(exe)).parent
with tempfile.TemporaryDirectory(prefix='off499_') as d:
    target=Path(d)/'host'
    shutil.copytree(build,target,ignore=shutil.ignore_patterns('*.json.bak','data.json','plugins'))
    (target/'.owned499').write_text('isolated')
    subprocess.run([str(target/exe),'--off-latency'],cwd=target,timeout=320,check=True)
