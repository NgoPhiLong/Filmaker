$script:LAClassId = '{96B74154-EB35-44D5-A696-B3A4B3BE38C2}'
$script:LAProgId = 'LongAnimation.PowerPointAddIn'
$script:LAOwner = 'NgoPhiLong.Filmaker.PowerPointAddIn.v1'
$script:LAOwnerValue = 'LongAnimationOwner'
$script:LAClassPath = "HKCU:\Software\Classes\CLSID\$script:LAClassId"
$script:LAProgPath = "HKCU:\Software\Classes\$script:LAProgId"
$script:LAOfficePath = "HKCU:\Software\Microsoft\Office\PowerPoint\Addins\$script:LAProgId"
$script:LAReleaseRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'LongAnimation\PowerPointAddIn\releases'

function Assert-LAEnvironment {
    if (-not [Environment]::Is64BitOperatingSystem -or -not [Environment]::Is64BitProcess) {
        throw 'Use 64-bit PowerShell on 64-bit Windows.'
    }
}

function Assert-LAPowerPointClosed {
    if (Get-Process -Name POWERPNT -ErrorAction SilentlyContinue) {
        throw 'Close all PowerPoint windows before installing or uninstalling. No process was closed.'
    }
}

function Test-LAX64Executable([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    $reader = New-Object IO.BinaryReader($stream)
    try {
        if ($stream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5A4D) { return $false }
        $stream.Position = 0x3C
        $offset = $reader.ReadInt32()
        if ($offset -lt 0 -or $offset -gt $stream.Length - 6) { return $false }
        $stream.Position = $offset
        return $reader.ReadUInt32() -eq 0x4550 -and $reader.ReadUInt16() -eq 0x8664
    }
    finally { $reader.Dispose() }
}

function Get-LAPowerPointPath([string]$RequestedPath) {
    $candidates = New-Object 'System.Collections.Generic.List[string]'
    if (-not [string]::IsNullOrWhiteSpace($RequestedPath)) {
        $candidates.Add($RequestedPath)
    }
    else {
        foreach ($key in @(
            'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\POWERPNT.EXE',
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\POWERPNT.EXE',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\POWERPNT.EXE'
        )) {
            if (Test-Path -LiteralPath $key) {
                $value = (Get-Item -LiteralPath $key).GetValue('')
                if ($value -is [string] -and $value.Trim()) { $candidates.Add($value.Trim().Trim('"')) }
            }
        }
        foreach ($key in @(
            'HKLM:\SOFTWARE\Microsoft\Office\16.0\PowerPoint\InstallRoot',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Office\16.0\PowerPoint\InstallRoot'
        )) {
            if (Test-Path -LiteralPath $key) {
                $value = (Get-Item -LiteralPath $key).GetValue('Path')
                if ($value -is [string] -and $value.Trim()) { $candidates.Add((Join-Path $value 'POWERPNT.EXE')) }
            }
        }
        $command = Get-Command POWERPNT.EXE -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -ne $command) { $candidates.Add($command.Source) }
    }

    foreach ($candidate in $candidates) {
        $path = [Environment]::ExpandEnvironmentVariables($candidate)
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            if (-not (Test-LAX64Executable $path)) { throw "PowerPoint is not x64: $path" }
            return [IO.Path]::GetFullPath($path)
        }
    }
    throw 'PowerPoint was not found. Pass -PowerPointExePath with the path to POWERPNT.EXE.'
}

function Get-LADotnetPath {
    $path = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        $command = Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $command) { throw 'Install the x64 .NET 10 SDK and Windows Desktop Runtime.' }
        $path = $command.Source
    }
    if (-not (Test-LAX64Executable $path)) { throw "The selected dotnet executable is not x64: $path" }
    $sdks = & $path --list-sdks
    if ($LASTEXITCODE -ne 0 -or -not ($sdks -match '^10\.')) {
        throw 'The x64 .NET 10 SDK is required to build the add-in.'
    }
    $runtimes = & $path --list-runtimes
    if ($LASTEXITCODE -ne 0 -or -not ($runtimes -match '^Microsoft\.WindowsDesktop\.App 10\.')) {
        throw 'The x64 .NET 10 Windows Desktop Runtime is required by the add-in.'
    }
    return $path
}

function Set-LARegistryValue(
    [string]$Path, [string]$Name, [object]$Value,
    [Microsoft.Win32.RegistryValueKind]$Kind = [Microsoft.Win32.RegistryValueKind]::String
) {
    $prefix = 'HKCU:\'
    if (-not $Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Only current-user registry values may be changed: $Path"
    }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($Path.Substring($prefix.Length), $true)
    if ($null -eq $key) { throw "Registry key not found: $Path" }
    try { $key.SetValue($Name, $Value, $Kind) }
    finally { $key.Dispose() }
}

function Assert-LAKeyShape([string]$Path, [string[]]$Subkeys, [string[]]$Values) {
    if (-not (Test-Path -LiteralPath $Path)) { throw "Incomplete add-in registration: $Path" }
    $key = Get-Item -LiteralPath $Path
    foreach ($name in $key.GetSubKeyNames()) {
        if ($Subkeys -notcontains $name) { throw "Unexpected registry subkey '$name' in $Path; refusing to change it." }
    }
    foreach ($name in $key.GetValueNames()) {
        if ($Values -notcontains $name) { throw "Unexpected registry value '$name' in $Path; refusing to change it." }
    }
}

function Get-LARegistration {
    $roots = @($script:LAClassPath, $script:LAProgPath, $script:LAOfficePath)
    $existing = @($roots | Where-Object { Test-Path -LiteralPath $_ })
    if ($existing.Count -eq 0) { return $null }
    if ($existing.Count -ne $roots.Count) {
        throw 'A partial or conflicting PowerPoint add-in registration exists; inspect it before continuing.'
    }

    foreach ($path in $roots) {
        if ((Get-Item -LiteralPath $path).GetValue($script:LAOwnerValue) -cne $script:LAOwner) {
            throw "An unrelated registry key exists at $path; refusing to change it."
        }
    }

    Assert-LAKeyShape $script:LAClassPath @('InprocServer32', 'ProgID') @('', $script:LAOwnerValue)
    Assert-LAKeyShape "$script:LAClassPath\InprocServer32" @() @('', 'ThreadingModel')
    Assert-LAKeyShape "$script:LAClassPath\ProgID" @() @('')
    Assert-LAKeyShape $script:LAProgPath @('CLSID') @('', $script:LAOwnerValue)
    Assert-LAKeyShape "$script:LAProgPath\CLSID" @() @('')
    Assert-LAKeyShape $script:LAOfficePath @() @('FriendlyName', 'Description', 'LoadBehavior', $script:LAOwnerValue)

    $server = (Get-Item -LiteralPath "$script:LAClassPath\InprocServer32").GetValue('')
    $threading = (Get-Item -LiteralPath "$script:LAClassPath\InprocServer32").GetValue('ThreadingModel')
    $classProg = (Get-Item -LiteralPath "$script:LAClassPath\ProgID").GetValue('')
    $progClass = (Get-Item -LiteralPath "$script:LAProgPath\CLSID").GetValue('')
    $office = Get-Item -LiteralPath $script:LAOfficePath
    if ($server -isnot [string] -or $threading -ne 'Both' -or $classProg -ne $script:LAProgId -or $progClass -ne $script:LAClassId -or
        $office.GetValue('LoadBehavior') -isnot [int] -or $office.GetValueKind('LoadBehavior') -ne [Microsoft.Win32.RegistryValueKind]::DWord) {
        throw 'The existing add-in registration does not match this installer; refusing to change it.'
    }
    $prefix = [IO.Path]::GetFullPath($script:LAReleaseRoot).TrimEnd('\') + '\'
    $fullServer = [IO.Path]::GetFullPath($server)
    if (-not $fullServer.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -or
        $fullServer.Substring($prefix.Length) -notmatch '^release-[0-9a-f]{32}\\LongAnimation\.PowerPointAddIn\.comhost\.dll$') {
        throw 'The existing COM host is outside the owned release directory; refusing to change it.'
    }
    return [pscustomobject]@{ Server = $server; LoadBehavior = [int]$office.GetValue('LoadBehavior') }
}

function Assert-LANoMachineRegistration {
    foreach ($path in @(
        "HKLM:\SOFTWARE\Classes\CLSID\$script:LAClassId",
        "HKLM:\SOFTWARE\Classes\$script:LAProgId",
        "HKLM:\SOFTWARE\Microsoft\Office\PowerPoint\Addins\$script:LAProgId"
    )) {
        if (Test-Path -LiteralPath $path) {
            throw "A machine-wide registration exists at $path; refusing to shadow it."
        }
    }
}
