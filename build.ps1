[CmdletBinding()]
param(
    [switch] $Test,
    [switch] $UiTest,
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not [Environment]::Is64BitOperatingSystem -or $env:OS -ne 'Windows_NT') {
    throw 'DisplayKeep requires 64-bit Windows.'
}
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$msbuild = Join-Path $framework 'MSBuild.exe'
foreach ($path in @($msbuild, "$framework\csc.exe", "$framework\WPF\PresentationCore.dll")) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing .NET Framework component: $path"
    }
}

$target = if ($UiTest) { 'UiTest' } elseif ($Test) { 'Test' } else { 'Build' }
& $msbuild "$PSScriptRoot\DisplayKeep.csproj" /nologo /v:normal "/t:$target" /p:Platform=x64 "/p:Configuration=$Configuration"
if ($LASTEXITCODE -ne 0) { throw "MSBuild target $target failed." }
Get-FileHash -LiteralPath "$PSScriptRoot\bin\$Configuration\DisplayKeep.exe" -Algorithm SHA256
