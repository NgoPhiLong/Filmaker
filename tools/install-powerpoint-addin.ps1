[CmdletBinding()]
param(
    [string]$PowerPointExePath,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'powerpoint-addin-common.ps1')

Assert-LAEnvironment
Assert-LAPowerPointClosed
$mutex = New-Object System.Threading.Mutex($false, 'Local\LongAnimation.PowerPointAddIn.Setup')
$locked = $false
try {
    try { $locked = $mutex.WaitOne(0) }
    catch [System.Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw 'Another add-in installation or removal is running.' }

    $powerPoint = Get-LAPowerPointPath $PowerPointExePath
    $dotnet = Get-LADotnetPath
    Assert-LANoMachineRegistration
    $prior = Get-LARegistration
    $release = Join-Path $script:LAReleaseRoot ('release-' + [Guid]::NewGuid().ToString('N'))
    $project = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\LongAnimation.PowerPoint\LongAnimation.PowerPoint.csproj'
    $createdRoots = New-Object 'System.Collections.Generic.List[string]'
    $createdRelease = $false
    $updateTouched = $false
    try {
        if (Test-Path -LiteralPath $release) { throw "Release directory already exists: $release" }
        [void](New-Item -ItemType Directory -Path $release -Force)
        $createdRelease = $true
        Write-Host "Publishing the add-in for $powerPoint ..."
        & $dotnet publish $project --configuration $Configuration --no-self-contained --output $release --nologo
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
        foreach ($file in @(
            'LongAnimation.PowerPointAddIn.comhost.dll',
            'LongAnimation.PowerPointAddIn.dll',
            'LongAnimation.PowerPointAddIn.deps.json',
            'LongAnimation.PowerPointAddIn.runtimeconfig.json',
            'LongAnimation.Core.dll'
        )) {
            if (-not (Test-Path -LiteralPath (Join-Path $release $file) -PathType Leaf)) {
                throw "Published file is missing: $file"
            }
        }
        $hostPath = Join-Path $release 'LongAnimation.PowerPointAddIn.comhost.dll'
        if (-not (Test-LAX64Executable $hostPath)) { throw 'The published COM host is not x64.' }

        Assert-LAPowerPointClosed
        Assert-LANoMachineRegistration
        $current = Get-LARegistration
        if (($null -eq $prior) -ne ($null -eq $current) -or
            ($null -ne $prior -and ($prior.Server -ne $current.Server -or $prior.LoadBehavior -ne $current.LoadBehavior))) {
            throw 'The add-in registration changed during publishing; refusing to overwrite it.'
        }
        if ($null -ne $prior) {
            $updateTouched = $true
            Set-LARegistryValue "$script:LAClassPath\InprocServer32" '' $hostPath
            Set-LARegistryValue $script:LAOfficePath 'LoadBehavior' 3 ([Microsoft.Win32.RegistryValueKind]::DWord)
        }
        else {
            $officeParent = Split-Path -Parent $script:LAOfficePath
            if (-not (Test-Path -LiteralPath $officeParent)) { [void](New-Item -Path $officeParent -Force) }
            foreach ($path in @($script:LAClassPath, $script:LAProgPath, $script:LAOfficePath)) {
                if (Test-Path -LiteralPath $path) { throw "Registry key appeared during installation: $path" }
                [void](New-Item -Path $path)
                $createdRoots.Add($path)
                Set-LARegistryValue $path $script:LAOwnerValue $script:LAOwner
            }
            Set-LARegistryValue $script:LAClassPath '' $script:LAProgId
            [void](New-Item -Path "$script:LAClassPath\InprocServer32")
            Set-LARegistryValue "$script:LAClassPath\InprocServer32" '' $hostPath
            Set-LARegistryValue "$script:LAClassPath\InprocServer32" 'ThreadingModel' 'Both'
            [void](New-Item -Path "$script:LAClassPath\ProgID")
            Set-LARegistryValue "$script:LAClassPath\ProgID" '' $script:LAProgId
            Set-LARegistryValue $script:LAProgPath '' 'Long Animation PowerPoint Add-in'
            [void](New-Item -Path "$script:LAProgPath\CLSID")
            Set-LARegistryValue "$script:LAProgPath\CLSID" '' $script:LAClassId
            Set-LARegistryValue $script:LAOfficePath 'FriendlyName' 'Long Animation'
            Set-LARegistryValue $script:LAOfficePath 'Description' 'Edit scenes and export video in PowerPoint'
            Set-LARegistryValue $script:LAOfficePath 'LoadBehavior' 3 ([Microsoft.Win32.RegistryValueKind]::DWord)
        }

        $installed = Get-LARegistration
        if ($installed.Server -ne $hostPath -or $installed.LoadBehavior -ne 3) {
            throw 'Registration verification failed.'
        }
        Write-Host "Installed for the current user: $hostPath"
        Write-Host 'Open PowerPoint and select the Long Animation tab.'
    }
    catch {
        $failure = $_
        $rollbackFailed = $false
        if ($updateTouched) {
            try {
                Set-LARegistryValue "$script:LAClassPath\InprocServer32" '' $prior.Server
                Set-LARegistryValue $script:LAOfficePath 'LoadBehavior' $prior.LoadBehavior ([Microsoft.Win32.RegistryValueKind]::DWord)
            }
            catch { $rollbackFailed = $true; Write-Warning "Could not restore the previous registration: $($_.Exception.Message)" }
        }
        else {
            foreach ($path in @($script:LAOfficePath, $script:LAProgPath, $script:LAClassPath)) {
                if ($createdRoots.Contains($path) -and (Test-Path -LiteralPath $path)) {
                    try { Remove-Item -LiteralPath $path -Recurse -Force }
                    catch { $rollbackFailed = $true; Write-Warning "Could not remove $path : $($_.Exception.Message)" }
                }
            }
        }
        if ($createdRelease -and -not $rollbackFailed) {
            try { Remove-Item -LiteralPath $release -Recurse -Force }
            catch { Write-Warning "Could not remove the failed release at $release : $($_.Exception.Message)" }
        }
        elseif ($createdRelease) { Write-Warning "The release was retained at $release because rollback was incomplete." }
        throw $failure
    }
}
finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
