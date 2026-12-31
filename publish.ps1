# Makes a folder anyone can run without installing .NET: dist\windows\GameChat.exe. For Linux: publish.ps1 -For linux-x64
param([string]$For = 'win-x64', [string]$Out = "$PSScriptRoot\dist\$(@{ 'win-x64' = 'windows' }[$For] ?? $For)")
$env:DOTNET_CLI_TELEMETRY_OPTOUT = $env:AVALONIA_TELEMETRY_OPTOUT = '1'
dotnet publish "$PSScriptRoot\src\GameChat" -c Release -r $For --self-contained -p:PublishSingleFile=true -p:DebugType=none -p:PublishReadyToRun=true -o $Out --artifacts-path "$env:TEMP\gamechat-publish-$For" -v q -nologo
$code = $LASTEXITCODE   # the .pdb files are only for debugging the graphics library
Get-ChildItem "$Out\*.pdb" | Remove-Item
# Our own looks only, so one that was renamed doesn't linger. People's own themes are in their settings folder.
$ours = (Get-ChildItem "$PSScriptRoot\themes\*.theme").Name; Get-ChildItem "$Out\themes\*.theme" | Where-Object Name -notin $ours | Remove-Item
exit $code
