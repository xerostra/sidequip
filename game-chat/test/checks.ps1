# Builds the app and runs every check that needs no screen, side by side. Pictures of the interface go to <Out>\look.
param([string]$Out = "$env:TEMP\gamechat-checks")
$root = Split-Path $PSScriptRoot
New-Item -ItemType Directory -Force $Out | Out-Null; Copy-Item "$root\chat.ini" $Out; Copy-Item "$root\themes" $Out -Recurse -Force
# The startup test needs the finished app, so that is built first.
$built = pwsh -NoProfile -File "$root\build.ps1" -Out "$Out\GameChat.exe" 2>&1; if ($LASTEXITCODE) { $built; 'BUILD FAILED'; exit 1 }
$jobs = 'Startup', 'Logic', 'MatrixTest', 'Look' | ForEach-Object { Start-ThreadJob -Name $_ -ArgumentList $_, $root, $Out -ScriptBlock {
  param($n, $root, $out)
  $fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
  $src = 'Overlay', 'KeyGrab', 'Matrix', 'ChatView', 'Theme', 'MainWindow', "test\$n" | ForEach-Object { "$root\$_.cs" }
  & "$fw\csc.exe" /nologo "/main:$n" "/out:$out\$n.exe" "/lib:$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll "/r:$fw\System.Xaml.dll" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Security.dll "/resource:$root\Window.xaml,Window.xaml" $src 2>&1
  if ($LASTEXITCODE) { 'compile failed'; 'exit 1'; return }
  $p = Start-Process "$out\$n.exe" -ArgumentList "`"$out\$(if ($n -eq 'Startup') { 'GameChat.exe' } else { 'look' })`"" -NoNewWindow -PassThru -RedirectStandardOutput "$out\$n.txt" -RedirectStandardError "$out\$n.err"; $null = $p.Handle
  if (-not $p.WaitForExit(50000)) { Stop-Process -Id $p.Id; 'TIMED OUT' }
  Get-Content "$out\$n.txt", "$out\$n.err"; "exit $($p.ExitCode)"
} }
$bad = 0
foreach ($j in $jobs) { "=== $($j.Name)"; $r = @(Receive-Job $j -Wait); $r; if ($r[-1] -ne 'exit 0') { $bad++ } }
if ($bad) { "$bad PART(S) FAILED"; exit 1 } else { 'EVERYTHING PASSED' }
