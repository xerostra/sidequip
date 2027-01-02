# Makes the files of a release in dist\release, with the signed list that lets older versions update themselves.
# -NewKey makes the key, once. Keep the file it makes and its password safe and never on GitHub: whoever has both
# can send a program to everyone who uses Timpa, and without them everyone has to download the next version by hand.
param([switch]$NewKey, [string]$Key = "$HOME/timpa-update-key.pem", [string]$Out = "$PSScriptRoot/dist/release", [securestring]$Password,
  [string]$Public = "$PSScriptRoot/src/GameChat/update.pub", [string[]]$With = @(), [string[]]$For = @('win-x64', 'linux-x64', 'osx-arm64', 'osx-x64'), [string]$Version)
$ErrorActionPreference = 'Stop'
function Read-Word([string]$Ask) { ConvertFrom-SecureString ($Password ?? (Read-Host $Ask -AsSecureString)) -AsPlainText }
$ec = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve]::CreateFromFriendlyName('nistP256'))
if ($NewKey) {
  if (Test-Path $Key) { throw "There is a key already: $Key" }
  if (Test-Path $Public) { throw "$Public is there already. With another key, the versions people have now can't update any more." }
  $word = Read-Word 'A password for the key'; if ($word.Length -lt 12) { throw 'Take at least 12 characters.' }
  if (-not $Password -and $word -cne (Read-Word 'The same again')) { throw "Those weren't the same." }
  $how = [Security.Cryptography.PbeParameters]::new('Aes256Cbc', 'SHA256', 600000)
  [IO.File]::WriteAllText($Key, $ec.ExportEncryptedPkcs8PrivateKeyPem($word, $how)); [IO.File]::WriteAllText($Public, [Convert]::ToBase64String($ec.ExportSubjectPublicKeyInfo()) + "`n")
  "Key: $Key. Keep a copy somewhere else too, and remember its password."; "Commit $Public, that half is for everyone."; exit 0
}
if (-not (Test-Path $Public)) { throw 'There is no key yet. Run release.ps1 -NewKey first.' }
if (-not $Version) { $Version = ([xml](Get-Content "$PSScriptRoot/src/GameChat/GameChat.csproj")).SelectSingleNode('//Version').InnerText }
$With += "-p:Version=$Version", "-p:UpdateKey=$((Get-Content $Public -Raw).Trim())"
# First the key, so a wrong password doesn't cost a whole build.
$ec.ImportFromEncryptedPem([IO.File]::ReadAllText($Key), (Read-Word 'The password of the key'))
if ([Convert]::ToBase64String($ec.ExportSubjectPublicKeyInfo()) -ne (Get-Content $Public -Raw).Trim()) { throw "$Key doesn't belong to $Public" }
if (Test-Path $Out) { Remove-Item "$Out/Timpa-*" -Recurse }; $null = New-Item -ItemType Directory -Force $Out
$names = @{ 'win-x64' = 'Timpa-windows.zip'; 'linux-x64' = 'Timpa-linux.tar.gz'; 'osx-arm64' = 'Timpa-mac-apple-chip.tar.gz'; 'osx-x64' = 'Timpa-mac-intel.tar.gz' }
$made = Join-Path ([IO.Path]::GetTempPath()) "timpa-release-$([guid]::NewGuid().ToString("N"))"
try {
  $For | ForEach-Object -ThrottleLimit 2 -Parallel {
    $f = $_; $to = "$using:made/$f/Timpa"; $extra = $using:With; $names = $using:names
    $o = & "$using:PSScriptRoot/publish.ps1" -For $f -Out $to -Work "$([IO.Path]::GetTempPath())/gamechat-publish-$f-$using:Version" -With $extra; if ($LASTEXITCODE) { throw "$f wasn't built: $o" }
    if ($f -eq 'win-x64') { [IO.Compression.ZipFile]::CreateFromDirectory($to, "$using:Out/$($names[$f])", 'Optimal', $true) } else { Move-Item "$to.tar.gz" "$using:Out/$($names[$f])" }
  }
  $list = "$Version`n" + (-join ($For | ForEach-Object { $i = Get-Item "$Out/$($names[$_])"; "$($i.Name) $($i.Length) $((Get-FileHash $i).Hash.ToLower())`n" }))
  $signature = [Convert]::ToBase64String($ec.SignData([Text.Encoding]::UTF8.GetBytes($list), [Security.Cryptography.HashAlgorithmName]::SHA256))
  [IO.File]::WriteAllText("$Out/Timpa-update.txt", "$signature`n$list")
} finally { if (Test-Path $made) { Remove-Item $made -Recurse -Force } }
"Version $Version is in $Out. All of these files go with release v$Version, also Timpa-update.txt:"; (Get-ChildItem $Out).Name
