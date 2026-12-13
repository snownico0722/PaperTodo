#!/usr/bin/env python3
r"""PaperTodo #499: launch isolated real WPF probes. Python 3.10+, Windows x64,
Git, .NET 10 SDK and Desktop Runtime. No repository writes, remote git calls or CI.
NuGet restore during dotnet build uses the machine's configured package sources.
Usage: python Probe499.py --repo C:\path\to\PaperTodo
"""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

PINS = {
    "A": "232d29f72dbd01c4e11a511dd4970d29820269cb",
    "B": "4095adcd51a51ee139de9de24c40285155468f71",  # corrected PR source, no probe hook
    "C": "912ad9e29324d556898d70e6f98fc610aa829ae1",  # original PR, typing cost only
}
CHECKS = Path("tests/PaperTodo.MarkdownEditingChecks")
SNAP = Path("src/MarkdownSemanticSnapshot.cs")
VENDOR = Path("vendor/wpf-notifyicon")
ENTRY = "        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };"
PARSE = "    public static MarkdownSemanticSnapshot Parse(string? markdown)\n    {"
COUNTERS = """    // Only present in the disposable measurement clone, not in shipped sources.
    internal static ICSharpCode.AvalonEdit.Document.TextDocument? Probe499Doc;
    internal static int Probe499Calls, Probe499Whole;

"""
COUNT = """
        if (Probe499Doc is { } current499)
        {
            ++Probe499Calls;
            if (markdown?.Length == current499.TextLength) ++Probe499Whole;
        }"""

PROBE = r'''using System;
using System.Threading;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using PaperTodo;

internal static partial class Program
{
    private static void ProbeReport(object row) => Console.WriteLine("MD499 " + JsonSerializer.Serialize(row));
    private static int Whole => MarkdownSemanticSnapshot.Probe499Whole;
    private static int Calls => MarkdownSemanticSnapshot.Probe499Calls;
    private readonly record struct Point499(double ms, long bytes, int whole, int calls);
    private static Point499 Measure499(Action work)
    {
        int w = Whole, c = Calls;
        long b = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        work();
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return new Point499(ms, GC.GetAllocatedBytesForCurrentThread() - b, Whole - w, Calls - c);
    }
    private static void Stats499(string test, string phase, List<Point499> values)
    {
        var sorted = values.Select(p => p.ms).OrderBy(x => x).ToArray();
        double Rounded(double x) => Math.Round(x, 5);
        double P(double q) => Rounded(sorted[(int)Math.Ceiling(sorted.Length * q) - 1]);
        ProbeReport(new {
            kind = "timing", test, phase, n = values.Count, p50 = P(.50), p95 = P(.95), max = P(1),
            bytes = Math.Round(values.Average(x => (double)x.bytes)),
            whole = values.Sum(x => x.whole), calls = values.Sum(x => x.calls),
            samplesMs = values.Select(x => Rounded(x.ms)).ToArray()
        });
    }
    private sealed class Window499 : IDisposable
    {
        private readonly Window host;
        public readonly MarkdownTextBox box;
        public readonly MarkdownSemanticDocument sem;
        private readonly MarkdownSemanticPresentation presentation;
        public TextView view => box.TextArea.TextView;
        public Window499(string test, string source, bool full, bool animate = false,
                         bool preview = false, bool wrap = true)
        {
            var mode = full ? MarkdownRenderModes.Full : MarkdownRenderModes.Off;
            int w = Whole, c = Calls;
            host = new Window { Width = 800, Height = 600, ShowActivated = false, ShowInTaskbar = false };
            box = new MarkdownTextBox {
                MaxLength = 100000, AcceptsReturn = true, Text = source, WordWrap = wrap
            };
            box.SetMarkdownRenderMode(mode);
            box.SetMarkdownEditAnimationEnabled(animate);
            box.SetPreviewMode(preview);
            MarkdownSemanticSnapshot.Probe499Doc = box.Document;
            sem = new MarkdownSemanticDocument(box.Document/*MODE_ARG*/);
            box.SetSemanticDocument(sem);
            presentation = new MarkdownSemanticPresentation(box, sem);
            host.Content = box;
            host.Show();
            box.Document.UndoStack.ClearAll();
            box.CaretOffset = 0;
            Layout();
            Require(view.VisualLines.Count > 0 && box.IsLoaded, "Probe needs a loaded WPF view");
            Equal(source, box.Text, "source at mount");
            ProbeReport(new { kind = "open", test, size = box.Document.TextLength, full, animate, preview,
                wrap, visible = view.VisualLines.Count, whole = Whole - w, calls = Calls - c });
        }
        public void Layout()
        {
            Pump();
            host.UpdateLayout();
            view.EnsureVisualLines();
        }
        public void Settle(bool animate)
        {
            Layout();
            if (animate) {
                var watch = Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < 450) { Thread.Sleep(12); Layout(); }
            }
            Layout();
        }
        public void Dispose()
        {
            presentation.Dispose();
            box.SetSemanticDocument(null);
            sem.Dispose();
            host.Close();
            Pump();
            MarkdownSemanticSnapshot.Probe499Doc = null;
        }
    }
    private static string Corpus499(string start, int length = 98000)
    {
        const string part = "普通笔记段落，包含中英文和标记。\n\n## Heading\n\n有 **粗体**、*斜体*、[链接](https://example.org) 和 \u0060code\u0060。\n\n";
        return (start + string.Concat(Enumerable.Repeat(part, length / part.Length + 1)))[..length];
    }
    private static void Enter499(string name, string prefix, string after, bool list, bool prime, bool stream, int count)
    {
        string test = name + (prime ? "-forced-prime" : stream ? "-continuous" : "-after-edit");
        string source = Corpus499(prefix + after);
        using var w = new Window499(test, source, false);
        var box = w.box;
        var typing = new List<Point499>();
        var prefill = new List<Point499>();
        var enter = new List<Point499>();
        box.CaretOffset = prefix.Length;
        w.Layout();
        for (int i = -3; i < count; ++i)
        {
            int oldPos = box.CaretOffset;
            var a = Measure499(() => { box.TextArea.PerformTextInput("z"); w.Layout(); });
            Equal(oldPos + 1, box.CaretOffset, test + " input");
            if (prime) {
                var b = Measure499(() => {
                    Require(w.sem.TryGetCurrent(out var snapshot) && snapshot.LineCount > 0, "prime");
                });
                if (i >= 0) prefill.Add(b);
            }
            bool handled = false;
            var ex = Measure499(() => { handled = box.TryHandleSemanticEnter(); w.Layout(); });
            Require(handled, test + " Enter not handled; release modifiers");
            var row = box.Document.GetLineByOffset(box.CaretOffset);
            Equal(list ? "- " : "", box.Document.GetText(row), test + " continuation");
            Require(box.Document.TextLength <= 100000, "document exceeded product limit");
            if (i >= 0) { typing.Add(a); enter.Add(ex); }
            if (!stream) {
                box.Document.Remove(prefix.Length, box.Document.TextLength - source.Length);
                box.CaretOffset = prefix.Length;
                w.Layout();
            }
        }
        if (!stream) Equal(source, box.Text, "round trip: " + test);
        Stats499(test, "type+layout", typing);
        if (prime) Stats499(test, "explicit-cache-prime", prefill);
        Stats499(test, "enter+layout", enter);
    }
    private static Point HoverPoint499(Window499 w)
    {
        var segment = new TextSegment { StartOffset = 5, Length = 1 };
        var rect = BackgroundGeometryBuilder.GetRectsForSegment(w.view, segment, true).First();
        var p = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        Require(w.box.TryGetCharacterIndexFromPoint(w.view.TranslatePoint(p, w.box), out int pos)
                && pos >= 4 && pos <= 7, "Cursor missed intended character, offset: " + pos);
        return p;
    }
    private static void Hover499(string test, string line, bool expected, bool longLine, int count)
    {
        string source = longLine ? line.PadRight(100000, 'x') : Corpus499(line + "\n\nX\n\n");
        using var w = new Window499(test, source, false, preview: true, wrap: !longLine);
        var box = w.box;
        var changed = new List<Point499>();
        var cold = new List<Point499>();
        var hot = new List<Point499>();
        int offset = line.Length + 2;
        for (int i = -3; i < count; ++i)
        {
            if (!longLine) {
                var a = Measure499(() => {
                    box.Document.Replace(offset, 1, (i & 1) == 0 ? "f" : "g");
                    w.Layout();
                });
                if (i >= 0) changed.Add(a);
            }
            var point = HoverPoint499(w);
            bool hit = false;
            Point499 Query() => Measure499(() => {
                hit = box.TryGetOpenableLinkFromTextViewPointFast(point, out _);
            });
            if (longLine && i == -3) {
                var first = Query();
                Equal(expected, hit, test + " first cold hit");
                ProbeReport(new { kind = "cold-long", test, first.ms, first.bytes, first.whole, first.calls });
            }
            if (!longLine) {
                var c = Query();
                Equal(expected, hit, test + " after edit");
                if (i >= 0) cold.Add(c);
            }
            var d = Query();
            Equal(expected, hit, test + " repeated");
            if (i >= 0) hot.Add(d);
        }
        if (!longLine) {
            Stats499(test, "edit+layout", changed);
            Stats499(test, "first-hover-after-edit", cold);
        }
        Stats499(test, "repeat-hover", hot);
    }
    private static string Signature499(Window499 w, int row)
    {
        // Only inspect the already visible row. Do not force a layout while reading it.
        var v = w.view.VisualLines.Single(x => x.FirstDocumentLine.LineNumber == row);
        return JsonSerializer.Serialize(new {
            widths = v.TextLines.Select(t => Math.Round(t.WidthIncludingTrailingWhitespace, 3)).ToArray(),
            elements = v.Elements.Select(e => new {
                type = e.GetType().Name, offset = e.RelativeTextOffset, length = e.DocumentLength,
                visual = e.VisualLength, alpha = (e.TextRunProperties.ForegroundBrush as SolidColorBrush)?.Color.A,
                weight = e.TextRunProperties.Typeface?.Weight.ToOpenTypeWeight()
            }).ToArray()
        });
    }
    private static void Redraw499(bool undo, bool animate, bool pauseBeforeMove = false)
    {
        string test = (undo ? (pauseBeforeMove ? "undo-after-layout" : "undo-outside") : "multiline") + (animate ? "-animation" : "-no-animation");
        string source = Corpus499(undo ? "0123456789" + new string('a', 540) + "\n\n**foo**\n\n"
                                       : "X**foo\nbar**\n\n", 12000);
        int row = undo ? 3 : 2;
        using var w = new Window499(test, source, true, animate);
        var box = w.box;
        box.CaretOffset = 0;
        w.Settle(animate);
        int initialCaret = box.CaretOffset;
        string initial = Signature499(w, row);
        string before = initial;
        if (undo) {
            box.Document.Remove(0, 10);
            if (pauseBeforeMove) w.Layout();
            box.CaretOffset = 544;
            w.Settle(animate);
            Equal(544, box.CaretOffset, "before undo");
            Equal("foo", box.Document.GetText(544, 3), "target at offset 544");
            before = Signature499(w, row);
            Require(box.CanUndo, "expected undo entry");
            box.Undo();
        } else {
            box.Document.Remove(0, 1);
        }
        w.Settle(animate);
        int finalCaret = box.CaretOffset;
        string normal = Signature499(w, row);
        Equal(undo ? source : source[1..], box.Text, "after source edit");
        string Force()
        {
            w.view.Redraw(DispatcherPriority.Render);
            w.Settle(animate);
            Equal(finalCaret, box.CaretOffset, "full redraw changed caret");
            return Signature499(w, row);
        }
        string forced = Force(), verify = Force();
        string result = forced != verify ? "UNSTABLE" :
                        normal != forced ? "MISMATCH" :
                        before == forced ? "NO_VISIBLE_TRANSITION" : "MATCH";
        ProbeReport(new { kind = "layout", test, row, initialCaret, finalCaret, result,
            initial, before, normal, forced, verify });
    }
    private static void Typing499(int size, int count)
    {
        var test = "full-input-" + size;
        var source = Corpus499("普通输入场景用于每次从相同位置插入删除。\n\n", size);
        using var w = new Window499(test, source, true);
        var box = w.box;
        var points = new List<Point499>();
        const int position = 7;
        box.CaretOffset = position;
        w.Layout();
        for (int i = -6; i < count; i++)
        {
            var a = Measure499(() => { box.TextArea.PerformTextInput("测"); w.Layout(); });
            Equal(position + 1, box.CaretOffset, "typing advances caret");
            var b = Measure499(() => { box.Document.Remove(position, 1); w.Layout(); });
            Equal(position, box.CaretOffset, "removal restores caret");
            if (i >= 0) { points.Add(a); points.Add(b); }
        }
        Equal(source, box.Text, "typing round trip");
        Stats499(test, "alternating-edits+layout", points);
    }
    private static int RunProbe499(string[] args)
    {
        int n = int.Parse(args[1]);
        int errors = 0;
        void Check499(string name, Action work)
        {
            try { work(); }
            catch (Exception ex) {
                errors++;
                ProbeReport(new { kind = "error", test = name, error = ex.ToString() });
            }
        }
        Check499("input8k", () => Typing499(8000, n));
        Check499("input98k", () => Typing499(98000, n));
        if (args.Contains("--input-only")) {
            ProbeReport(new { kind = "done", errors });
            return errors == 0 ? 0 : 2;
        }
        if (!args.Contains("--off-only")) {
            foreach (var animate in new[] { false, true }) {
                if (animate && args.Contains("--skip-animation")) continue;
                Check499("multiline", () => Redraw499(false, animate));
                Check499("undo-outside", () => Redraw499(true, animate));
                if (!animate) Check499("undo-after-layout", () => Redraw499(true, false, true));
            }
        }
        if (!args.Contains("--full-only")) {
            Check499("plain", () => Enter499("plain", "普通行", "\n\n", false, false, false, n));
            Check499("list", () => Enter499("list", "- item", "\n\n", true, false, false, n));
            Check499("number", () => Enter499("number", "2026年笔记", "\n\n", false, false, false, n));
            Check499("fence", () => Enter499("fence", "~~~\n- item", "\n~~~\n\n", false, false, false, n));
            Check499("list-prime", () => Enter499("list", "- item", "\n\n", true, true, false, n));
            Check499("list-stream", () => Enter499("list", "- item", "\n\n", true, false, true, n));
            Check499("url", () => Hover499("url", "https://example.com/test", true, false, n));
            Check499("http-word", () => Hover499("http-word", "普通 HTTP 文字", false, false, n));
            Check499("mixed-http", () => Hover499("mixed-http", "hTtP://example.com/test", true, false, n));
            Check499("inline-code", () => Hover499("inline-code", "\u0060https://example.com/test\u0060", false, false, n));
            Check499("explicit", () => Hover499("explicit", "[example](https://example.com)", false, false, n));
            Check499("negative", () => Hover499("negative", "普通英文 unrelated", false, false, n));
            if (!args.Contains("--skip-long"))
                Check499("long", () => Hover499("long-no-http", "plain-no-url ", false, true, n));
        }
        ProbeReport(new { kind = "done", errors });
        return errors == 0 ? 0 : 2;
    }
}
'''


def one(source: str, old: str, new: str) -> str:
    if source.count(old) != 1:
        raise ValueError("Unexpected source version / duplicate injection: " + old)
    return source.replace(old, new, 1)


def inject(root: Path, tag: str) -> None:
    folder = root / CHECKS
    path, main = root / SNAP, folder / "Program.cs"
    parser, entry = path.read_text(encoding="utf-8-sig"), main.read_text(encoding="utf-8-sig")
    parser = one(parser, PARSE, COUNTERS + PARSE + COUNT)
    entry = one(entry, ENTRY, ENTRY + '\n        if (args.Length >= 2 && args[0] == "--probe499") return RunProbe499(args);')
    mode = "" if tag == "A" else ", mode != MarkdownRenderModes.Off"
    payload = one(PROBE, "/*MODE_ARG*/", mode)
    with (folder / "Probe499.cs").open("x", encoding="utf-8", newline="\n") as fp:
        fp.write(payload)
    path.write_text(parser, encoding="utf-8", newline="\n")
    main.write_text(entry, encoding="utf-8", newline="\n")


def git(root: Path, *args: str) -> str:
    return subprocess.check_output(["git", "-C", str(root), *args], text=True, encoding="utf-8").strip()


def copy_pin(source: Path, root: Path, revision: str) -> None:
    subprocess.run(["git", "clone", "--quiet", "--local", "--no-hardlinks", "--no-checkout",
                    str(source.resolve()), str(root)], check=True)
    git(root, "-c", "advice.detachedHead=false", "checkout", "--quiet", "--detach", revision)
    if git(root, "rev-parse", "HEAD") != revision:
        raise ValueError("Wrong revision: " + revision)


def stage(source: Path, folder: Path, tag: str) -> None:
    copy_pin(source, folder, PINS[tag])
    vpin = git(folder, "rev-parse", "HEAD:vendor/wpf-notifyicon")
    copy_pin(source / VENDOR, folder / VENDOR, vpin)
    inject(folder, tag)
    print("MD499 STAGE", tag, PINS[tag], "vendor", vpin, flush=True)


def run(folder: Path, tag: str, index: int, args: argparse.Namespace) -> tuple[int, int]:
    extra = [s for s in ("--skip-long", "--skip-animation", "--off-only", "--full-only")
             if getattr(args, s[2:].replace("-", "_"))]
    if tag == "C":
        extra.append("--input-only")
    cmd = ["dotnet", "run", "--no-build", "--project", str(CHECKS), "-c", "Release",
           "--", "--probe499", str(args.samples), *extra]
    env = dict(os.environ, DOTNET_TieredCompilation="0", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    mismatch, bad, completed, layout, timing = 0, 0, 0, 0, 0
    with subprocess.Popen(cmd, cwd=folder, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                          text=True, encoding="utf-8", errors="replace") as proc:
        assert proc.stdout is not None
        for line in proc.stdout:
            if not line.startswith("MD499 "):
                print(line.rstrip(), flush=True)
                continue
            data = json.loads(line[6:])
            data.update(tag=tag, round=index, revision=PINS[tag])
            print("MD499", json.dumps(data, ensure_ascii=True, separators=(",", ":")), flush=True)
            if data["kind"] == "layout":
                layout += 1
                mismatch += int(data["result"] == "MISMATCH")
                bad += int(data["result"] not in ("MATCH", "MISMATCH"))
            if data["kind"] == "timing":
                timing += 1
                if tag == "B" and data["test"] in ("http-word", "negative", "long-no-http") and "hover" in data["phase"]:
                    bad += int(data["calls"] != 0)
                if tag == "B" and data["phase"] == "repeat-hover":
                    bad += int(data["calls"] != 0)
            if tag == "B" and data["kind"] == "cold-long":
                bad += int(data["calls"] != 0)
            if data["kind"] == "done":
                completed += 1
                bad += data["errors"]
        rc = proc.wait()
    expected_layout = 0 if tag == "C" or args.off_only else (3 if args.skip_animation else 5)
    expected_timing = 2 if tag == "C" or args.full_only else (33 if args.skip_long else 34)
    if rc or completed != 1 or timing != expected_timing or layout != expected_layout:
        print("MD499 INCOMPLETE", tag, index, "exit", rc, "layout", layout, "timing", timing, flush=True)
        bad += 1
    return mismatch, bad


def main() -> int:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--repo", type=Path, default=Path.cwd())
    p.add_argument("--samples", type=int, default=40)
    p.add_argument("--ab", action="store_true", help="one AB sweep rather than ABBA")
    p.add_argument("--skip-long", action="store_true")
    p.add_argument("--skip-animation", action="store_true")
    mode = p.add_mutually_exclusive_group()
    mode.add_argument("--off-only", action="store_true")
    mode.add_argument("--full-only", action="store_true")
    args = p.parse_args()
    if os.name != "nt":
        p.error("A real Windows desktop with WPF is required. No measurements were run.")
    if not 10 <= args.samples <= 200:
        p.error("use 10 to 200 samples per round")
    for tool in ["git", "dotnet"]:
        if not shutil.which(tool):
            p.error("Missing prerequisite: " + tool)
    repo = args.repo.resolve()
    if not (repo / VENDOR / ".git").exists():
        p.error("Pass a full local checkout with vendor/wpf-notifyicon already initialized.")
    for pin in PINS.values():
        if git(repo, "rev-parse", "--verify", pin + "^{commit}") != pin:
            p.error("Missing pinned commit: " + pin)
    print("MD499 ENV", platform.platform(), "SDK", subprocess.check_output(
        ["dotnet", "--version"], text=True).strip(), "samples", args.samples, flush=True)
    with TemporaryDirectory(prefix="md499-", ignore_cleanup_errors=True) as tmp:
        base = Path(tmp)
        if base.is_relative_to(repo):
            raise ValueError("Set TEMP to a location outside the checkout.")
        for tag in "ABC":
            stage(repo, base / tag, tag)
            subprocess.run(["dotnet", "build", str(CHECKS), "-c", "Release", "--nologo"],
                           cwd=base / tag, check=True)
        mismatch, bad = 0, 0
        # Layout and Off: ABBA. Full typing also includes the pre-fix commit (CBBC).
        for i, tag in enumerate("ACB" if args.ab else "ACBBCA", start=1):
            m, b = run(base / tag, tag, i, args)
            mismatch += m
            bad += b
        print("MD499 SUMMARY", "layout_mismatches", mismatch, "errors_or_inconclusive", bad)
        return 2 if bad else 1 if mismatch else 0


if __name__ == "__main__":
    raise SystemExit(main())

