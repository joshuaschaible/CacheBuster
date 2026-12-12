[CmdletBinding()]
param([switch] $Test, [switch] $Preview, [switch] $RecycleTest,
      [ValidateRange(0,65534)] [int] $BuildNumber = 0)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
function Invoke-Compiler {
    & $csc /nologo /optimize+ /platform:x64 /utf8output /codepage:65001 @args
    if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
}
New-Item -ItemType Directory -Force -Path '.build','dist' | Out-Null
$version = "1.1.$BuildNumber.0"
Set-Content -LiteralPath '.build\Version.cs' -Encoding ascii -Value ('[assembly: System.Reflection.AssemblyVersion("' + $version + '")]')
foreach ($art in 'Orbit','Logo') {
    $asset = if ($art -eq 'Logo') { '.build\CacheBuster.ico' } else { '.build\Orbit.png' }
    if (!(Test-Path -LiteralPath $asset) -or (Get-Item "tools\$art.cs").LastWriteTimeUtc -gt (Get-Item $asset).LastWriteTimeUtc) {
        Invoke-Compiler /r:System.Drawing.dll "/out:.build\$art.exe" "tools\$art.cs"
        & ".\.build\$art.exe" $asset
        if ($LASTEXITCODE -ne 0) { throw "Failed to render $art" }
    }
}
$common = @(
    "/r:$fx\WPF\WindowsBase.dll", "/r:$fx\WPF\PresentationCore.dll", "/r:$fx\WPF\PresentationFramework.dll",
    '/r:System.Xaml.dll', '/r:System.Web.Extensions.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
    '/resource:src\Main.xaml,Main.xaml', '/resource:.build\Orbit.png,Orbit.png',
    '/resource:.build\CacheBuster.ico,CacheBuster.ico', '/win32icon:.build\CacheBuster.ico',
    '/win32manifest:src\app.manifest', '.build\Version.cs', 'src\*.cs'
)
Invoke-Compiler /target:winexe /main:CacheBuster.Program /out:dist\CacheBuster.exe @common
Write-Output "Built $PSScriptRoot\dist\CacheBuster.exe ($version)"
if ($Test -or $Preview -or $RecycleTest) {
    Invoke-Compiler /target:exe /r:Microsoft.CSharp.dll /main:CacheBuster.Tests /out:.build\Tests.exe @common 'tests\*.cs'
    if ($Test) {
        & '.\.build\Tests.exe'
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
    if ($RecycleTest) {
        & '.\.build\Tests.exe' recycle
        if ($LASTEXITCODE -ne 0) { throw 'Recycle Bin test failed.' }
    }
    if ($Preview) {
        & '.\.build\Tests.exe' preview
        if ($LASTEXITCODE -ne 0) { throw 'Preview failed.' }
    }
}
