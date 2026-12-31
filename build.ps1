# Builds TimeZoneChanger.exe using the C# compiler that ships with Windows (.NET Framework 4.x).
# Usage:  powershell -ExecutionPolicy Bypass -File .\build.ps1 [-Version 1.3.0] [-RebuildIcon]

param(
    # Optional version stamped into the exe and manifest (e.g. "1.3.0" or "v1.3.0-beta"). Used by the release workflow.
    [string]$Version = '',
    # Regenerate src\app.ico even if it already exists.
    [switch]$RebuildIcon
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src  = Join-Path $root 'src'
$ico  = Join-Path $src 'app.ico'
$manifest = Join-Path $src 'app.manifest'
$out  = Join-Path $root 'TimeZoneChanger.exe'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw "Could not find .NET Framework 4.x csc.exe under $env:WINDIR\Microsoft.NET" }

# ---------- Generate the icon (globe + clock) if missing or -RebuildIcon ----------
if ($RebuildIcon -or -not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing

    function New-IconBitmap([int]$s) {
        $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $brush = $null; $pen = $null; $ring = $null; $hand = $null
        try {
            $g.SmoothingMode = 'AntiAlias'
            $g.Clear([System.Drawing.Color]::Transparent)
            $m = [single]($s * 0.04)
            $d = [single]($s - 2 * $m)

            # Globe
            $rect = New-Object System.Drawing.RectangleF($m, $m, $d, $d)
            $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect,
                [System.Drawing.Color]::FromArgb(255, 64, 156, 255), [System.Drawing.Color]::FromArgb(255, 0, 84, 180), 45)
            $g.FillEllipse($brush, $rect)
            $penW = [single][Math]::Max(1, $s / 24)
            $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(170, 255, 255, 255), $penW)
            $g.DrawEllipse($pen, $m + $d * 0.28, $m, $d * 0.44, $d)              # meridian
            $g.DrawLine($pen, $m + $d / 2, $m, $m + $d / 2, $m + $d)              # central meridian
            $g.DrawLine($pen, $m, $m + $d / 2, $m + $d, $m + $d / 2)              # equator
            $g.DrawLine($pen, $m + $d * 0.1, $m + $d * 0.27, $m + $d * 0.9, $m + $d * 0.27)
            $g.DrawLine($pen, $m + $d * 0.1, $m + $d * 0.73, $m + $d * 0.9, $m + $d * 0.73)

            # Clock badge (bottom-right)
            $cd = [single]($s * 0.56)
            $cx = [single]($s - $cd - $m * 0.2); $cy = $cx
            $g.FillEllipse([System.Drawing.Brushes]::White, $cx, $cy, $cd, $cd)
            $ring = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 0, 60, 140), [single][Math]::Max(1, $s / 18))
            $g.DrawEllipse($ring, $cx + $ring.Width / 2, $cy + $ring.Width / 2, $cd - $ring.Width, $cd - $ring.Width)
            $hand = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 0, 60, 140), [single][Math]::Max(1, $s / 14))
            $hand.StartCap = 'Round'; $hand.EndCap = 'Round'
            $ccx = $cx + $cd / 2; $ccy = $cy + $cd / 2
            $g.DrawLine($hand, $ccx, $ccy, $ccx, $ccy - $cd * 0.32)               # minute hand
            $g.DrawLine($hand, $ccx, $ccy, $ccx + $cd * 0.22, $ccy)               # hour hand
        }
        finally {
            if ($hand) { $hand.Dispose() }
            if ($ring) { $ring.Dispose() }
            if ($pen) { $pen.Dispose() }
            if ($brush) { $brush.Dispose() }
            $g.Dispose()
        }
        return $bmp
    }

    # Write a multi-size .ico with 32-bit DIB entries
    $sizes = 16, 20, 24, 32, 48, 64, 256
    $images = @()
    foreach ($s in $sizes) {
        $bmp = New-IconBitmap $s
        $data = $bmp.LockBits((New-Object System.Drawing.Rectangle(0, 0, $s, $s)), 'ReadOnly', 'Format32bppArgb')
        $stride = $data.Stride
        $raw = New-Object byte[] ($stride * $s)
        [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $raw, 0, $raw.Length)
        $bmp.UnlockBits($data); $bmp.Dispose()

        $ms = New-Object System.IO.MemoryStream
        $bw = New-Object System.IO.BinaryWriter($ms)
        try {
            $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
            $bw.Write([int]40); $bw.Write([int]$s); $bw.Write([int]($s * 2))
            $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]0)
            $bw.Write([int]($s * $s * 4 + $maskRow * $s))
            $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
            for ($y = $s - 1; $y -ge 0; $y--) { $bw.Write($raw, $y * $stride, $s * 4) }   # bottom-up BGRA
            $bw.Write((New-Object byte[] ($maskRow * $s)))                                 # empty AND mask
            $bw.Flush()
            $images += , @($s, $ms.ToArray())
        }
        finally {
            $bw.Dispose()
            $ms.Dispose()
        }
    }

    $fs = [System.IO.File]::Create($ico)
    $w = New-Object System.IO.BinaryWriter($fs)
    try {
        $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$images.Count)
        $offset = 6 + 16 * $images.Count
        foreach ($img in $images) {
            $s = $img[0]; $bytes = $img[1]
            $dim = if ($s -ge 256) { 0 } else { $s }
            $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
            $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$bytes.Length); $w.Write([int]$offset)
            $offset += $bytes.Length
        }
        foreach ($img in $images) { $w.Write([byte[]]$img[1]) }
    }
    finally {
        $w.Dispose()
        $fs.Dispose()
    }
    Write-Host "Generated icon: $ico"
}

# ---------- Collect source files & optional version stamping ----------
$csFiles = @(Get-ChildItem -Path $src -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
if ($csFiles.Count -eq 0) { throw "No C# source files found under $src" }

$tempFiles = @()
$manifestToUse = $manifest

try {
    if ($Version) {
        $v = $Version.TrimStart('v', 'V') -replace '[^0-9.].*$', ''        # "v1.3.0-beta" -> "1.3.0"
        $parts = @($v.Split('.') | Where-Object { $_ -ne '' })
        while ($parts.Count -lt 4) { $parts += '0' }
        $v4 = ($parts[0..3]) -join '.'
        if ($v4 -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw "Invalid version '$Version'" }

        $asmInfoPath = Join-Path $src 'AssemblyInfo.cs'
        if (-not (Test-Path $asmInfoPath)) { throw "Missing $asmInfoPath" }

        $safeInfoVersion = $Version.Replace('\', '\\').Replace('"', '\"')
        $asmCode = [IO.File]::ReadAllText($asmInfoPath)
        $asmCode = $asmCode -replace 'AssemblyVersion\("[^"]*"\)', "AssemblyVersion(`"$v4`")"
        $asmCode = $asmCode -replace 'AssemblyFileVersion\("[^"]*"\)', "AssemblyFileVersion(`"$v4`")"
        $asmCode = $asmCode -replace 'AssemblyInformationalVersion\("[^"]*"\)', "AssemblyInformationalVersion(`"$safeInfoVersion`")"

        $runId = [Guid]::NewGuid().ToString('N')
        $tempAsmInfo = Join-Path ([IO.Path]::GetTempPath()) "TimeZoneChanger.AssemblyInfo.$runId.cs"
        [IO.File]::WriteAllText($tempAsmInfo, $asmCode, (New-Object Text.UTF8Encoding($true)))
        $tempFiles += $tempAsmInfo

        $csFiles = @($csFiles | ForEach-Object {
            if ([IO.Path]::GetFileName($_) -ieq 'AssemblyInfo.cs') { $tempAsmInfo } else { $_ }
        })

        # Keep app.manifest assemblyIdentity version in sync too.
        $manifestXml = [IO.File]::ReadAllText($manifest)
        $manifestXml = $manifestXml -replace '(<assemblyIdentity\s+version=")[^"]*(")', "`${1}$v4`$2"
        $tempManifest = Join-Path ([IO.Path]::GetTempPath()) "TimeZoneChanger.$runId.manifest"
        [IO.File]::WriteAllText($tempManifest, $manifestXml, (New-Object Text.UTF8Encoding($false)))
        $tempFiles += $tempManifest
        $manifestToUse = $tempManifest

        Write-Host "Stamping version $v4 ($Version)"
    }

    # ---------- Compile ----------
    # If the exe is currently running it is locked, but Windows allows renaming it - move it aside.
    if (Test-Path $out) {
        try {
            [IO.File]::Delete($out)
        }
        catch {
            $oldName = 'TimeZoneChanger.old.exe'
            $oldPath = Join-Path $root $oldName
            if (Test-Path $oldPath) {
                try { [IO.File]::Delete($oldPath) }
                catch {
                    $oldName = "TimeZoneChanger.old.$(Get-Date -Format 'yyyyMMddHHmmss').exe"
                }
            }
            Rename-Item -Path $out -NewName $oldName
            Write-Host "Running copy moved to $oldName - restart the app to use the new build."
        }
    }

    & $csc /nologo /target:winexe /optimize+ /platform:anycpu `
        "/out:$out" "/win32icon:$ico" "/win32manifest:$manifestToUse" "/resource:$ico,TimeZoneChanger.app.ico" `
        /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
        $csFiles

    if ($LASTEXITCODE -ne 0) { throw "Build failed (csc exit code $LASTEXITCODE)." }
    Write-Host "Built: $out"
}
finally {
    foreach ($f in $tempFiles) {
        Remove-Item -Path $f -ErrorAction SilentlyContinue
    }
}
