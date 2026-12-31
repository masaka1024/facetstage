# Writes the whole work that ends stage 2 (testdata\確認用\作品\alicia_ray.pmm, two minutes with ray-mmd and sound) into films, without a window, and looks at them.
#   powershell -ExecutionPolicy Bypass -File tools\whole_film.ps1 -Work <folder> [-Keep <folder>] [-Project <pmm>] [-NoBuild]
# Needs about 14 GB in the folder Work, as one film without compression is there at a time; each is deleted as soon as it was looked at, but the second stays when it is not the same as the first. The MP4 stays in Keep, or in Work.
# Does, in this order, and writes all it says also into <Work>\result.txt:
#   1. an MP4: pictures, length, sound against pictures, memory, time;
#   2. an AVI without compression, twice: the same, and whether one byte differs. Each file is read twice for its hash, so that a wrong reading is told from another film;
#   3. ten pictures of them against the same frames drawn one after the other without the exporter, which must be the same;
#   4. a film without physics against the pictures that MMD has recorded without physics (limits: mean 3, worst block 12). Frame 990 hangs on what MMD showed before its film: with one picture like that drawn
#      first it has to be within the same limits, and the film of FacetStage, which has none, has to be as the drawing without it.
# If two films differ, trace of tools\film says at which of three places (read back, before it is written, in the file) they part: write both anew with it, then compare them with same.
# If it is one picture only, that is drawn anew and the pixels are counted: a difference of very few is known, and what is said then tells how to find out whether it is that one. Until then it is a new one.
# Ends with 0 when all is as it should be, else with 1. The memory counts too: 1 when it grows by more than 32 MB in the second half. The tests (WholeFilmTests) do the same with a short part.
param([Parameter(Mandatory)][string]$Work, [string]$Keep, [string]$Project, [switch]$NoBuild)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$root = Split-Path $PSScriptRoot
if (-not $Project) { $Project = Join-Path $root 'testdata\確認用\作品\alicia_ray.pmm' }
if (-not $Keep) { $Keep = $Work }
$Work, $Keep = $Work, $Keep | ForEach-Object { (New-Item $_ -ItemType Directory -Force).FullName }
$built = Join-Path $Work 'artifacts' # Of its own, so that a program that runs is not in the way.
if (-not $NoBuild) {
    dotnet build (Join-Path $root 'tools\film') -c Release -v quiet -nologo --artifacts-path $built
    if ($LASTEXITCODE -ne 0) { exit 1 }
}

$tool = Join-Path $built 'bin\WholeFilm\release\FacetStage.WholeFilm.exe'
$viewer = Join-Path $built 'bin\FacetStage.Viewer\release\FacetStage.Viewer.exe'
$mmd = Join-Path $root 'testdata\MMD_記録用'
$recorded = Join-Path $root 'testdata\reference_motion\alicia_ray\run'
$frames = '45,150,300,800,990,1700,2000,2430,3200,3616'
$result = Join-Path $Work 'result.txt'
Set-Content $result "$(Get-Date -Format s) $Project" -Encoding UTF8
$script:failed = $false

# Runs the tool with all that is given, and notes what it says; $script:said has it for whoever asks for more.
function Invoke-Step([string]$title, [string[]]$arguments, [switch]$MayDiffer) {
    & { "== $title"; & $tool $arguments } | Tee-Object -Variable said | Out-Host
    $code = $LASTEXITCODE
    $script:said = $said
    Add-Content $result $said -Encoding UTF8
    if ($code -ne 0 -and -not $MayDiffer) { $script:failed = $true; Add-Content $result "NOT AS IT SHOULD BE: $title" -Encoding UTF8; Write-Host "NOT AS IT SHOULD BE: $title" }
}

$mp4 = Join-Path $Keep 'alicia_ray.mp4'
Invoke-Step 'MP4' 'write', $viewer, $Project, $mp4, "$Work\memory_mp4.csv", '--mmd', $mmd
Invoke-Step 'MP4の中身' 'check', $Project, $mp4, "$Work\mp4", '--mmd', $mmd, '--frames', $frames

# Only from what was said just now: that of the film before would be taken for that of this one. Null when it was not said.
function Get-Hash { $script:said | Where-Object { $_ -match '^SHA-256 [0-9A-F]{64}$' } | Select-Object -Last 1 }

$hashes = @{}
$others = @()
foreach ($number in 1, 2) {
    $film = "$Work\film$number.avi"
    Invoke-Step "圧縮なしAVI $number" 'write', $viewer, $Project, $film, "$Work\memory_avi$number.csv", '--mmd', $mmd
    Invoke-Step "圧縮なしAVI $number の中身" 'check', $Project, $film, "$Work\avi$number", '--mmd', $mmd, '--frames', $frames
    $first = Get-Hash
    Invoke-Step "圧縮なしAVI $number をもう一度読む" 'hash', $film
    $again = Get-Hash
    if ($first -and $first -eq $again) { $hashes[$number] = $first } elseif ($first -and $again) {
        # The file is one and the same. It stays, as does the first film then: that needs twice the room.
        $script:failed = $true
        "読むたびに違う: 圧縮なしAVI $number（$first、$again）。書き出しではなく、読み取りの誤り。film$number.avi を残した" | Tee-Object -Variable wrong | Out-Host
        Add-Content $result $wrong -Encoding UTF8
        continue
    }

    if ($number -eq 1 -and $hashes[1]) { Remove-Item $film }
}

if ($hashes[1] -and $hashes[1] -eq $hashes[2]) {
    $line = '2本の圧縮なしAVIは1バイトも違わない'
    Remove-Item "$Work\film2.avi"
} elseif ($hashes[1] -and $hashes[2]) {
    $script:failed = $true
    $lists = 1, 2 | ForEach-Object { , @(Get-Content "$Work\avi$_\pictures.txt" -ErrorAction SilentlyContinue) }
    $others = @(Compare-Object $lists[0] $lists[1] | ForEach-Object { [int]($_.InputObject -split ' ')[0] } | Sort-Object -Unique)
    $line = "2本の圧縮なしAVIは違う（どちらも、2回読んで同じハッシュ）。違うフレーム $($others.Count) 個: $(($others | Select-Object -First 50) -join ', ')。film2.avi を残した。確かめるまでは、新しい不具合として扱う"
} else {
    $script:failed = $true
    $line = "2本の圧縮なしAVIは比べられない: $((1, 2 | Where-Object { -not $hashes[$_] }) -join ' と ') 本目のハッシュがない。残っている動画は消していない"
}

Add-Content $result $line -Encoding UTF8
$line | Out-Host

# The first film is gone, so the frame is drawn anew. Its pixels are counted only when it has the hash of the first film: the drawing can be the one that is rarely another. See AdviceWithoutFirst in WholeFilmChecks.cs.
if ($others.Count -eq 1) {
    $only = "$($others[0])"
    Invoke-Step "film2.avi のフレーム $only" 'check', $Project, "$Work\film2.avi", "$Work\other_film", '--mmd', $mmd, '--frames', $only
    Invoke-Step "フレーム $only を、書き出しを使わずに描く" 'draw', $Project, "$Work\other_drawn", '--mmd', $mmd, '--frames', $only
    Invoke-Step "フレーム $only の違う画素" 'pixels', "$Work\other_drawn", "$Work\other_film", $only, "$Work\avi1\pictures.txt" -MayDiffer
}

Invoke-Step '書き出しを使わずに順に描く' 'draw', $Project, "$Work\drawn", '--mmd', $mmd, '--frames', $frames
Invoke-Step '順に描いた絵と、圧縮なしAVI' 'compare', "$Work\drawn", "$Work\avi1", $frames
Invoke-Step '圧縮なしAVIと、MP4（圧縮による差。違ってよい）' 'compare', "$Work\avi1", "$Work\mp4", $frames -MayDiffer
Invoke-Step 'MMDの静止画と、作品のままの動画（条件が違う。物理あり）' 'compare', $recorded, "$Work\avi1", '300,800,990,1700,2430,3200' -MayDiffer

$still = "$Work\alicia_ray_still.pmm"
$asMmd = '300,800,1700,2430,3200'
Invoke-Step '物理なしの写し' 'still', $Project, $still
Invoke-Step '物理なしの圧縮なしAVI' 'write', $viewer, $still, "$Work\still.avi", "$Work\memory_still.csv", '--mmd', $mmd
Invoke-Step '物理なしの圧縮なしAVIの中身' 'check', $still, "$Work\still.avi", "$Work\still", '--mmd', $mmd, '--frames', $asMmd
Remove-Item "$Work\still.avi"
Invoke-Step 'フレーム980から990' 'write', $viewer, $still, "$Work\flat.avi", "$Work\memory_flat.csv", '--mmd', $mmd, '--first', '980', '--last', '990'
Invoke-Step 'フレーム980から990の中身' 'check', $still, "$Work\flat.avi", "$Work\flat", '--mmd', $mmd, '--first', '980', '--last', '990', '--frames', '990'
Remove-Item "$Work\flat.avi"
Invoke-Step 'MMDの静止画と、物理なしの動画（目安: 平均3、最悪12）' 'compare', $recorded, "$Work\still", $asMmd, '3', '12'
# In 990 what was drawn before stays, and MMD had drawn one more picture before 980: with the camera of 980, but the pose of frame 0, where its window stood.
Invoke-Step '980から順に描く' 'draw', $still, "$Work\flat_drawn", '--mmd', $mmd, '--first', '980', '--frames', '990'
Invoke-Step '980から順に描いた絵と、980から始めた動画' 'compare', "$Work\flat_drawn", "$Work\flat", '990'
Invoke-Step 'MMDの静止画990と、980から始めた動画（始まりの前の絵が違う。違ってよい）' 'compare', $recorded, "$Work\flat", '990' -MayDiffer
Invoke-Step 'MMDと同じ1枚を先に描いて、980から順に描く' 'draw', $still, "$Work\flat_after", '--mmd', $mmd, '--first', '980', '--stood', '0', '--frames', '990'
Invoke-Step 'MMDの静止画990と、同じ1枚を先に描いた絵（目安: 平均3、最悪12）' 'compare', $recorded, "$Work\flat_after", '990', '3', '12'
exit [int]$script:failed
