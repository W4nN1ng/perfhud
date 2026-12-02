param([switch]$Zip)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
  $sdk = "$env:LOCALAPPDATA/PerfHud.Build/dotnet/dotnet.exe"
  if (!(Test-Path $sdk)) { $sdk = (Get-Command dotnet -ErrorAction Stop).Source }
  & $sdk restore src/PerfHud.Tests -r win-x64
  if ($LASTEXITCODE) {throw '测试依赖还原失败'}
  & $sdk restore src/PerfHud.App -r win-x64 -p:SelfContained=true --locked-mode
  if ($LASTEXITCODE) {throw '发布依赖还原失败'}
  & $sdk run --no-restore --project src/PerfHud.Tests -r win-x64 -c Release
  if ($LASTEXITCODE) {throw '自动测试失败'}
  & $sdk publish src/PerfHud.App --no-restore -r win-x64 --self-contained true -c Release -o publish/win-x64
  if ($LASTEXITCODE) {throw '发布失败'}
  Copy-Item -Recurse -Force licenses publish/win-x64
  Copy-Item -Force README.md publish/win-x64/使用说明.md
  if ($Zip) { Compress-Archive -Path publish/win-x64/* -DestinationPath publish/PerfHud-win-x64.zip -CompressionLevel Optimal -Force }
} finally { Pop-Location }

