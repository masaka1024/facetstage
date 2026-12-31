# Makes a folder with FacetStage.exe that runs on a PC without .NET. Nothing is taken from the network: what is not in the NuGet folder of this PC is named, and the folder is not made.
#   powershell -ExecutionPolicy Bypass -File tools\package.ps1 [-Out <folder>]        normally out\配る形, in which it makes the folder FacetStage
# The folder has a list of its files (中身.txt), by which it is known again. A folder FacetStage that is there already is replaced only when it has that list, and no file but those in it, unchanged; else nothing is touched.
# Ends with 0 when it is made, else with 1. The tests (PackageTests) make one of their own, look for what is not ours in it, and run it as if there was no .NET.
param([string]$Out)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$list = '中身.txt'
$mark = 'tools\package.ps1 が作ったフォルダーの中身'
$root = Split-Path $PSScriptRoot
if (-not $Out) { $Out = Join-Path $root 'out\配る形' }
$Out = (New-Item $Out -ItemType Directory -Force).FullName
$place = Join-Path $Out 'FacetStage'

# The files in a folder with their hashes, as they stand in the list.
function Get-Lines([string]$folder) {
    Get-ChildItem -LiteralPath $folder -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
        $name = $_.FullName.Substring($folder.Length + 1)
        if ($name -ne $list) { "$((Get-FileHash -LiteralPath $_.FullName).Hash)  $name" }
    }
}

# Why the folder that is there must not go; nothing when it may.
function Get-Refusal {
    if (-not (Test-Path -LiteralPath $place)) { return }
    $known = Join-Path $place $list
    if (-not (Test-Path -LiteralPath $known)) { return "この道具が作った印（$list）がありません" }
    $lines = @(Get-Content -LiteralPath $known -Encoding UTF8)
    if ($lines[0] -ne $mark) { return "$list が、この道具の書いた物ではありません" }
    $others = @(Compare-Object @($lines | Where-Object { $_ -match '^[0-9A-F]{64}  ' }) @(Get-Lines $place))
    if ($others) { return "作った後に、足したか、変えたか、消したファイルがあります: $(($others | ForEach-Object { $_.InputObject.Substring(66) } | Select-Object -Unique -First 5) -join '、')" }
}

if ($why = Get-Refusal) { Write-Output "「$place」には触りません。$why。"; exit 1 }

# Beside the place itself, so that the finished folder is only renamed.
$work = Join-Path $Out ".作業中-$([Guid]::NewGuid().ToString('N'))"
$made = Join-Path $work 'FacetStage'
$nothing = Join-Path $work 'nothing'
New-Item $nothing -ItemType Directory -Force | Out-Null
try {
    # An empty folder is the only place to get packages from. No server of the compiler stays behind, which would keep files of the working folder open.
    dotnet publish (Join-Path $root 'src\FacetStage.App') -c Release -v quiet -nologo -p:PackageFor=win-x64 --source $nothing --artifacts-path (Join-Path $work 'artifacts') -o $made -nodeReuse:false -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { Write-Output '作れませんでした。NU1101 か NU1102 とあれば、その名前の部品がこのPCにありません（ネットからは取りません）。'; exit 1 }

    # Only its library is used, by the program itself.
    'exe', 'deps.json', 'runtimeconfig.json' | ForEach-Object { Remove-Item -LiteralPath (Join-Path $made "FacetStage.Compare.$_") }

    '使い方.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md' | ForEach-Object { Copy-Item -LiteralPath (Join-Path $root $_) $made }

    # The terms as they came with .NET, of exactly the version that is in the folder.
    $licenses = (New-Item (Join-Path $made 'licenses') -ItemType Directory).FullName
    $version = ((Get-Content (Join-Path $made 'FacetStage.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App').version
    $packages = ((dotnet nuget locals global-packages --list) -replace '^[^:]*:\s*', '').Trim()
    $runtime = Join-Path $packages "microsoft.netcore.app.runtime.win-x64\$version"
    $desktop = Join-Path $packages "microsoft.windowsdesktop.app.runtime.win-x64\$version"
    Copy-Item -LiteralPath (Join-Path $runtime 'LICENSE.TXT') (Join-Path $licenses 'dotnet-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $runtime 'THIRD-PARTY-NOTICES.TXT') (Join-Path $licenses 'dotnet-THIRD-PARTY-NOTICES.txt')
    Copy-Item -LiteralPath (Join-Path $desktop 'LICENSE') (Join-Path $licenses 'dotnet-windowsdesktop-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path (Split-Path (Get-Command dotnet).Source) 'LICENSE.txt') (Join-Path $licenses 'dotnet-library-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $root 'src\FacetStage.Physics\Engine\LICENSE') (Join-Path $licenses 'physics-LICENSE.txt')

    $commit = git -C $root rev-parse --short HEAD
    if (git -C $root status --porcelain -- src tools/package.ps1 Directory.Build.props global.json 使い方.md LICENSE THIRD-PARTY-NOTICES.md) { $commit += '（まだコミットしていない変更あり）' }
    $head = $mark, "$(Get-Date -Format 'yyyy-MM-dd HH:mm')、版 $commit、.NET $version", 'この一覧があり、下のファイルのほかに何もなく、どれも変わっていない時だけ、道具はこのフォルダーを作り直します。', ''
    Set-Content -LiteralPath (Join-Path $made $list) ($head + @(Get-Lines $made)) -Encoding UTF8

    # Once more: making it took a while.
    if ($why = Get-Refusal) { Write-Output "「$place」には触りません。$why。"; exit 1 }
    if (Test-Path -LiteralPath $place) { Remove-Item -LiteralPath $place -Recurse -Force }
    Move-Item -LiteralPath $made $place
    $files = Get-ChildItem -LiteralPath $place -Recurse -File
    Write-Output ('作りました: {0}（{1}個、{2:F0} MB、.NET {3}）' -f $place, $files.Count, (($files | Measure-Object Length -Sum).Sum / 1MB), $version)
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
