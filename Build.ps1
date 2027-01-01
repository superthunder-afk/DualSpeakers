$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $compiler = Join-Path $fx 'csc.exe'
    if (!(Test-Path $compiler)) { throw 'Install the 64-bit .NET Framework 4.8 runtime.' }
    $refs = 'WindowsBase','PresentationCore','PresentationFramework' |
        ForEach-Object { "/r:$fx\WPF\$_.dll" }
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /win32icon:Speakers.ico /resource:Panel.xaml,Panel.xaml /r:System.Xaml.dll /r:System.Web.Extensions.dll $refs /out:DualSpeakers.exe Core.cs Speakers.cs Engine.cs Calibration.cs App.cs Updates.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    Write-Output "Built $PSScriptRoot\DualSpeakers.exe"
} finally {
    Pop-Location
}
