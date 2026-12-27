[CmdletBinding()]
param(
    [string]$PublishDirectory,
    [string]$OutputDirectory = "$PSScriptRoot\..\..\build\setup-release",
    [string]$SigningThumbprint,
    [uri]$TimestampUrl,
    [switch]$TestEdition
)
$ErrorActionPreference = 'Stop'
if ($TestEdition) { $OutputDirectory = Join-Path $OutputDirectory 'validation' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$bundle = Join-Path $PSScriptRoot '..\..\build\setup-work'
if ($TestEdition) { $bundle = Join-Path $bundle 'validation' }
$bundle = [IO.Path]::GetFullPath($bundle)
$null = New-Item -ItemType Directory -Force -Path $OutputDirectory
$null = New-Item -ItemType Directory -Force -Path $bundle
if (!$PublishDirectory) {
    $PublishDirectory = Join-Path $bundle ('publish-' + [guid]::NewGuid().ToString('N'))
    & dotnet publish "$PSScriptRoot\..\CatCursor\CatCursor.WinUI.csproj" -c Release -r win-x64 -p:Platform=x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $PublishDirectory
    if ($LASTEXITCODE) { throw 'WinUI publish failed' }
}
$PublishDirectory = (Resolve-Path -LiteralPath $PublishDirectory).Path
if ($OutputDirectory.StartsWith($PublishDirectory + '\', [StringComparison]::OrdinalIgnoreCase) -or $OutputDirectory -eq $PublishDirectory) {
    throw 'Keep setup output outside the publish directory'
}
function Build-Wizard([bool]$RemoveOnly, [string]$Destination) {
    & dotnet build "$PSScriptRoot\CatCursor.Setup.csproj" -c Release -t:Rebuild -o $Destination "-p:IntermediateOutputPath=obj\Release\wizard-$($TestEdition.IsPresent)-$RemoveOnly/" "-p:Bundle=$bundle" "-p:TestEdition=$($TestEdition.IsPresent)" "-p:RemoveOnly=$RemoveOnly" --verbosity quiet
    if ($LASTEXITCODE) { throw 'Installer build failed' }
}
function Sign-Artifact([string]$Path) {
    if (!$SigningThumbprint) { return }
    if ($TestEdition) { throw 'Signing is only available for release builds' }
    $arguments = @('sign','/sha1',$SigningThumbprint,'/fd','SHA256')
    if ($TimestampUrl) { $arguments += @('/tr',$TimestampUrl.AbsoluteUri,'/td','SHA256') }
    & signtool.exe @arguments $Path
    if ($LASTEXITCODE) { throw "Signing failed for $Path" }
    & signtool.exe verify /pa $Path
    if ($LASTEXITCODE) { throw "Signature verification failed for $Path" }
}
$files = [ordered]@{}
foreach ($item in Get-ChildItem -LiteralPath $PublishDirectory -Recurse -File) {
    $name = $item.FullName.Substring($PublishDirectory.Length + 1)
    if ($name -eq 'CatCursor.WinUI.exe') { $name = 'Cat Cursor.exe' }
    $files.Add($name, $item.FullName)
}
$files.Add('Cat Cursor.pri', $files['CatCursor.WinUI.pri'])
if ($SigningThumbprint) {
    $null = New-Item "$bundle\signed" -ItemType Directory -Force
    foreach ($name in 'Cat Cursor.exe','CatCursor.WinUI.dll','CatD3D12.dll') {
        $path = Join-Path "$bundle\signed" $name
        Copy-Item -LiteralPath $files[$name] -Destination $path -Force
        Sign-Artifact $path
        $files[$name] = $path
    }
}
$entries = foreach ($name in $files.Keys) {
    (Get-FileHash -LiteralPath $files[$name] -Algorithm SHA256).Hash + ' ' + $name
}
[IO.File]::WriteAllLines("$bundle\files.txt", [string[]]$entries)
Build-Wizard $true "$bundle\remove"
$remover = "$bundle\remove\Uninstall Cat Cursor.exe"
if ([Reflection.AssemblyName]::GetAssemblyName($remover).Version -ne [Reflection.AssemblyName]::GetAssemblyName($files['CatCursor.WinUI.dll']).Version) {
    throw 'Version mismatch between setup and WinUI application'
}
Sign-Artifact $remover
[IO.File]::WriteAllText("$bundle\remove.sha256", (Get-FileHash -LiteralPath $remover).Hash)
$files.Add('Uninstall Cat Cursor.exe', $remover)
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$stream = [IO.File]::Create("$bundle\app.zip")
try {
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $files.Keys) {
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $files[$name], $name.Replace('\','/'))
        }
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }
Build-Wizard $false "$bundle\setup"
Sign-Artifact "$bundle\setup\Cat Cursor Setup.exe"
Copy-Item -LiteralPath "$bundle\setup\Cat Cursor Setup.exe" -Destination $OutputDirectory -Force
Get-Item -LiteralPath "$OutputDirectory\Cat Cursor Setup.exe" | Select-Object FullName,Length

if ($TestEdition) {
    # Old release fixture with a different apphost and one obsolete file.
    $fixture = Join-Path $bundle 'previous'
    $null = New-Item $fixture -ItemType Directory -Force
    [IO.File]::WriteAllText("$fixture\Cat Cursor.exe", 'earlier test apphost')
    [IO.File]::WriteAllText("$fixture\obsolete.dat", 'old data')
    $prior = @($entries | Where-Object { $_.Substring(65) -ne 'Cat Cursor.exe' })
    foreach ($name in 'Cat Cursor.exe','obsolete.dat') {
        $prior += (Get-FileHash -LiteralPath "$fixture\$name").Hash + ' ' + $name
    }
    [IO.File]::WriteAllLines("$fixture\files.txt", [string[]]$prior)
    & dotnet build "$PSScriptRoot\CatCursor.Setup.csproj" -c Release -t:Rebuild -o "$fixture\bin" "-p:IntermediateOutputPath=obj\Release\fixture/" "-p:Bundle=$fixture" -p:Version=1.5.0 -p:TestEdition=true -p:RemoveOnly=true --verbosity quiet
    if ($LASTEXITCODE) { throw 'Legacy manifest fixture failed' }
}
