param([switch]$Test, [string]$OutputDirectory = 'dist')
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '需要 Windows 的 .NET Framework 4.x 编译器。' }
$dist = if ([System.IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory } else { Join-Path $projectRoot $OutputDirectory }
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$references = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Runtime.Serialization.dll','System.Xml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','System.Xaml.dll')
# System.Xaml is stored alongside mscorlib on some Windows versions.
$referenceArgs = foreach ($reference in $references) {
    $resolved = Join-Path $framework $reference
    if (-not (Test-Path -LiteralPath $resolved)) { $resolved = Join-Path $framework (Split-Path $reference -Leaf) }
    '/reference:' + $resolved
}
$sources = Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src') -Filter *.cs | ForEach-Object FullName
$output = Join-Path $dist '随记.exe'
$icon = Join-Path $projectRoot 'assets\suiji.ico'
$options = @('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001',('/out:' + $output),('/win32manifest:' + (Join-Path $projectRoot 'src\app.manifest')),('/resource:' + (Join-Path $projectRoot 'src\MainWindow.xaml') + ',Suiji.MainWindow.xaml'))
if (Test-Path -LiteralPath $icon) { $options += '/win32icon:' + $icon; $options += '/resource:' + $icon + ',Suiji.AppIcon.ico' }
& $compiler @options @referenceArgs @sources
if ($LASTEXITCODE -ne 0) { throw '编译失败。' }
Copy-Item -LiteralPath (Join-Path $projectRoot 'src\Suiji.exe.config') -Destination ($output + '.config') -Force
Write-Host ('已构建：' + $output)
if ($Test) {
    $testRoot = Join-Path $projectRoot 'artifacts\tests'
    $process = Start-Process -FilePath $output -ArgumentList @('--self-test', ('"' + $testRoot + '"')) -WindowStyle Hidden -Wait -PassThru
    if (Test-Path -LiteralPath (Join-Path $testRoot 'results.txt')) { Get-Content -LiteralPath (Join-Path $testRoot 'results.txt') -Encoding UTF8 }
    if ($process.ExitCode -ne 0) { throw '自动测试失败。' }
    $startupRoot = Join-Path $projectRoot 'artifacts\startup'
    $startupProcess = Start-Process -FilePath $output -ArgumentList @('--startup-test', ('"' + $startupRoot + '"')) -WindowStyle Hidden -Wait -PassThru
    if (Test-Path -LiteralPath (Join-Path $startupRoot 'results.txt')) { Get-Content -LiteralPath (Join-Path $startupRoot 'results.txt') -Encoding UTF8 }
    if ($startupProcess.ExitCode -ne 0) { throw '启动设置测试失败。' }
}
