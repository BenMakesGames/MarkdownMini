# Publish MarkdownMini as a self-contained single-file exe.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root 'src/MarkdownMini/MarkdownMini.csproj'
$out  = Join-Path $root 'publish/singlefile'
# RID passed here, not in the csproj, so normal dev builds keep their bin/<config>/<tfm>/ output path.
& dotnet publish $proj -c Release -r win-x64 -o $out -nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$exe = Join-Path $out 'MarkdownMini.exe'
$sizeMB = [math]::Round((Get-Item $exe).Length / 1MB, 2)
Write-Host "Published: $exe ($sizeMB MB)"
