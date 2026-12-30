# Makes a folder anyone can run without installing .NET: dist\windows\GameChat.exe
param([string]$Out = "$PSScriptRoot\dist\windows")
$env:DOTNET_CLI_TELEMETRY_OPTOUT = $env:AVALONIA_TELEMETRY_OPTOUT = '1'
dotnet publish "$PSScriptRoot\src\GameChat" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:DebugType=none -p:EnableCompressionInSingleFile=true -o $Out -v q -nologo
$code = $LASTEXITCODE   # the .pdb files are only for debugging the graphics library
Get-ChildItem "$Out\*.pdb" | Remove-Item
exit $code
