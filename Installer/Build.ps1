param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts'),
    [switch]$UseInstalledRuntime
)

$ErrorActionPreference = 'Stop'
$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$projectPath = Join-Path $projectRoot 'LapTab.csproj'
$iconPath = Join-Path $projectRoot 'Assets\LapTab.ico'
$version = ([xml](Get-Content -LiteralPath $projectPath -Raw)).Project.PropertyGroup.Version
$setupOutput = [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetFullPath($OutputDirectory)).FullName
$setupStage = [System.IO.Directory]::CreateTempSubdirectory('LapTab-setup-').FullName
$setupFramework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$setupRuntime = if ($UseInstalledRuntime) { 'false' } else { 'true' }

try {
    $publishDirectory = Join-Path $setupStage 'publish'
    dotnet publish $projectPath -c Release -r win-x64 --self-contained $setupRuntime -p:DebugType=None -o $publishDirectory
    if ($LASTEXITCODE -ne 0) { throw 'LapTab could not be published.' }

    $payload = Join-Path $setupStage 'LapTab.Portable.zip'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($publishDirectory, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    $installerName = if ($UseInstalledRuntime) { "LapTab-Setup-$version-DotNet8.exe" } else { "LapTab-Setup-$version-win-x64.exe" }
    $installer = Join-Path $setupOutput $installerName
    $setupReferences = @('System.Windows.Forms.dll', 'System.IO.Compression.dll') |
        ForEach-Object { '/reference:' + (Join-Path $setupFramework $_) }
    & (Join-Path $setupFramework 'csc.exe') /nologo /target:winexe /platform:x64 /optimize+ "/out:$installer" "/win32icon:$iconPath" "/resource:$payload,LapTab.Portable.zip" @setupReferences (Join-Path $PSScriptRoot 'Program.cs')
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $installer -PathType Leaf)) { throw 'LapTab Setup could not be built.' }
    Get-Item -LiteralPath $installer
}
finally {
    $temporary = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    $resolved = [System.IO.Path]::GetFullPath($setupStage)
    if ($resolved.StartsWith($temporary, [StringComparison]::OrdinalIgnoreCase) -and [System.IO.Path]::GetFileName($resolved).StartsWith('LapTab-setup-', [StringComparison]::Ordinal)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
