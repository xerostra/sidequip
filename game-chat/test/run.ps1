# Builds everything, then drives the overlay on top of a fake fullscreen game.
# Hands off the keyboard and mouse for ~25 seconds while it runs.
param([string]$Shots = "$env:TEMP\gamechat-")
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (Get-Process GameChat -ErrorAction SilentlyContinue) { throw 'GameChat is already running. Exit it from the tray first.' }
# Refuse to cover a game that is being played.
Add-Type -AssemblyName System.Windows.Forms
Add-Type 'using System; using System.Runtime.InteropServices; public static class W { public struct R { public int L,T,Rt,B; } [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r); [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i); }'
foreach ($p in Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.ProcessName -notin 'explorer','TextInputHost','ApplicationFrameHost' }) {
  $q = New-Object W+R; [void][W]::GetWindowRect($p.MainWindowHandle, [ref]$q); $m = [Windows.Forms.Screen]::FromHandle($p.MainWindowHandle).Bounds
  $style = [W]::GetWindowLong($p.MainWindowHandle, -16)
  $fullscreen = $q.L -le $m.Left -and $q.T -le $m.Top -and $q.Rt -ge $m.Right -and $q.B -ge $m.Bottom
  # A minimized game (0x20000000) is still a running game: match borderless windows (no caption) too.
  if (($style -band 0xC00000) -ne 0xC00000 -and ($fullscreen -or ($style -band 0x20000000))) { throw "$($p.ProcessName) looks like a running fullscreen game. Close it before testing." }
}
& "$root\build.ps1"
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:"$PSScriptRoot\FakeGame.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\FakeGame.cs"
if ($LASTEXITCODE) { throw 'Test build failed' }
$code = 0
foreach ($mode in 'active', 'block') {
  "=== mode: $mode"
  $other = if ($mode -eq 'active') { 'block' } else { 'active' }
  $ini = "$Shots$mode.ini"; "service=local", "mode=$other", '[FakeGame.exe]', "mode=$mode" | Set-Content $ini   # proves the per-game override too
  $o = Start-Process "$root\GameChat.exe" -ArgumentList "`"$ini`"" -PassThru
  try { Start-Sleep 2; if ($o.HasExited) { throw 'The overlay exited at startup' }; & "$PSScriptRoot\FakeGame.exe" $o.Id "$Shots$mode-" $mode; if ($LASTEXITCODE) { $code = 1 } }
  finally { if (-not $o.HasExited) { Stop-Process -Id $o.Id; $o.WaitForExit() } }
}
exit $code
