<#
.SYNOPSIS
    Tạo thư viện SFX mặc định của brand (whoosh, pop, ding, sad_trombone) bằng FFmpeg.

.DESCRIPTION
    Âm thanh được tổng hợp hoàn toàn từ công thức (noise/sine), không dùng mẫu có bản quyền,
    nên dùng tự do. Ghi WAV 48 kHz mono 16-bit vào studio/brand/audio/sfx/ (ghi đè).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/generate-sfx.ps1
#>
param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\studio\brand\audio\sfx')
)

$ErrorActionPreference = 'Stop'

function Resolve-Ffmpeg {
    $configured = $env:LONGANIMATION_FFMPEG
    if ($configured) {
        foreach ($candidate in @($configured, (Join-Path $configured 'ffmpeg.exe'), (Join-Path $configured 'bin\ffmpeg.exe'))) {
            if (Test-Path -LiteralPath $candidate -PathType Leaf) { return (Resolve-Path -LiteralPath $candidate).Path }
        }
    }

    $command = Get-Command ffmpeg -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }

    $packages = Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Packages'
    $found = Get-ChildItem -LiteralPath $packages -Directory -Filter 'Gyan.FFmpeg*' -ErrorAction SilentlyContinue |
        ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Recurse -Filter 'ffmpeg.exe' -ErrorAction SilentlyContinue } |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
    if ($found) { return $found.FullName }

    throw 'Không tìm thấy ffmpeg. Cài bằng: winget install Gyan.FFmpeg (hoặc đặt biến LONGANIMATION_FFMPEG).'
}

# Harmonic brass-like tone; $phase adds vibrato (phase modulation).
function Get-Brass([double]$frequency, [string]$phase = '0') {
    $f = $frequency.ToString([Globalization.CultureInfo]::InvariantCulture)
    return "(sin(2*PI*$f*t+$phase)+0.5*sin(4*PI*$f*t+2*($phase))+0.3*sin(6*PI*$f*t+3*($phase))+0.15*sin(8*PI*$f*t+4*($phase)))"
}

# Gate with 30 ms attack and 60 ms release between $start and $end seconds.
function Get-Envelope([string]$start, [string]$end) {
    return "between(t,$start,$end)*min(1,(t-$start)/0.03)*min(1,($end-t)/0.06)"
}

$trombone = @(
    "$(Get-Envelope '0.00' '0.42')*$(Get-Brass 233.08)",
    "$(Get-Envelope '0.48' '0.90')*$(Get-Brass 220.00)",
    "$(Get-Envelope '0.96' '1.38')*$(Get-Brass 207.65)",
    "$(Get-Envelope '1.44' '2.60')*exp(-(t-1.44)*0.6)*$(Get-Brass 196.00 '2.5*sin(2*PI*5.5*t)')"
) -join '+'

$sounds = [ordered]@{
    'whoosh'       = "anoisesrc=d=0.5:c=pink:r=48000:a=0.6:s=7,highpass=f=350,lowpass=f=3200,aphaser=in_gain=0.6:out_gain=0.9:delay=3:decay=0.5:speed=2:type=t,afade=t=in:st=0:d=0.22:curve=qsin,afade=t=out:st=0.22:d=0.28:curve=qsin,volume=4.5"
    'pop'          = "aevalsrc='0.7*sin(2*PI*(380*t+3200*t*t))*exp(-t*28)':s=48000:d=0.16,afade=t=in:st=0:d=0.003"
    'ding'         = "aevalsrc='0.36*sin(2*PI*1568*t)*exp(-4*t)+0.32*gte(t,0.12)*sin(2*PI*2093*(t-0.12))*exp(-4*(t-0.12))+0.08*sin(2*PI*3136*t)*exp(-9*t)':s=48000:d=1.1,afade=t=in:st=0:d=0.002,afade=t=out:st=0.95:d=0.15"
    'sad_trombone' = "aevalsrc='0.3*($trombone)':s=48000:d=2.65,lowpass=f=2400"
}

$ffmpeg = Resolve-Ffmpeg
$OutDir = [IO.Path]::GetFullPath($OutDir)
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
foreach ($name in $sounds.Keys) {
    $target = Join-Path $OutDir "$name.wav"
    & $ffmpeg -hide_banner -nostdin -y -loglevel error -f lavfi -i $sounds[$name] -ac 1 -ar 48000 -c:a pcm_s16le -fflags +bitexact -flags:a +bitexact -map_metadata -1 $target
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg lỗi khi tạo $name (mã $LASTEXITCODE)." }
    Write-Host "Đã tạo $target"
}
