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

# Temporary same-runner comparison for PR 499. Do not change normal CI steps.
if ($Group -eq 'regression' -and ($results | Where-Object { $_.Passed -and $_.Check -like 'PaperTodo.MarkdownEditingChecks *' }) -and $env:GITHUB_REF_NAME -eq 'perf/markdown-render-lifecycle') {
    $project = 'tests/PaperTodo.MarkdownEditingChecks'
    function New-MeasurementTree([string]$label, [string]$ref) {
        $path = Join-Path $env:RUNNER_TEMP "md-$label"
        git worktree add --quiet --detach $path $ref | Out-Host
        if ($LASTEXITCODE) { throw "checkout $ref" }
        $vendor = Join-Path $path 'vendor/wpf-notifyicon'
        git clone --local --quiet --no-checkout (Resolve-Path 'vendor/wpf-notifyicon').Path $vendor | Out-Host
        if ($LASTEXITCODE) { throw 'tray clone' }
        git -C $vendor checkout --quiet --detach (git -C vendor/wpf-notifyicon rev-parse HEAD) | Out-Host
        if ($LASTEXITCODE) { throw 'tray checkout' }
        return $path
    }
    function Build-Measurement([string]$path) {
        dotnet build (Join-Path $path $project) -c Release -v:q | Out-Host
        if ($LASTEXITCODE) { throw "build $path" }
    }
    function Invoke-Measurement([string]$path, [string]$arg) {
        Write-Host "MDROOT $path $arg"
        dotnet run --no-build --project (Join-Path $path $project) -c Release -- $arg
        if ($LASTEXITCODE) { throw "benchmark $path" }
    }
    $env:DOTNET_TieredCompilation = '0'
    # Each of the fixtures trigger disjoint fast paths. In a disposable copy only, let each
    # fall through to the same full-snapshot path while keeping both prefilters.
    $control = New-MeasurementTree 'control' 'HEAD'
    $hover = Join-Path $control 'src/MarkdownTextBox.LinkHover.cs'
    $listSource = Join-Path $control 'src/MarkdownTextBox.SemanticEditing.cs'
    (Get-Content $hover -Raw).Replace('snapshot = IsolatedOpeningUrl(line);', 'snapshot = null;') | Set-Content $hover -NoNewline
    (Get-Content $listSource -Raw).Replace('PlainDashItem(text) && IsIsolatedDashTail(Document.Text)', 'PlainDashItem(text) && false') | Set-Content $listSource -NoNewline
    Build-Measurement $control
    foreach ($path in @($control,$repository,$repository,$control)) {
        Invoke-Measurement $path '--benchmark-demand'
    }
    $base = New-MeasurementTree 'main' 'c9d3469875854192388d66c2d4f9cda73640ea5a'
    $file = "$project/MarkdownBenchmark.cs"
    (Get-Content $file -Raw).Replace('box.Document, mode != MarkdownRenderModes.Off', 'box.Document') |
        Set-Content (Join-Path $base $file) -NoNewline
    $program = Join-Path $base "$project/Program.cs"
    (Get-Content $program -Raw).Replace('var failures = 0;', 'if (args is ["--benchmark-notes"]) { RunMarkdownBenchmark(false); return 0; } var failures = 0;') |
        Set-Content $program -NoNewline
    Build-Measurement $base
    $tierOne = New-MeasurementTree 'tier1' '21831f1b297ca884d0547df6896fcd19e1f66c6d'
    Build-Measurement $tierOne
    foreach ($path in @($base, $tierOne, $repository, $repository, $tierOne, $base)) {
        Invoke-Measurement $path '--benchmark-notes'
    }
    $prior = New-MeasurementTree 'previous' 'e80c708c027a8000ea620e1d77b9b45367f33a56'
    Copy-Item "$project/MarkdownDemandBenchmark.cs" (Join-Path $prior $project)
    $program = Join-Path $prior "$project/Program.cs"
    (Get-Content $program -Raw).Replace('var failures = 0;', 'if (args is ["--benchmark-demand"]) { RunOffDemandBenchmark(); return 0; } var failures = 0;') |
        Set-Content $program -NoNewline
    Build-Measurement $prior
    Invoke-Measurement $prior '--benchmark-demand'
}

if ($failed) { throw "$failed check group(s) failed. See the original errors above." }
Write-Host "All $($results.Count) selected check groups passed."
