param([string]$Out = "$PSScriptRoot\GameChat.exe")
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
Push-Location $PSScriptRoot
try {
  & "$fw\csc.exe" /nologo /target:winexe "/out:$Out" "/lib:$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll "/r:$fw\System.Xaml.dll" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Security.dll Overlay.cs KeyGrab.cs Matrix.cs ChatView.cs Theme.cs MainWindow.cs /resource:Window.xaml
  if ($LASTEXITCODE) { throw 'Build failed' }
} finally { Pop-Location }
