# Builds DiscordRTXVSR-Setup.exe with the C# compiler that is part of Windows. Nothing has to be installed.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$plugin = [IO.File]::ReadAllText("$PSScriptRoot\DiscordRTXVSR.plugin.js")
$patch = [regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\src\patch.js"), 'try\{.*\}').Value
if (-not $plugin.Contains($patch)) { throw 'The patch in DiscordRTXVSR.plugin.js differs from src/patch.js' }

$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$languages = Get-ChildItem lang\*.json | ForEach-Object { "/resource:lang\$($_.Name),lang.$($_.Name)" }
$framegen = Get-ChildItem framegen -Recurse -File | Where-Object Name -notin 'status.json', 'config.json' | ForEach-Object {
    $name = $_.FullName.Substring($PSScriptRoot.Length + 1).Replace('\', '/'); "/resource:$($_.FullName),$name" }
& "$net\csc.exe" /nologo /nowarn:649 /target:winexe /platform:anycpu /optimize /codepage:65001 /out:DiscordRTXVSR-Setup.exe `
    $languages $framegen /win32manifest:src\app.manifest /win32icon:src\app.ico `
    /resource:src\patch.js,patch.js /resource:src\loader.js,loader.js /resource:src\Window.xaml,Window.xaml `
    /resource:src\Styles.xaml,Styles.xaml /resource:src\Setup.xaml,Setup.xaml `
    /r:"$net\WPF\PresentationFramework.dll" /r:"$net\WPF\PresentationCore.dll" /r:"$net\WPF\WindowsBase.dll" `
    /r:Microsoft.CSharp.dll /r:System.Core.dll /r:System.Xaml.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll src\*.cs
if ($LASTEXITCODE) { throw 'Build failed' }
