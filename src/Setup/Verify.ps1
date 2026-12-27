# Run after Build.ps1 -TestEdition on an interactive Windows desktop.
[CmdletBinding()]
param([string]$OutputDirectory = "$PSScriptRoot\..\..\build\setup-release")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$wizard = Join-Path $OutputDirectory 'validation\Cat Cursor Setup.exe'
$base = Join-Path ([IO.Path]::GetTempPath()) 'CatCursor-Setup-Validation'
$target = Join-Path $base 'Local\Programs\Cat Cursor'
$registry = 'HKCU:\Software\CatCursor-Setup-Validation\Uninstall'
$startup = Join-Path $base 'Startup\Cat Cursor.lnk'
$exe = Join-Path $target 'Cat Cursor.exe'

function Get-WizardControl([string]$Id) {
    $window.FindFirst([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $Id))
}
function Invoke-WizardButton([string]$Id) {
    (Get-WizardControl $Id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Switch-WizardOption([string]$Id) {
    (Get-WizardControl $Id).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
}
function Invoke-Wizard([string]$Path, [switch]$EnableStartup, [switch]$ExpectFailure) {
    $process = Start-Process -FilePath $Path -WindowStyle Hidden -PassThru
    try {
        $limit = [datetime]::UtcNow.AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 200
            $process.Refresh()
            if ($process.HasExited -or [datetime]::UtcNow -gt $limit) { throw 'No installer window' }
        } until ($process.MainWindowHandle -ne 0)
        $window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        if ((Get-WizardControl Location).Current.Name -ne $target) {
            throw 'Unexpected installation folder. Is this a test build?'
        }
        if ($Path -eq $wizard) { Switch-WizardOption Launch }
        if ($EnableStartup) { Switch-WizardOption Login }
        Invoke-WizardButton Proceed
        $limit = [datetime]::UtcNow.AddSeconds(60)
        do {
            Start-Sleep -Milliseconds 300
            if ([datetime]::UtcNow -gt $limit) { throw 'Installer operation timed out' }
        } until ((Get-WizardControl Proceed).Current.IsEnabled)
        $message = Get-WizardControl Message
        $failed = [bool](Get-WizardControl Back)
        if ($failed -ne [bool]$ExpectFailure) { throw "Unexpected result $($message.Current.Name)" }
        Invoke-WizardButton CloseButton
        if (!$process.WaitForExit(5000)) { throw 'Window did not close' }
    } finally {
        if (!$process.HasExited) { $null = $process.CloseMainWindow() }
        $process.Dispose()
    }
}

if ((Test-Path $target) -or (Test-Path $registry)) { throw 'Test installation already exists' }
Invoke-Wizard $wizard -EnableStartup
if ((Get-ItemPropertyValue $registry InstallLocation) -ne $target) { throw 'Registration failed' }
$link = (New-Object -ComObject WScript.Shell).CreateShortcut($startup)
if ($link.TargetPath -ne $exe -or $link.Arguments -ne '--background') { throw 'Invalid startup link' }
$hash = (Get-FileHash $exe).Hash
[IO.File]::WriteAllText($exe, 'repair')
$lock = [IO.File]::Open("$target\Cat Cursor.pri", 'Open', 'Read', 'None')
try { Invoke-Wizard $wizard -ExpectFailure } finally { $lock.Dispose() }
if ([IO.File]::ReadAllText($exe) -ne 'repair') { throw 'Rollback failed' }
Invoke-Wizard $wizard
if ((Get-FileHash $exe).Hash -ne $hash) { throw 'Repair failed' }
if (!(Test-Path $startup)) { throw 'Startup preference lost' }

# Recreate the registered layout used by the first setup in the isolated test tree.
$legacy = Join-Path $base 'Downloads\Cat-Cursor-Windows'
$basePath = (Resolve-Path -LiteralPath $base).Path
$null = New-Item -ItemType Directory -Force -Path (Split-Path $legacy)
if ((Test-Path $legacy) -or (Resolve-Path -LiteralPath $target).Path -ne "$basePath\Local\Programs\Cat Cursor" -or
    (Resolve-Path -LiteralPath (Split-Path $legacy)).Path -ne "$basePath\Downloads") { throw 'Unexpected test paths' }
foreach ($dir in 'Local','Local\Programs','Local\Programs\Cat Cursor','Downloads') {
    if ((Get-Item -LiteralPath (Join-Path $basePath $dir)).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Unexpected test directory link'
    }
}
Move-Item -LiteralPath $target -Destination $legacy
Set-ItemProperty $registry InstallLocation $legacy
Set-ItemProperty $registry UninstallString ('"' + $legacy + '\Uninstall Cat Cursor.exe"')
$shell = New-Object -ComObject WScript.Shell
foreach ($path in $startup, "$base\Programs\Cat Cursor.lnk") {
    $oldLink = $shell.CreateShortcut($path)
    $oldLink.TargetPath = "$legacy\Cat Cursor.exe"
    $oldLink.WorkingDirectory = $legacy
    $oldLink.Save()
}
$fixture = "$PSScriptRoot\..\..\build\setup-work\validation\previous"
Copy-Item -LiteralPath "$fixture\Cat Cursor.exe","$fixture\obsolete.dat","$fixture\bin\Uninstall Cat Cursor.exe" -Destination $legacy -Force
$oldHash = (Get-FileHash "$legacy\Cat Cursor.exe").Hash
if ($oldHash -eq $hash) { throw 'Migration requires distinct versions' }
$note = Join-Path $legacy 'unrelated.txt'
[IO.File]::WriteAllText($note, 'keep')
$lock = [IO.File]::Open("$legacy\Cat Cursor.pri", 'Open', 'Read', 'None')
try { Invoke-Wizard $wizard -ExpectFailure } finally { $lock.Dispose() }
if ((Test-Path $target) -or (Get-ItemPropertyValue $registry InstallLocation) -ne $legacy -or
    (Get-FileHash "$legacy\Cat Cursor.exe").Hash -ne $oldHash) { throw 'Migration rollback failed' }
Invoke-Wizard $wizard
if ((Get-ItemPropertyValue $registry InstallLocation) -ne $target -or (Get-FileHash $exe).Hash -ne $hash -or
    $shell.CreateShortcut($startup).TargetPath -ne $exe -or [IO.File]::ReadAllText($note) -ne 'keep') {
    throw 'Migration failed'
}
Remove-Item -LiteralPath $note
[IO.Directory]::Delete($legacy, $false)
$marker = Join-Path $target ([guid]::NewGuid().ToString('N') + '.txt')
[IO.File]::WriteAllText($marker, 'preserve')
Invoke-Wizard "$target\Uninstall Cat Cursor.exe"
if ((Test-Path $registry) -or (Test-Path $exe) -or (Test-Path $startup)) { throw 'Incomplete removal' }
if ([IO.File]::ReadAllText($marker) -ne 'preserve') { throw 'Unowned file was changed' }
Remove-Item -LiteralPath $marker
[IO.Directory]::Delete($target, $false)
'Install, startup, rollback, repair, migration, removal and file preservation passed.'
