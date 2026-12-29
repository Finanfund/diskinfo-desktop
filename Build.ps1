[CmdletBinding()]
param([switch]$Test,[switch]$Demo,[switch]$StageOnly)
# All outputs stay under build/. This script never launches the monitor or queries a disk.
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (!(Test-Path -LiteralPath $vswhere)) { throw 'Install Visual Studio Build Tools with MSBuild and Roslyn first.' }
    $compiler = & $vswhere -latest -products '*' -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
    if (!$compiler) { throw 'Roslyn C# compiler was not found.' }
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $flags = @('/nologo','/optimize+','/deterministic+','/debug-','/platform:x64','/langversion:7.3','/codepage:65001','/warnaserror+','/utf8output','/noconfig','/nostdlib+',"/pathmap:$PSScriptRoot=srcroot")
    foreach($ref in 'mscorlib','System','System.Core','System.Xml','System.Drawing','System.Management','System.Windows.Forms','System.Web.Extensions','System.Xaml','System.Numerics','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework') {
        $flags += "/reference:$fx\$ref.dll"
    }
    $flags += @('/win32manifest:src\app.manifest', '/win32icon:src\DiskInfo.ico', '/resource:src\Main.xaml,Main.xaml')
    $src = (Get-ChildItem -LiteralPath 'src' -Filter '*.cs' -File | Sort-Object Name).FullName
    New-Item -ItemType Directory -Force -Path build | Out-Null
    if ($Test) {
        $tests = (Get-ChildItem -LiteralPath tests -Filter '*.cs' -File | Sort-Object Name).FullName
        & $compiler @flags /target:exe /main:DiskInfo.Tests /out:build\Tests.exe @src @tests
        if ($LASTEXITCODE) { throw 'Fixture test build failed.' }
        & .\build\Tests.exe
        if ($LASTEXITCODE) { throw 'Fixture tests failed.' }
    }
    if ($Demo) {
        & $compiler @flags /target:exe /main:DiskInfo.DemoSession /out:build\Demo.exe @src demo\Demo.cs
        if ($LASTEXITCODE) { throw 'Demo harness build failed.' }
    }
    & $compiler @flags /target:winexe /main:DiskInfo.Program /out:build\DiskInfo.exe @src
    if ($LASTEXITCODE) { throw 'Application build failed.' }
    Write-Output 'build\DiskInfo.exe is ready; no running application was changed.'
} finally {
    Pop-Location
}
