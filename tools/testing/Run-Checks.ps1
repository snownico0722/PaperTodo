#Requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateSet('regression', 'plugins', 'persistence', 'diagnostics', 'visual', 'all')]
    [string] $Group = 'regression',
    [ValidateNotNullOrEmpty()]
    [string[]] $Project = @(),
    [switch] $List
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent

# This is the shared local/CI inventory. Keep configuration differences explicit;
# Debug collector checks and Release no-op checks protect different behavior.
$checks = @(
    @{ Group = 'regression'; Project = 'WindowStackChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'regression'; Project = 'MarkdownSemanticChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'regression'; Project = 'MarkdownEditingChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'regression'; Project = 'TodoNavigationChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'regression'; Project = 'EdgeTitleChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'regression'; Project = 'EdgePreviewChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'regression'; Project = 'ThreadingChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'regression'; Project = 'LifecycleChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'regression'; Project = 'WindowCloseActivationChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'plugins'; Project = 'ProtocolPolicyChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'plugins'; Project = 'PluginApiChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'plugins'; Project = 'SettingsApiChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'plugins'; Project = 'CodexCliBridgeChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'persistence'; Project = 'PersistenceChecks'; Configuration = 'Release'; Runtime = 'win-x64' }
    @{ Group = 'persistence'; Project = 'DataReloadChecks'; Configuration = 'Release'; Runtime = 'win-x64' }
    @{ Group = 'diagnostics'; Project = 'EdgeDiagnosticJournalChecks'; Configuration = 'Debug'; Runtime = '' }
    @{ Group = 'diagnostics'; Project = 'EdgeDiagnosticJournalChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'diagnostics'; Project = 'EdgeLatencyObservationChecks'; Configuration = 'Debug'; Runtime = '' }
    @{ Group = 'diagnostics'; Project = 'EdgeTitleChecks'; Configuration = 'Debug'; Runtime = '' }
    @{ Group = 'visual'; Project = 'MicaChecks'; Configuration = 'Release'; Runtime = '' }
    @{ Group = 'plugins'; Project = 'plugin-samples'; Configuration = ''; Runtime = '' }
)
$selected = @($checks | Where-Object { $Group -eq 'all' -or $_.Group -eq $Group })
if ($Project.Count) {
    $unknown = @($Project | Where-Object { $_ -notin $selected.Project })
    if ($unknown.Count) { throw "Projects not in group '${Group}': $($unknown -join ', '). Use -Group all -List to inspect the inventory." }
    $selected = @($selected | Where-Object { $_.Project -in $Project })
}
if (-not $selected.Count) { throw 'No checks selected.' }
if ($List) {
    $selected | ForEach-Object { [pscustomobject] $_ } | Format-Table Group, Project, Configuration, Runtime
    return
}
if (-not $IsWindows) { throw 'These checks require Windows. Use -List to inspect the groups without running them.' }
$null = Get-Command dotnet -ErrorAction Stop
if ($selected.Group -contains 'plugins') { $null = Get-Command node -ErrorAction Stop }

$results = [System.Collections.Generic.List[object]]::new()
Push-Location $repository
try {
    foreach ($check in $selected) {
        $name = if ($check.Configuration) { "PaperTodo.$($check.Project) [$($check.Configuration)]" } else { $check.Project }
        $clock = [Diagnostics.Stopwatch]::StartNew()
        $passed = $false
        Write-Host "`n=== $name ==="
        try {
            if ($check.Project -eq 'plugin-samples') {
                & ./tests/plugin-samples/Check-Samples.ps1
            }
            else {
                $projectPath = "tests/PaperTodo.$($check.Project)/PaperTodo.$($check.Project).csproj"
                $arguments = @('run', '--project', $projectPath, '-c', $check.Configuration)
                if ($check.Runtime) { $arguments += @('-r', $check.Runtime) }
                & dotnet @arguments
                if ($LASTEXITCODE -ne 0) { throw "dotnet exited with code $LASTEXITCODE" }
            }
            $passed = $true
        }
        catch { Write-Host "FAIL ${name}: $($_.Exception.Message)" }
        finally {
            $clock.Stop()
            $results.Add([pscustomobject]@{ Check = $name; Passed = $passed; Seconds = [Math]::Round($clock.Elapsed.TotalSeconds, 2) })
        }
    }
}
finally { Pop-Location }

$results | Format-Table -AutoSize | Out-Host
$failed = @($results | Where-Object { -not $_.Passed }).Count
if ($failed) { throw "$failed check group(s) failed. See the original errors above." }
Write-Host "All $($results.Count) selected check groups passed."

# One-off PR measurement on the same Windows runner. Removed after collecting the comparison.
if ($Group -eq 'regression' -and $env:GITHUB_REF_NAME -eq 'perf/markdown-render-lifecycle') {
    $baseline = Join-Path $env:RUNNER_TEMP 'markdown-baseline'
    git worktree add --detach $baseline eb1e37a4602789224592179e762b0f409b898f0a
    if ($LASTEXITCODE) { throw 'Baseline checkout failed' }
    # The tray build reads its own git version history. Use the runner's pinned clone.
    $vendor = Join-Path $baseline 'vendor/wpf-notifyicon'
    git clone --local --no-checkout (Resolve-Path 'vendor/wpf-notifyicon').Path $vendor
    if ($LASTEXITCODE) { throw 'Tray clone failed' }
    git -C $vendor checkout --detach (git -C vendor/wpf-notifyicon rev-parse HEAD)
    if ($LASTEXITCODE) { throw 'Tray checkout failed' }
    $project = 'tests/PaperTodo.MarkdownEditingChecks'
    # Identical window harness on the parent, adapting only its original constructor.
    $file = Join-Path $project 'MarkdownBenchmark.cs'
    (Get-Content $file -Raw).Replace('box.Document, mode != MarkdownRenderModes.Off', 'box.Document') |
        Set-Content (Join-Path $baseline $file) -NoNewline
    dotnet build (Join-Path $baseline $project) -c Release
    if ($LASTEXITCODE) { throw 'Baseline build failed' }
    $env:DOTNET_TieredCompilation = '0'
    foreach ($path in @($baseline, $repository, $repository, $baseline)) {
        Write-Host "MDPERF root=$path"
        dotnet run --no-build --project (Join-Path $path $project) -c Release -- --benchmark
        if ($LASTEXITCODE) { throw 'Markdown benchmark failed' }
    }
}
