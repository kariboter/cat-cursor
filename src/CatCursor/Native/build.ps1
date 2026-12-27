param(
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $AgilityInclude
)

$ErrorActionPreference = 'Stop'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) {
    throw 'Visual Studio 18 with the x64 C++ tools is required.'
}
$installation = & $vswhere -latest -products '*' -version '[18.0,19.0)' `
    -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if ($LASTEXITCODE -ne 0 -or -not $installation) {
    throw 'Visual Studio 18 with the x64 C++ tools is required.'
}
$vcvars = Join-Path $installation 'VC\Auxiliary\Build\vcvars64.bat'
if (-not (Test-Path -LiteralPath $vcvars -PathType Leaf) -or $vcvars -match '[%"\r\n]') {
    throw 'Could not use the Visual Studio x64 environment script.'
}

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$include = if ($AgilityInclude) {
    $resolved = (Resolve-Path -LiteralPath $AgilityInclude).ProviderPath
    if (-not (Test-Path -LiteralPath (Join-Path $resolved 'd3d12.h') -PathType Leaf)) {
        throw 'AgilityInclude must contain d3d12.h.'
    }
    $resolved
}

$temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$temporary = Join-Path $temporaryRoot ('catcursor-d3d12-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($temporary)
try {
    foreach ($source in 'CatD3D12.cpp', 'Gpu.h', 'Readback.h') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $source) -Destination $temporary
    }
    $batch = @'
@echo off
call "%CAT_D3D12_VCVARS%"
if errorlevel 1 exit /b %errorlevel%
cl.exe /nologo /std:c++20 /EHsc /O2 /MT /W4 /LD /DWIN32_LEAN_AND_MEAN /DNOMINMAX %CAT_D3D12_INCLUDE_ARG% CatD3D12.cpp /Fe:CatD3D12.dll /link /INCREMENTAL:NO d3d12.lib dxgi.lib dxguid.lib
exit /b %errorlevel%
'@
    [IO.File]::WriteAllText((Join-Path $temporary 'build.cmd'), $batch, [Text.Encoding]::ASCII)

    $processInfo = New-Object Diagnostics.ProcessStartInfo
    $processInfo.FileName = Join-Path ([Environment]::SystemDirectory) 'cmd.exe'
    $processInfo.Arguments = '/d /v:off /c build.cmd'
    $processInfo.UseShellExecute = $false
    $processInfo.CreateNoWindow = $true
    $processInfo.RedirectStandardOutput = $true
    $processInfo.RedirectStandardError = $true
    $processInfo.WorkingDirectory = $temporary
    $processInfo.EnvironmentVariables['CAT_D3D12_VCVARS'] = $vcvars
    $processInfo.EnvironmentVariables['CAT_D3D12_INCLUDE_ARG'] = if ($include) { '/I"' + $include + '"' } else { '' }
    $process = [Diagnostics.Process]::Start($processInfo)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        if ($stdout.Result) { Write-Output $stdout.Result.TrimEnd() }
        if ($stderr.Result) { Write-Output $stderr.Result.TrimEnd() }
        if ($process.ExitCode -ne 0) { throw "CatD3D12 native build failed ($($process.ExitCode))." }
    } finally { $process.Dispose() }

    [void][IO.Directory]::CreateDirectory($output)
    Copy-Item -LiteralPath (Join-Path $temporary 'CatD3D12.dll') -Destination (Join-Path $output 'CatD3D12.dll') -Force
} finally {
    $resolvedTemporary = [IO.Path]::GetFullPath($temporary)
    $resolvedParent = [IO.Path]::GetDirectoryName($resolvedTemporary)
    if ($resolvedParent -eq $temporaryRoot.TrimEnd('\') -and [IO.Path]::GetFileName($resolvedTemporary) -match '^catcursor-d3d12-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $resolvedTemporary -Recurse -Force
    }
}
