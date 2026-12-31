# Runs all tests in groups, each in a process of its own, several at the same time; what measures time runs alone after them.
#   powershell -ExecutionPolicy Bypass -File tools\test.ps1 [-Configuration Release] [-AllowSkipped]
# Ends with 1 when a test fails, a group does not finish, or not every test of the project was in exactly one group.
# Ends with 2 when all that ran passed but some were skipped, for example without test data; with -AllowSkipped that is 0.
param([string]$Configuration = 'Debug', [int]$Minutes = 15, [switch]$AllowSkipped)
$ErrorActionPreference = 'Stop'

# The classes and tests that take long; what is in one group is left out in those below. Everything else, also new, is in the last one.
$groups = [ordered]@{
    ray7   = 'RayMmdShaderTests.AllRayMmd_SevenConfigs'
    ray    = 'RayMmdShaderTests', 'SwayTests', 'PhysicsTests', 'PhysicsMemoryTests', 'PhysicsEngineTests'
    host   = 'ShaderHostTests'
    rules  = 'RuleTests'
    scene2 = 'Scene1Tests', 'Scene2Tests'
    scene3 = 'Scene3Tests', 'CheckSceneTests'
    viewer = 'ViewerTests', 'ShowCommandTests', 'AppTests'
    sample = 'SampleTests'
    effect = 'FxTests', 'RenderCommandTests', 'OverlayTests'
    work   = 'WorkRecordingTests', 'WorkProjectTests'
    sound  = 'WorkSoundTests'
    trip   = 'RoundTripTests', 'RoundTripFileTests'
    use    = 'LongUseTests' # It measures the memory of its own process.
    cost   = 'EditCostTests', 'LiveEditCostTests', 'TimelineCostTests', 'EffectFormCostTests', 'MotionTests.WholeProject_AllocatesNothing_AndIsFast'
    time   = 'PmmTests', 'VmdTests', 'FormatTests', 'MoreFormatTests', 'AssetLocatorTests', 'LargeFileTests'
    film   = 'FilmRecordingTests', 'FilmExportTests', 'WholeFilmTests', 'FilmMemoryTests', 'FilmPlanTests', 'ExportCommandTests', 'ExportFormTests', 'ExportWindowTests', 'VideoCodecTests', 'Mp4Tests', 'BackdropTests', 'BackdropFilmTests', 'BakeFormTests', 'BakeWindowTests'
    package = 'PackageTests' # It makes the folder for people without .NET twice.
    play   = 'PlaybackTests', 'ProjectPlayTests', 'PlayerFormTests', 'PlayMeasureTests', 'BackdropWindowTests'
    drag   = 'MainFormTests.Drag', 'MainFormTests.Restor', 'SettingsTests', 'ObjectWindowTests', 'RoundTripWindowTests'
    window = 'MainFormTests', 'ShortcutTests', 'TextsTests', 'PickingTests', 'MmdDragTests', 'EffectFormTests'
    panels = 'PanelTests', 'CurveTests', 'SceneEditTests'
    model  = 'ModelPatchTests', 'ModelDraftTests', 'ModelDraftWindowTests'
    front  = 'BodyMarkTests', 'GivingUpTests', 'PictureWindowTests', 'FileWindowTests', 'FaceWindowTests' # About half of what the last one had.
}

# A whole film in real time against 50 ms, edits against 5 ms, and damaged files that must end within a second: all the groups side by side are not what a user has.
$alone = 'sound', 'cost', 'time'

# The driver of the graphics card gives a device to ten programs at once and refuses the next (0x887A0005); then the slower card would be tested without a word. Some tests start a program of their own.
$most = 8
# The main window with its 280 parts, again and again. Eight threads at once open no more windows in a second than one does (measured), as if Windows did such work one after the other. So these are about
# as long as each other and all begin at once, and beside them there is room for what does not wait for that.
$windows = 'panels', 'window', 'play', 'drag', 'front', 'use'
# Then what takes longest begins first.
$first = $windows + 'others', 'package', 'film', 'viewer', 'ray', 'trip'

# Whoever does that work holds up all the others, so it is to be done by the fast cores of a processor that has two kinds. 0 when they are all the same.
Add-Type @'
using System;
using System.Runtime.InteropServices;

public static class Cores
{
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemCpuSetInformation(IntPtr sets, int size, out int needed, IntPtr process, int flags);

    public static long Fast()
    {
        int size;
        GetSystemCpuSetInformation(IntPtr.Zero, 0, out size, IntPtr.Zero, 0);
        var sets = Marshal.AllocHGlobal(size);
        try
        {
            if (!GetSystemCpuSetInformation(sets, size, out size, IntPtr.Zero, 0)) return 0;
            long fast = 0, all = 0;
            var best = 0;
            for (var at = 0; at < size; at += Marshal.ReadInt32(sets, at))
            {
                // SYSTEM_CPU_SET_INFORMATION: the group, the number in it, and how fast it is beside the others.
                int group = Marshal.ReadInt16(sets, at + 12), number = Marshal.ReadByte(sets, at + 14), speed = Marshal.ReadByte(sets, at + 18);
                if (group != 0) return 0;
                all |= 1L << number;
                if (speed > best) { best = speed; fast = 0; }
                if (speed == best) fast |= 1L << number;
            }

            return fast == all ? 0 : fast;
        }
        finally
        {
            Marshal.FreeHGlobal(sets);
        }
    }
}
'@
$fast = [Cores]::Fast()

$root = Split-Path $PSScriptRoot
$results = Join-Path $root 'tests\FacetStage.Tests\bin\results'
$watch = [Diagnostics.Stopwatch]::StartNew()
dotnet build (Join-Path $root 'FacetStage.slnx') -c $Configuration -v quiet -nologo
if ($LASTEXITCODE -ne 0) { exit 1 }
$tests = Join-Path $root "tests\FacetStage.Tests\bin\$Configuration\net10.0-windows\FacetStage.Tests.dll"
$expected = @(dotnet vstest $tests --ListTests | Where-Object { $_ -match '^    \S' }).Count
if (Test-Path $results) { Remove-Item $results -Recurse -Force }
New-Item $results -ItemType Directory | Out-Null

$filters = [ordered]@{}
$others = ''
foreach ($name in $groups.Keys) {
    $filters[$name] = '(' + (($groups[$name] | ForEach-Object { "FullyQualifiedName~.$_" }) -join '|') + ')' + $others
    $others += -join ($groups[$name] | ForEach-Object { "&FullyQualifiedName!~.$_" })
}

$filters['others'] = $others.Substring(1)
$waiting = @()
function Start-Group($name) {
    $process = Start-Process dotnet -PassThru -NoNewWindow -RedirectStandardOutput "$results\$name.txt" -RedirectStandardError "$results\$name.err.txt" -ArgumentList @(
        'vstest', "`"$tests`"", "`"--TestCaseFilter:$($filters[$name])`"", "`"--logger:trx;LogFileName=$name.trx`"", "`"--ResultsDirectory:$results`"")
    if ($fast -and $name -in $windows) { $process.ProcessorAffinity = [IntPtr]$fast } # Also for what it starts itself.
    [pscustomobject]@{ Name = $name; Process = $process; Handle = $process.Handle } # The handle keeps the exit code.
}

$together = @($first) + @($filters.Keys | Where-Object { $_ -notin $alone -and $_ -notin $first })
$total = 0
$passed = 0
$broken = 0
$failed = $false
$end = [DateTime]::Now.AddMinutes($Minutes) # For all that do not run alone; each one that does has as long again.
$running = @()
while ($running.Count -lt $together.Count -and [DateTime]::Now -lt $end) {
    if (@($running | Where-Object { -not $_.Process.HasExited }).Count -lt $most) { $running += Start-Group $together[$running.Count] } else { Start-Sleep -Milliseconds 200 }
}

foreach ($name in $together + $alone) {
    $group = $running | Where-Object Name -eq $name
    if ($name -notin $alone -and -not $group) {
        Write-Output "${name}: was not started in time"
        $failed = $true
        continue
    }

    # Every other one has ended by the time this is reached.
    if ($name -in $alone) { $end = [DateTime]::Now.AddMinutes($Minutes) }
    if ($name -in $alone) { $group = Start-Group $name }
    $left = [Math]::Max(0, [int]($end - [DateTime]::Now).TotalMilliseconds)
    $isDone = $group.Process.WaitForExit($left)
    if (-not $isDone) { taskkill /T /F /PID $group.Process.Id | Out-Null }
    $file = "$results\$($group.Name).trx"
    if (-not $isDone -or -not (Test-Path $file)) {
        Write-Output "$($group.Name): did not finish"
        Get-Content "$results\$($group.Name).txt" -Encoding UTF8 -Tail 20
        $failed = $true
        continue
    }

    $run = ([xml](Get-Content $file -Raw -Encoding UTF8)).TestRun
    $counters = $run.ResultSummary.Counters
    $time = [DateTime]$run.Times.finish - [DateTime]$run.Times.start
    $total += [int]$counters.total
    $passed += [int]$counters.passed
    $skipped = [int]$counters.total - [int]$counters.executed
    $broken += [int]$counters.executed - [int]$counters.passed
    Write-Output ('{0,-7} {1,5} tests, {2} failed, {3} skipped, {4:F0} s' -f $group.Name, $counters.total, $counters.failed, $skipped, $time.TotalSeconds)
    $waiting += $run.Results.UnitTestResult | Where-Object { $_.testName -like '*.MissingRecordings_AreNamed' } | ForEach-Object { "$($_.Output.StdOut)".Trim() -split '\r?\n' } | Where-Object { $_ }
    if ($group.Process.ExitCode -ne 0) {
        $failed = $true
        $run.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' } | ForEach-Object { Write-Output "FAILED $($_.testName)`n$($_.Output.ErrorInfo.Message)`n$($_.Output.ErrorInfo.StackTrace)" }
    }
}

if ($total -ne $expected -or $total -eq 0) {
    Write-Output "$total tests were run, but the project has $expected."
    $failed = $true
}

# These comparisons are not in the numbers below: see MotionRecordingTests.
$waiting | ForEach-Object { Write-Output "NOT COMPARED WITH MMD, no recording yet: $($_.Trim())" }

$skipped = $total - $passed - $broken
$result, $code = if ($failed -or $broken) { 'FAILED', 1 } elseif ($skipped -eq 0) { 'PASSED', 0 } elseif ($AllowSkipped) { 'PASSED WITH SKIPPED TESTS', 0 } else { 'INCOMPLETE', 2 }
Write-Output ('{0}: {1} passed, {2} failed, {3} skipped of {4} tests, {5:F0} s with the build' -f $result, $passed, $broken, $skipped, $expected, $watch.Elapsed.TotalSeconds)
exit $code
