<#
.SYNOPSIS
  Builds the release package: a self-contained, single-file win-x64 build as a zip plus SHA256SUMS.txt.
  Keep the wwwroot folder (the interface) next to the exe; no .NET installation is needed.
.EXAMPLE
  ./scripts/package.ps1            # tests, then output in ./out/release
#>
param(
  [string]$OutDir = "out/release",
  [switch]$SkipTests
)
$ErrorActionPreference = "Stop"
Set-Location (Split-Path -Parent $PSScriptRoot)

$name = "Mihenk"
$project = "src/Mihenk.App/Mihenk.App.csproj"
[xml]$xml = Get-Content $project
$version = ($xml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw "Version not found in $project" }

if (-not $SkipTests) {
  dotnet test Mihenk.slnx -c Release --nologo
  if ($LASTEXITCODE -ne 0) { throw "Tests failed" }
}

$stage = "out/publish/$name-$version-win-x64"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
dotnet publish $project -c Release -r win-x64 --self-contained true -o $stage --nologo `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }
Get-ChildItem $stage -Include *.xml, *.pdb -Recurse | Remove-Item
Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, README.md, README.tr.md $stage

New-Item -ItemType Directory -Force $OutDir | Out-Null
$zip = Join-Path $OutDir "$name-$version-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path $stage -DestinationPath $zip
$sum = "{0}  {1}" -f (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $zip -Leaf)
# A plain LF ending, so "sha256sum -c" finds the file.
[IO.File]::WriteAllText((Join-Path (Resolve-Path $OutDir) "SHA256SUMS.txt"), "$sum`n")
$sum
