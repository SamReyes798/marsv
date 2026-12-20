param([switch]$Test, [switch]$BrowserTest)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$out = Join-Path $PSScriptRoot 'output'
[void][IO.Directory]::CreateDirectory($out)
$compiler = Join-Path $fx 'csc.exe'
$flags = @('/nologo','/optimize+','/platform:x64','/codepage:65001','/warn:4','/win32icon:Desktop/MarsV.ico',"/lib:$fx","/lib:$fx\WPF",
  '/r:System.dll,System.Core.dll,System.Xaml.dll,PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll',
  '/r:System.Security.dll,System.Drawing.dll,System.Windows.Forms.dll,System.ServiceProcess.dll,System.Web.Extensions.dll,Microsoft.CSharp.dll,System.Management.dll',
  '/r:UIAutomationClient.dll,UIAutomationTypes.dll',
  '/r:System.Runtime.dll,System.Runtime.InteropServices.WindowsRuntime.dll',
  "/r:$env:WINDIR\System32\WinMetadata\Windows.Media.winmd",
  "/r:$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd")
$flags += "/resource:$PSScriptRoot\LICENSE,LICENSE"
$files = @(Get-ChildItem -Path 'Core/*.cs','Host/*.cs','Desktop/*.cs' | ForEach-Object { $_.FullName })
Get-ChildItem 'Desktop/*.xaml' | ForEach-Object { $flags += "/resource:$($_.FullName),$($_.Name)" }
& $compiler @flags /target:winexe /main:MarsV.Entry "/out:$out\MarsV.exe" @files
if ($LASTEXITCODE -ne 0) {throw 'Application build failed'}
Write-Output "Built $out\MarsV.exe"
if ($Test) {
    $tests = @(Get-ChildItem -Path 'Tests/*.cs' | ForEach-Object { $_.FullName })
    & $compiler @flags /target:exe /main:MarsV.Suite "/out:$out\Checks.exe" @files @tests
    if ($LASTEXITCODE -ne 0) {throw 'Test build failed'}
    & "$out\Checks.exe" $out
    if ($LASTEXITCODE -ne 0) {throw 'Test failure'}
}
if ($BrowserTest) {
    & $compiler @flags /target:exe /main:MarsV.BrowserSmoke "/out:$out\BrowserSmoke.exe" @files "$PSScriptRoot\Tests\BrowserSmoke.cs"
    if ($LASTEXITCODE -ne 0) {throw 'Browser test build failed'}
    $targets = @("$env:ProgramFiles\Google\Chrome\Application\chrome.exe", "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe")
    & "$out\BrowserSmoke.exe" @targets
    if ($LASTEXITCODE -ne 0) {throw 'Browser smoke test failed'}
}
