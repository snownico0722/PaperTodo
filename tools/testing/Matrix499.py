#!/usr/bin/env python3
"""One real WPF, Release comparison of the three pinned PR #499 versions.
Use a local Windows checkout with full history and initialized submodule.
No files in the input checkout are modified. Each clone has its own output.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import platform
import subprocess
from tempfile import TemporaryDirectory

PINS = {
    "A": "232d29f72dbd01c4e11a511dd4970d29820269cb",
    "B": "4095adcd51a51ee139de9de24c40285155468f71",  # corrected PR source, no probe hook
    "C": "912ad9e29324d556898d70e6f98fc610aa829ae1",  # original PR, same 18 groups as A and B
}
CHECKS = Path("tests/PaperTodo.MarkdownEditingChecks")
VENDOR = Path("vendor/wpf-notifyicon")
ENTRY = "        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };"
BENCH = CHECKS / "MarkdownBenchmark.cs"
BLOB = "c9567d67cf856db35aa435454096fa6e5838cc4b"
VENDOR_PIN = "59b35037d4fcb65728eb630b71648d7f5da6e2de"
ORDER = "ACBBCA"
CASES = [(mode, size) for mode in ("off", "basic", "full")
         for size in (1000, 8000, 50000, 100000, 300000, 1000000)]
FIELDS = set("open p50 p95 p99 bytes publications visible lines caret toggle".split())


def one(source: str, old: str, new: str) -> str:
    if source.count(old) != 1:
        raise ValueError("Unexpected source version / duplicate injection: " + old)
    return source.replace(old, new, 1)


def git(root: Path, *args: str) -> str:
    return subprocess.check_output(["git", "-C", str(root), *args], text=True, encoding="utf-8").strip()


def copy_pin(source: Path, root: Path, revision: str) -> None:
    subprocess.run(["git", "clone", "--quiet", "--local", "--no-hardlinks", "--no-checkout",
                    str(source.resolve()), str(root)], check=True)
    git(root, "-c", "advice.detachedHead=false", "checkout", "--quiet", "--detach", revision)
    if git(root, "rev-parse", "HEAD") != revision:
        raise ValueError("Wrong revision: " + revision)


def stage(repo: Path, folder: Path, tag: str) -> str:
    copy_pin(repo, folder, PINS[tag])
    pin = git(folder, "rev-parse", "HEAD:vendor/wpf-notifyicon")
    if pin != VENDOR_PIN:
        raise ValueError("Unexpected vendor revision: " + pin)
    copy_pin(repo / VENDOR, folder / VENDOR, pin)
    # Same benchmark blob on both PR revisions; transplant it, not the PR editor, to main.
    content = (repo / BENCH).read_text(encoding="utf-8-sig")
    if tag == "A":
        if (folder / BENCH).exists():
            raise ValueError("Unexpected benchmark on baseline")
        path = folder / CHECKS / "Program.cs"
        program = path.read_text(encoding="utf-8-sig")
        program = one(program, ENTRY, ENTRY + '\n        if (args is ["--benchmark"]) { RunMarkdownBenchmark(); return 0; }')
        path.write_text(program, encoding="utf-8", newline="\n")
        content = one(content, "new MarkdownSemanticDocument(box.Document, mode != MarkdownRenderModes.Off)",
                      "new MarkdownSemanticDocument(box.Document)")
    elif git(folder, "rev-parse", "HEAD:" + BENCH.as_posix()) != BLOB:
        raise ValueError("PR benchmark mismatch")
    # Save 100 edit durations in their original order after all timers for that
    # group have stopped, before the original Array.Sort. Emit only at the end.
    start = "        const string paragraph = "
    content = one(content, start, "        var raw499 = new System.Collections.Generic.List<double[]>();\n" + start)
    sort = "            Array.Sort(times);"
    content = one(content, sort, "            if (samples == 100) raw499.Add((double[])times.Clone());\n" + sort)
    end = "        finally { window.Close(); }"
    content = one(content, end, end + '\n        foreach (var raw in raw499) Console.WriteLine("MDRAW " + System.Text.Json.JsonSerializer.Serialize(raw));')
    (folder / BENCH).write_text(content, encoding="utf-8", newline="\n")
    if git(folder, "diff", "--name-only", "--", "src"):
        raise ValueError("Production source modified")
    sdk = subprocess.check_output(["dotnet", "--version"], cwd=folder, text=True).strip()
    print("MATRIX499 STAGE", tag, PINS[tag], "vendor", pin, "benchmark", BLOB, "sdk", sdk, flush=True)
    subprocess.run(["dotnet", "build", str(CHECKS), "-c", "Release", "--nologo"],
                   cwd=folder, check=True)
    assets = json.loads((folder / CHECKS / "obj" / "project.assets.json").read_text(encoding="utf-8-sig"))
    packages = sorted((name, info.get("sha512")) for name, info in assets["libraries"].items()
                      if info.get("type") == "package")
    package_hash = hashlib.sha256(json.dumps(packages, separators=(",", ":")).encode("utf-8")).hexdigest()
    print("MATRIX499 DEPS", tag, package_hash, " ".join(name for name, _ in packages), flush=True)
    return sdk + "#" + package_hash


def run(folder: Path, tag: str, index: int) -> list[dict]:
    cmd = ["dotnet", "run", "--no-build", "--project", str(CHECKS), "-c", "Release", "--", "--benchmark"]
    env = dict(os.environ, DOTNET_TieredCompilation="0", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    rows, raw = [], []
    print("MATRIX499 ROUND", index, tag, PINS[tag], "Release DOTNET_TieredCompilation=0", flush=True)
    with subprocess.Popen(cmd, cwd=folder, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          text=True, encoding="utf-8", errors="replace") as proc:
        assert proc.stdout is not None
        for line in proc.stdout:
            if line.startswith("MDRAW "):
                raw.append(json.loads(line[6:]))
            elif line.startswith("MDPERF "):
                print(line.rstrip(), flush=True)
                _, mode, size, *metrics = line.split()
                values = {k: json.loads(v) for k, v in (item.split("=", 1) for item in metrics)}
                if set(values) != FIELDS or not all(math.isfinite(x) and x >= 0 for x in values.values()):
                    raise ValueError("Missing or invalid metric")
                rows.append(dict(tag=tag, revision=PINS[tag], round=index, mode=mode, size=int(size), **values))
            else:
                print(line.rstrip(), flush=True)
        rc = proc.wait()
    if rc or [(x["mode"], x["size"]) for x in rows] != CASES or len(raw) != len(CASES):
        raise RuntimeError(f"Invalid round: {index} {tag} exit={rc} cases={len(rows)} raw={len(raw)}")
    for row, samples in zip(rows, raw):
        if len(samples) != 100 or not all(math.isfinite(x) and x >= 0 for x in samples):
            raise RuntimeError("Missing or invalid sample")
        ordered = sorted(samples)
        for p in (50, 95, 99):
            if abs(ordered[p - 1] - row[f"p{p}"]) > 0.000501:
                raise RuntimeError("Quantile validation failed")
        row["samplesMs"] = samples
        print("MATRIX499", json.dumps(row, ensure_ascii=True, separators=(",", ":")), flush=True)
    return rows


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--repo", type=Path, default=Path.cwd())
    repo = p.parse_args().repo.resolve()
    if os.name != "nt" or not (repo / VENDOR / ".git").exists():
        p.error("Use a Windows checkout with submodules.")
    if git(repo, "rev-parse", "HEAD:" + BENCH.as_posix()) != BLOB:
        raise ValueError("Not the pinned benchmark")
    for pin in PINS.values():
        if git(repo, "rev-parse", "--verify", pin + "^{commit}") != pin:
            p.error("Missing pinned commit: " + pin)
    print("MATRIX499 ENV", platform.platform(), "arch", platform.machine(), "order", ORDER,
          "Release warmup=12 edits=100 per group 800x600 animation=off", flush=True)
    subprocess.run(["dotnet", "--list-runtimes"], cwd=repo, check=True)
    with TemporaryDirectory(prefix="mx499-", ignore_cleanup_errors=True) as tmp:
        base = Path(tmp)
        if base.is_relative_to(repo):
            raise ValueError("Set TEMP outside checkout")
        toolchains = [stage(repo, base / tag, tag) for tag in "ACB"]
        if len(set(toolchains)) != 1:
            raise RuntimeError("SDK or resolved packages differ: " + str(toolchains))
        rows = []
        for index, tag in enumerate(ORDER, 1):
            rows.extend(run(base / tag, tag, index))
        counts = {(tag, mode, size): 0 for tag in PINS for mode, size in CASES}
        for row in rows:
            counts[row["tag"], row["mode"], row["size"]] += 1
        n = sum(len(row["samplesMs"]) for row in rows)
        if len(rows) != 108 or len(counts) != 54 or set(counts.values()) != {2} or n != 10800:
            raise RuntimeError("Matrix incomplete")
        print("MATRIX499 SUMMARY rounds", len(ORDER), "rows", len(rows),
              "unique", len(counts), "samples", n, "invalid 0", flush=True)


if __name__ == "__main__":
    main()
