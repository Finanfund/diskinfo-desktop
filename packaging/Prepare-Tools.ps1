[CmdletBinding()]
param([string]$SevenZip = "$env:ProgramFiles\7-Zip\7z.exe",
      [string]$Target = (Join-Path $PSScriptRoot '..\build\vendor'))
# Fetch a pinned upstream release. Do not run the Windows installer; extract only five named files.
$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $SevenZip -PathType Leaf)) { throw 'Install 7-Zip or pass -SevenZip with its full path.' }
$Target = [IO.Path]::GetFullPath($Target)
if ((Test-Path -LiteralPath $Target) -and @(Get-ChildItem -LiteralPath $Target -Force).Count) { throw 'Choose an empty vendor directory.' }
New-Item -ItemType Directory -Path $Target -Force | Out-Null
$base='https://github.com/smartmontools/smartmontools/releases/download/RELEASE_7_5'
$installer='smartmontools-7.5.win32-setup.exe'
$source='smartmontools-7.5.tar.gz'
function Assert-Hash($Path,$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) { throw "Unexpected SHA-256 for $(Split-Path $Path -Leaf). Stop here." }
}
foreach ($f in $installer,$source) { Invoke-WebRequest -UseBasicParsing -Uri "$base/$f" -OutFile (Join-Path $Target $f) }
Assert-Hash (Join-Path $Target $installer) '896337FCC253220614CF8CDBD5CF2321C5AA326A37A04160A672A281E6104C70'
Assert-Hash (Join-Path $Target $source) '690B83CA331378DA9EA0D9D61008C4B22DDE391387B9BBAD7F29387F2595F76E'
& $SevenZip x '-y' '-bb0' "-o$Target" (Join-Path $Target $installer) 'bin\smartctl.exe' 'bin\drivedb.h' 'doc\COPYING.txt' 'doc\README.txt' 'doc\smartctl.8.html'
if ($LASTEXITCODE) { throw '7-Zip extraction failed.' }
Assert-Hash (Join-Path $Target 'bin\smartctl.exe') 'B5DB94E5082C042BE44994B7A4FA8F7B5C8E713B2AB1C9A560D8F7A7995EA27D'
Assert-Hash (Join-Path $Target 'bin\drivedb.h') 'DD39C6A520D38895DA61923FE26FE7C9C5EB3F42325F2E4477A06ED7A61966D0'
Write-Output 'Upstream files are ready. They have not been installed or executed.'
