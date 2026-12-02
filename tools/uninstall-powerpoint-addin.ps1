[CmdletBinding()]
param()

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
    $registration = Get-LARegistration
    if ($null -eq $registration) {
        Write-Host 'The current-user PowerPoint add-in is not registered.'
        return
    }
    Assert-LAPowerPointClosed
    Remove-Item -LiteralPath $script:LAOfficePath
    Remove-Item -LiteralPath "$script:LAProgPath\CLSID"
    Remove-Item -LiteralPath $script:LAProgPath
    Remove-Item -LiteralPath "$script:LAClassPath\ProgID"
    Remove-Item -LiteralPath "$script:LAClassPath\InprocServer32"
    Remove-Item -LiteralPath $script:LAClassPath
    Write-Host 'Removed only the current-user PowerPoint add-in registration.'
    Write-Host "Published files were retained at: $script:LAReleaseRoot"
}
finally {
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
