# Builds everything for Linux and runs the Linux checks in WSL, on invisible screens. Needs WSL with Xvfb and python3-gi.
param([string]$Out = "$env:TEMP\gamechat-linux")
$env:DOTNET_CLI_TELEMETRY_OPTOUT = $env:AVALONIA_TELEMETRY_OPTOUT = '1'
$jobs = @(@('GameChat.App.Tests', 'tests', ''), @('GameChat.Core.Tests', 'tests', '\core'), @('GameChat', 'src', '\full')) | ForEach-Object { $n = $_; Start-ThreadJob -ScriptBlock { param($root, $n, $out)
  dotnet publish "$root\$($n[1])\$($n[0])" -c Debug -r linux-x64 --self-contained --artifacts-path "$out\build-$($n[0])" -o "$out\app$($n[2])" -v q -nologo 2>&1; if ($LASTEXITCODE) { 'BUILD FAILED' } } -ArgumentList $PSScriptRoot, $n, $Out }
$b = $jobs | Receive-Job -Wait; $b | Where-Object { $_ -match 'error|warning|BUILD FAILED' } | ForEach-Object { "$_" -replace ' \[.*', '' } | Sort-Object -Unique
if ($b -contains 'BUILD FAILED') { exit 1 }
$w = { param($p) (wsl wslpath -a ($p -replace '\\', '/')).Trim() }
wsl sh (& $w "$PSScriptRoot\check-linux.sh") (& $w "$Out\app") (& $w $Out); exit $LASTEXITCODE
