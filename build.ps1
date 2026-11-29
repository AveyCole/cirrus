$ErrorActionPreference = "Stop"

$roslyn = "C:\Program Files (x86)\Microsoft Visual Studio\2017\Community\MSBuild\15.0\Bin\Roslyn\csc.exe"
$netCsc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$csc = if (Test-Path $roslyn) { $roslyn } else { $netCsc }
Write-Host "Using compiler: $csc"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$icoTool = Join-Path $root "MakeIcon.exe"
$icoPath = Join-Path $root "Cirrus.ico"
$outExe  = Join-Path $root "Cirrus.exe"
$rootExe = Join-Path (Split-Path -Parent $root) "Cirrus.exe"

& $csc /nologo /optimize+ /target:exe /out:$icoTool /r:System.Drawing.dll (Join-Path $root "MakeIcon.cs")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $icoTool $icoPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Remove-Item $icoTool -Force -ErrorAction SilentlyContinue

& $csc /nologo /optimize+ /platform:x64 /target:winexe /win32icon:$icoPath `
    /out:$outExe `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Net.Http.dll `
    /r:System.Web.Extensions.dll `
    /r:System.Device.dll `
    (Join-Path $root "WeatherModels.cs") `
    (Join-Path $root "SettingsStore.cs") `
    (Join-Path $root "WeatherService.cs") `
    (Join-Path $root "WeatherSceneRenderer.cs") `
    (Join-Path $root "WeatherSoundEngine.cs") `
    (Join-Path $root "WeatherIcons.cs") `
    (Join-Path $root "MainForm.cs") `
    (Join-Path $root "Program.cs")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Copy-Item $outExe $rootExe -Force
Write-Host "Built: $outExe ($([Math]::Round((Get-Item $outExe).Length / 1KB, 1)) KB)"
Write-Host "Copied: $rootExe"
