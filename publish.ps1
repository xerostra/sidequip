# Makes something anyone can run without installing .NET. For Windows a folder, dist\windows\Timpa.exe.
# For Linux and the Mac (-For linux-x64, osx-arm64 or osx-x64) also one file to hand out, because Windows can't mark programs as such.
param([ValidateSet('win-x64', 'linux-x64', 'osx-arm64', 'osx-x64')][string]$For = 'win-x64', [string]$Out = "$PSScriptRoot/dist/$(@{ 'win-x64' = 'windows' }[$For] ?? $For)",
  [string]$Work = "$([IO.Path]::GetTempPath())/gamechat-publish-$For",   # what the build keeps for the next time
  [string[]]$With = @())   # more for the build, such as -p:Version=0.0.1 when trying out updates
$env:DOTNET_CLI_TELEMETRY_OPTOUT = $env:AVALONIA_TELEMETRY_OPTOUT = '1'; $mac = $For -like 'osx-*'
$in = $mac ? "$Out/Timpa.app/Contents/MacOS" : $Out
dotnet publish "$PSScriptRoot/src/GameChat" -c Release -r $For --self-contained -p:PublishSingleFile=true -p:DebugType=none -p:PublishReadyToRun=true -o $in --artifacts-path $Work -v q -nologo @With
$code = $LASTEXITCODE; if ($code) { exit $code }   # the .pdb files are only for debugging the graphics library
Get-ChildItem "$in/*.pdb" | Remove-Item; Get-ChildItem "$in/GameChat*" -File | ForEach-Object { Move-Item $_ "$in/Timpa$($_.Extension)" -Force }
# Our own looks only, so one that was renamed doesn't linger. People's own themes are in their settings folder.
$ours = (Get-ChildItem "$PSScriptRoot/themes/*.theme").Name; Get-ChildItem "$in/themes/*.theme" | Where-Object Name -notin $ours | Remove-Item
$Out = (Resolve-Path $Out).Path
if ($For -eq 'win-x64') { exit 0 }
if ($mac) {
  $version = ([xml](Get-Content "$PSScriptRoot/src/GameChat/GameChat.csproj")).SelectSingleNode('//Version').InnerText
  # A Mac remembers permissions by app, and asks for them in these words.
  $info = @'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>Timpa</string>
  <key>CFBundleIdentifier</key><string>io.github.xerostra.sidequip</string>
  <key>CFBundleExecutable</key><string>Timpa</string>
  <key>CFBundleIconFile</key><string>Timpa</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>VERSION</string>
  <key>CFBundleShortVersionString</key><string>VERSION</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSUIElement</key><true/>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSAppleEventsUsageDescription</key><string>To show which song is playing, and to pause or skip it.</string>
</dict></plist>
'@
  $null = New-Item -ItemType Directory -Force "$Out/Timpa.app/Contents/Resources"; Copy-Item "$PSScriptRoot/src/GameChat/Icon/Timpa.icns" "$Out/Timpa.app/Contents/Resources/"
  [IO.File]::WriteAllText("$Out/Timpa.app/Contents/Info.plist", $info.Replace("`r`n", "`n").Replace('VERSION', $version))
}
# The names that have to be runnable get marked, everything else is an ordinary file.
$root = $mac ? "$Out/Timpa.app" : $Out; $top = $mac ? 'Timpa.app' : 'Timpa'; $pack = "$Out.tar.gz"
$file = [IO.File]::Create($pack); $zip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionLevel]::Optimal); $tar = [Formats.Tar.TarWriter]::new($zip)
foreach ($f in Get-ChildItem $root -Recurse -File) {
  $e = [Formats.Tar.PaxTarEntry]::new([Formats.Tar.TarEntryType]::RegularFile, "$top/$([IO.Path]::GetRelativePath($root, $f.FullName).Replace('\', '/'))")
  $e.Mode = [IO.UnixFileMode]($f.Name -eq 'Timpa' ? 0x1ED : 0x1A4); $e.DataStream = [IO.File]::OpenRead($f.FullName); $tar.WriteEntry($e); $e.DataStream.Dispose()   # 755 and 644
}
$tar.Dispose(); $zip.Dispose(); $file.Dispose(); $pack
