param(
    [string]$BuildDirectory = (Join-Path $PSScriptRoot '.build'),
    [string]$OutputDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'binary'),
    [string]$NativeDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'binary\native')
)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework C# compiler was not found.' }
New-Item -ItemType Directory -Path $BuildDirectory -Force | Out-Null
$BuildDirectory = (Resolve-Path -LiteralPath $BuildDirectory).Path
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$OutputDirectory = (Resolve-Path -LiteralPath $OutputDirectory).Path
$sourceDirectory = Join-Path $PSScriptRoot 'src'
$sources = @('Protocol.cs','Native.cs','UsbController.cs','XboxOutput.cs','Settings.cs','Profiles.cs','ProfileEditor.cs','Localization.cs','Remapping.cs','AppPrivileges.cs','Startup.cs','SteamCompatibility.cs','SteamClient.cs','Ui.cs','BindingEditor.cs','BridgeService.cs','TrayApp.cs') | ForEach-Object { Join-Path $sourceDirectory $_ }
$references = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Runtime.Serialization.dll','/r:System.Xml.dll','/r:System.Xml.Linq.dll','/r:Microsoft.CSharp.dll','/r:System.Xaml.dll')
$wpfDirectory = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$references += @('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll','WindowsFormsIntegration.dll') | ForEach-Object { '/r:' + (Join-Path $wpfDirectory $_) }
$common = @('/nologo','/platform:x64','/optimize+','/codepage:65001') + $references + @('/resource:' + (Join-Path $sourceDirectory 'View.xaml') + ',Switch2XInput.View.xaml')
$common += '/resource:' + (Join-Path $PSScriptRoot 'locales\en-US.json') + ',Switch2XInput.Locale.en-US.json'
foreach ($destination in @($BuildDirectory,$OutputDirectory) | Select-Object -Unique) {
    $localeDestination = Join-Path $destination 'locales'
    if ([IO.Path]::GetFullPath($localeDestination) -ne [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'locales'))) {
        New-Item -ItemType Directory -Path $localeDestination -Force | Out-Null
        Copy-Item -Path (Join-Path $PSScriptRoot 'locales\*') -Destination $localeDestination -Force
    }
}
$generator = Join-Path $BuildDirectory 'IconGenerator.exe'
& $compiler @common /target:winexe ('/out:' + $generator) @sources
if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
$assets = Join-Path $PSScriptRoot 'assets'
New-Item -ItemType Directory -Path $assets -Force | Out-Null
$iconPath = Join-Path $assets 'app.ico'
Start-Process -FilePath $generator -ArgumentList @('--export-icon',('"' + $iconPath + '"')) -WindowStyle Hidden -Wait
if (-not (Test-Path -LiteralPath $iconPath)) { throw 'Icon generation failed.' }
$executable = Join-Path $OutputDirectory 'Switch2XInputTray.exe'
& $compiler @common /target:winexe ('/win32manifest:' + (Join-Path $sourceDirectory 'app.manifest')) ('/win32icon:' + $iconPath) ('/out:' + $executable) @sources
if ($LASTEXITCODE -ne 0) { throw 'Application compilation failed.' }
$testSource = Join-Path $sourceDirectory 'Tests.cs'
if (Test-Path -LiteralPath $testSource) {
    $testExe = Join-Path $BuildDirectory 'ProtocolTests.exe'
    & $compiler @common /target:exe /main:Switch2XInput.Tests ('/out:' + $testExe) @sources $testSource (Join-Path $sourceDirectory 'StartupTests.cs') (Join-Path $sourceDirectory 'UiTests.cs') (Join-Path $sourceDirectory 'SteamCompatibilityTests.cs') (Join-Path $sourceDirectory 'LocalizationTests.cs') (Join-Path $sourceDirectory 'ProfileTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw 'C# tests failed.' }
}
# Keep the build output runnable when a custom destination is used.
function Copy-RuntimeFile([string]$From, [string]$To) {
    if ([IO.Path]::GetFullPath($From) -eq [IO.Path]::GetFullPath($To)) { return }
    New-Item -ItemType Directory -Path (Split-Path $To -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $From -Destination $To -Force
}
Copy-RuntimeFile (Join-Path $PSScriptRoot 'Switch2XInputTray.exe.config') (Join-Path $OutputDirectory 'Switch2XInputTray.exe.config')
Copy-RuntimeFile (Join-Path $PSScriptRoot 'README-runtime.txt') (Join-Path $OutputDirectory 'README.txt')
Copy-RuntimeFile (Join-Path $PSScriptRoot 'LICENSE.txt') (Join-Path $OutputDirectory 'LICENSE.txt')
Copy-RuntimeFile (Join-Path $PSScriptRoot 'dependencies.json') (Join-Path $OutputDirectory 'dependencies.json')
foreach ($license in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'licenses') -File -Recurse) {
    $relative = $license.FullName.Substring((Join-Path $PSScriptRoot 'licenses').Length + 1)
    Copy-RuntimeFile $license.FullName (Join-Path (Join-Path $OutputDirectory 'licenses') $relative)
}
foreach ($dependency in Get-Content -LiteralPath (Join-Path $PSScriptRoot 'dependencies.json') -Raw | ConvertFrom-Json) {
    $nativeFile = Join-Path $NativeDirectory $dependency.file
    if (-not (Test-Path -LiteralPath $nativeFile)) {
        throw ('Runtime DLL not found: ' + $nativeFile + '. Extract the binary release and set -NativeDirectory to its native folder.')
    }
    if ((Get-FileHash -LiteralPath $nativeFile -Algorithm SHA256).Hash -ne $dependency.sha256) { throw ('Runtime DLL hash mismatch: ' + $dependency.file) }
    Copy-RuntimeFile $nativeFile (Join-Path (Join-Path $OutputDirectory 'native') $dependency.file)
}
Write-Output ('Built: ' + $executable)
