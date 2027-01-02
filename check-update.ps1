# Builds two versions with a key made for the occasion, and lets the first update itself to the second. -Linux does it in WSL.
param([switch]$Linux)
$ErrorActionPreference = 'Stop'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = $env:AVALONIA_TELEMETRY_OPTOUT = '1'
$for = $Linux ? 'linux-x64' : 'win-x64'; $free = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0); $free.Start(); $port = $free.LocalEndpoint.Port; $free.Stop(); $dir = Join-Path ([IO.Path]::GetTempPath()) "timpa-update-$for"; $word = 'only for this check'
if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }; $null = New-Item -ItemType Directory $dir
$with = @{ Key = "$dir/key.pem"; Public = "$dir/key.pub"; Password = (ConvertTo-SecureString $word -AsPlainText -Force) }
$null = & "$PSScriptRoot/release.ps1" -NewKey @with
$tests = Start-ThreadJob { param($root, $for, $dir) dotnet publish "$root/tests/GameChat.App.Tests" -c Debug -r $for --self-contained --artifacts-path "$dir/build" -o "$dir/tests" -v q -nologo 2>&1; if ($LASTEXITCODE) { 'BUILD FAILED' } } -ArgumentList $PSScriptRoot, $for, $dir
$builds = foreach ($v in '0.0.1', '0.0.2') { Start-ThreadJob { param($root, $with, $for, $v, $dir, $port) & "$root/release.ps1" @with -For $for -Version $v -Out "$dir/$v" -With "-p:UpdateFeed=http://127.0.0.1:$port/releases", "-p:PublishReadyToRun=false" } -ArgumentList $PSScriptRoot, $with, $for, $v, $dir, $port }
$null = $builds | Receive-Job -Wait
$b = $tests | Receive-Job -Wait; if ($b -contains 'BUILD FAILED') { $b; exit 1 }
if (-not $Linux) { & "$dir/tests/GameChat.App.Tests.exe" update "$dir/0.0.1" "$dir/0.0.2" "$dir/key.pem" $word $port; exit $LASTEXITCODE }
$there = (wsl wslpath -a ($dir -replace '\\', '/')).Trim()
[IO.File]::WriteAllText("$dir/run.sh", @'
# Usage: run.sh <folder> <password> <port>
here=$(mktemp -d); trap 'kill $x 2>/dev/null; rm -rf "$here"' EXIT; cp -r "$1/tests" "$here/" || exit 1; chmod +x "$here/tests/GameChat.App.Tests"
unset WAYLAND_DISPLAY; Xvfb :93 -screen 0 1280x720x24 -nolisten tcp >/dev/null 2>&1 & x=$!
sleep 1; DISPLAY=:93 "$here/tests/GameChat.App.Tests" update "$1/0.0.1" "$1/0.0.2" "$1/key.pem" "$2" "$3"; exit $?
'@.Replace("`r`n", "`n"))
wsl sh "$there/run.sh" $there $word $port; exit $LASTEXITCODE
