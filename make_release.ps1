# Builds the "bring your own game" releases. Neither contains anything from Oddballz itself:
#   <Out>\Oddballz Recomp\          for players: Oddballz.exe (launcher + editor) and Data\Engine (the engine, which
#                                   rebuilds the game from the player's own copy on first run), plus README.txt
#   <Out>\Oddballz Recomp source\   the source: recompiler, runtime, engine, launcher, tools and notes
# and a .zip of each.   powershell -ExecutionPolicy Bypass -File make_release.ps1 [-Out <folder>]
param([string]$Out = (Join-Path $PSScriptRoot "..\release"))
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$player = Join-Path $Out "Oddballz Recomp"
$source = Join-Path $Out "Oddballz Recomp source"
if (Test-Path "$player\Data\Game") { throw "$player has been set up to play (Data\Game holds a copy of the game and its saves). Move it or use -Out <another folder>." }
foreach ($d in $player, $source) { if (Test-Path $d) { Remove-Item -Recurse -Force $d } }

Write-Host "== engine"
dotnet publish "$here\engine\Engine.csproj" -c Release -r win-x64 --self-contained true -nologo -v q -o "$player\Data\Engine"
if ($LASTEXITCODE) { throw "engine publish failed" }
Get-ChildItem "$player\Data\Engine" -Include *.pdb, OddballzCode.dll, image.bin, build.txt, trace.log, crash.log -Recurse | Remove-Item -Force

Write-Host "== launcher"
$tmp = Join-Path $env:TEMP ("oddlauncher-" + [guid]::NewGuid())
dotnet publish "$here\launcher\Launcher.csproj" -c Release -r win-x64 --self-contained true -nologo -v q -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:AssemblyName=Oddballz -o $tmp
# (the icon is chosen in Launcher.csproj: oddballz-r.ico, the egg icon with an "R", which is in the repository)
if ($LASTEXITCODE) { throw "launcher publish failed" }
Copy-Item "$tmp\Oddballz.exe" $player
Remove-Item -Recurse -Force $tmp
Copy-Item "$here\release_readme.txt" "$player\README.txt"

Write-Host "== source"
$files = @("README.md", "recomp.py", "ne.py", "x86.py", "dis.py", "names.py", "resdump.py", "patchlib.py", "Recomp.csproj",
  "seeds_game.txt", "seeds_loader.txt", "names_game.txt", "run_game.sh", "run_loader.sh", "autoseed.sh", "asmfn.sh",
  "make_release.ps1", "release_readme.txt", "Oddballz Launcher.cmd", ".gitignore", "LICENSE")
# (the old mouse-driven test scripts, test_*.ps1 and helpers, stay in the working folder only)
New-Item -ItemType Directory -Force $source | Out-Null
foreach ($f in ($files | Sort-Object -Unique)) { if (Test-Path -LiteralPath "$here\$f") { Copy-Item -LiteralPath "$here\$f" $source } }
foreach ($dir in "runtime", "engine", "launcher") {
  New-Item -ItemType Directory -Force "$source\$dir" | Out-Null
  Get-ChildItem "$here\$dir" -File | Where-Object { $_.Extension -in ".cs", ".xaml", ".csproj" -or $_.Name -in "app.ico", "oddballz-r.ico" } | Copy-Item -Destination "$source\$dir"
}
New-Item -ItemType Directory -Force "$source\research" | Out-Null
# (run_mono, run_probe, run_trace and record_breed.ps1 drove the old mouse tests and stay in the working folder)
Get-ChildItem "$here\research" -File | Where-Object { $_.Extension -in ".py", ".ps1", ".md" -and $_.Name -notin "run_mono.ps1", "run_probe.ps1", "run_trace.ps1", "record_breed.ps1" } | Copy-Item -Destination "$source\research"
# the breed editor guide (its screenshots are of the editor, made for the guide)
$guide = Join-Path $here "Guide"                                   # in the repository: next to this script
if (-not (Test-Path "$guide\images")) { $guide = Join-Path $here "..\Guide" }   # in the working folder: one level up
if (Test-Path $guide) {
  New-Item -ItemType Directory -Force "$source\Guide\images" | Out-Null
  Get-ChildItem $guide -File -Filter *.md | Copy-Item -Destination "$source\Guide"
  Get-ChildItem "$guide\images" -File -Filter *.png | Copy-Item -Destination "$source\Guide\images"
} else { Write-Warning "no Guide folder next to the source: the guide is left out" }
if (Test-Path "$here\.github\workflows") {
  New-Item -ItemType Directory -Force "$source\.github\workflows" | Out-Null
  Copy-Item "$here\.github\workflows\*.yml" "$source\.github\workflows"
}

Write-Host "== checking that no game files slipped in"
$game = "*.WAD", "*.ODD", "*.ODX", "ODDZ*.DLL", "ODDBALLZ.EXE", "*.FLH", "*.FLM", "*.SCP", "*.LNZ", "*.RDB", "*.SDB", "*.BMP", "*.WAV", "image.bin", "OddballzCode.dll", "oddballz.ico", "*.png"
$hits = Get-ChildItem $player, $source -Recurse -File -Include $game | Where-Object { $_.FullName -ne "$player\Oddballz.exe" -and $_.DirectoryName -ne "$source\Guide\images" }   # names ignore case: that one is the launcher
if ($hits) { $hits | ForEach-Object FullName; throw "game files found in the release" }

Write-Host "== zips"
# .NET's zip writer, not Compress-Archive: Windows PowerShell 5.1's Compress-Archive stores paths with "\",
# which other systems (and GitHub tools) unzip as single files with backslashes in their names
# (and .NET Framework's ZipFile does the same), so entries are written one by one with "/" names
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
foreach ($d in $player, $source) {
  $z = "$d.zip"; if (Test-Path $z) { Remove-Item $z }
  $base = Split-Path $d -Parent
  $zip = [IO.Compression.ZipFile]::Open($z, [IO.Compression.ZipArchiveMode]::Create)
  try {
    foreach ($f in Get-ChildItem $d -Recurse -File -Force) {
      $name = $f.FullName.Substring($base.Length + 1).Replace('\', '/')
      [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
    }
  } finally { $zip.Dispose() }
}
Get-ChildItem $Out | Select-Object Name, @{ n = "MB"; e = { if ($_.PSIsContainer) { [math]::Round((Get-ChildItem $_.FullName -Recurse -File | Measure-Object Length -Sum).Sum / 1MB, 1) } else { [math]::Round($_.Length / 1MB, 1) } } }
