# Builds everything and runs every check that needs no screen, side by side. Pictures of the interface go to <Out>.
param([string]$Out = "$env:TEMP\gamechat-look")
$env:DOTNET_CLI_TELEMETRY_OPTOUT = $env:AVALONIA_TELEMETRY_OPTOUT = '1'
$b = "$PSScriptRoot\tests\GameChat.App.Tests", "$PSScriptRoot\tests\GameChat.Core.Tests" | ForEach-Object { dotnet build $_ -v q -nologo 2>&1; if ($LASTEXITCODE) { 'BUILD FAILED' } }
$b | Where-Object { $_ -match 'error|warning|BUILD FAILED' } | ForEach-Object { "$_" -replace ' \[.*', '' } | Sort-Object -Unique
if ($b -contains 'BUILD FAILED') { exit 1 }
$app = "$PSScriptRoot\tests\GameChat.App.Tests\bin\Debug\net10.0"
$runs = @(@('core', "$PSScriptRoot\tests\GameChat.Core.Tests\bin\Debug\net10.0\GameChat.Core.Tests.exe", ''), @('keys', "$app\GameChat.App.Tests.exe", 'keys'), @('reading', "$app\GameChat.App.Tests.exe", 'reading'), @('look', "$app\GameChat.App.Tests.exe", "look `"$Out`""), @('pages', "$app\GameChat.App.Tests.exe", "pages `"$Out`""), @('groups', "$app\GameChat.App.Tests.exe", "groups `"$Out`""), @('overlay', "$app\GameChat.App.Tests.exe", 'overlay'), @('widgets', "$app\GameChat.App.Tests.exe", 'widgets'), @('friends', "$app\GameChat.App.Tests.exe", 'friends'), @('startup', "$app\GameChat.App.Tests.exe", "startup `"$app\GameChat.exe`""))
$bad = 0
$jobs = foreach ($r in $runs) { Start-ThreadJob -Name $r[0] -ArgumentList $r[1], $r[2], "$Out-$($r[0])" -ScriptBlock { param($exe, $arg, $log)
  $o = @{ FilePath = $exe; NoNewWindow = $true; PassThru = $true; RedirectStandardOutput = "$log.txt"; RedirectStandardError = "$log.err" }; if ($arg) { $o.ArgumentList = $arg }
  $p = Start-Process @o; $null = $p.Handle; if (-not $p.WaitForExit(90000)) { Stop-Process -Id $p.Id; 'TIMED OUT' }
  Get-Content "$log.txt", "$log.err"; "exit $($p.ExitCode)" } }
foreach ($j in $jobs) { "=== $($j.Name)"; $r = @(Receive-Job $j -Wait); $r; if ($r[-1] -ne 'exit 0') { $bad++ } }
if ($bad) { "$bad PART(S) FAILED"; exit 1 } else { 'EVERYTHING PASSED' }
