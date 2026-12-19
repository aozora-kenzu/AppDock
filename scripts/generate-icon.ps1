<#
.SYNOPSIS
    Generates custom AppDock application icons (appicon.png and multi-size icon.ico)
    in GitHub Dark visual style without external image dependencies.
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\src\AppDock.App\Assets')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]([Math]::Min($Radius * 2.0, [Math]::Min($Width, $Height)))
    if ($d -le 0.5) {
        $path.AddRectangle((New-Object System.Drawing.RectangleF($X, $Y, $Width, $Height)))
        return $path
    }
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc([float]($X + $Width - $d), $Y, $d, $d, 270, 90)
    $path.AddArc([float]($X + $Width - $d), [float]($Y + $Height - $d), $d, $d, 0, 90)
    $path.AddArc($X, [float]($Y + $Height - $d), $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-AppDockBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$Size
    $pad = [float]([Math]::Max(1.0, $s * 0.045))
    $rectSize = [float]($s - ($pad * 2.0))
    $radius = [float]($s * 0.22)

    # GitHub Dark rounded tile (#161b22 -> #0d1117)
    $pt1 = New-Object System.Drawing.PointF($pad, $pad)
    $pt2 = New-Object System.Drawing.PointF([float]($pad + $rectSize), [float]($pad + $rectSize))
    $cTop = [System.Drawing.Color]::FromArgb(255, 22, 27, 34)
    $cBot = [System.Drawing.Color]::FromArgb(255, 13, 17, 23)

    $bgPath = New-RoundedRectPath -X $pad -Y $pad -Width $rectSize -Height $rectSize -Radius $radius
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($pt1, $pt2, $cTop, $cBot)
    $g.FillPath($bgBrush, $bgPath)

    # Subtle ambient radial glow (#58a6ff and #3fb950)
    $g.SetClip($bgPath)
    $glow1 = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glow1.AddEllipse($pad, $pad, [float]($rectSize * 0.92), [float]($rectSize * 0.92))
    $glowBrush1 = New-Object System.Drawing.Drawing2D.PathGradientBrush($glow1)
    $glowBrush1.CenterColor = [System.Drawing.Color]::FromArgb(48, 88, 166, 255)
    $glowBrush1.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 88, 166, 255))
    $g.FillPath($glowBrush1, $glow1)

    $glow2 = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glow2.AddEllipse([float]($pad + $rectSize * 0.20), [float]($pad + $rectSize * 0.25), [float]($rectSize * 0.85), [float]($rectSize * 0.85))
    $glowBrush2 = New-Object System.Drawing.Drawing2D.PathGradientBrush($glow2)
    $glowBrush2.CenterColor = [System.Drawing.Color]::FromArgb(34, 63, 185, 80)
    $glowBrush2.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 63, 185, 80))
    $g.FillPath($glowBrush2, $glow2)
    $g.ResetClip()

    # Outer border (#30363d)
    $borderWidth = [float]([Math]::Max(1.0, $s * 0.032))
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 48, 54, 61), $borderWidth)
    $g.DrawPath($borderPen, $bgPath)

    # 2x2 Launcher App Tiles + Dock Shelf at bottom
    $tileSize = [float]($s * 0.215)
    $tileGap = [float]($s * 0.08)
    $gridW = [float](($tileSize * 2.0) + $tileGap)
    $startX = [float](($s - $gridW) / 2.0)
    $startY = [float]($s * 0.20)
    $tileRadius = [float]($s * 0.055)
    $tileStroke = [float]([Math]::Max(1.1, $s * 0.035))

    $blueFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(52, 88, 166, 255))
    $bluePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 88, 166, 255), $tileStroke)
    $greenFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(46, 63, 185, 80))
    $greenPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 63, 185, 80), $tileStroke)
    $purpleFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(44, 188, 140, 255))
    $purplePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 188, 140, 255), $tileStroke)
    $orangeFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(46, 210, 153, 34))
    $orangePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 227, 179, 65), $tileStroke)

    # Top-left tile (Blue - primary launch)
    $t1 = New-RoundedRectPath -X $startX -Y $startY -Width $tileSize -Height $tileSize -Radius $tileRadius
    $g.FillPath($blueFill, $t1)
    $g.DrawPath($bluePen, $t1)

    # Top-right tile (Green - active launch arrow)
    $t2X = [float]($startX + $tileSize + $tileGap)
    $t2 = New-RoundedRectPath -X $t2X -Y $startY -Width $tileSize -Height $tileSize -Radius $tileRadius
    $g.FillPath($greenFill, $t2)
    $g.DrawPath($greenPen, $t2)

    # Bottom-left tile (Purple)
    $t3Y = [float]($startY + $tileSize + $tileGap)
    $t3 = New-RoundedRectPath -X $startX -Y $t3Y -Width $tileSize -Height $tileSize -Radius $tileRadius
    $g.FillPath($purpleFill, $t3)
    $g.DrawPath($purplePen, $t3)

    # Bottom-right tile (Amber/Gold)
    $t4 = New-RoundedRectPath -X $t2X -Y $t3Y -Width $tileSize -Height $tileSize -Radius $tileRadius
    $g.FillPath($orangeFill, $t4)
    $g.DrawPath($orangePen, $t4)

    # Launch play chevron inside top-left tile
    if ($Size -ge 24) {
        $fgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 230, 237, 243))
        $p1 = New-Object System.Drawing.PointF([float]($startX + $tileSize * 0.36), [float]($startY + $tileSize * 0.28))
        $p2 = New-Object System.Drawing.PointF([float]($startX + $tileSize * 0.72), [float]($startY + $tileSize * 0.50))
        $p3 = New-Object System.Drawing.PointF([float]($startX + $tileSize * 0.36), [float]($startY + $tileSize * 0.72))
        $g.FillPolygon($fgBrush, @($p1, $p2, $p3))
        $fgBrush.Dispose()
    }

    # Dock bar pill at bottom (#58a6ff)
    $dockW = [float]($s * 0.56)
    $dockH = [float]([Math]::Max(2.0, $s * 0.068))
    $dockX = [float](($s - $dockW) / 2.0)
    $dockY = [float]($s * 0.785)
    $dockPath = New-RoundedRectPath -X $dockX -Y $dockY -Width $dockW -Height $dockH -Radius ([float]($dockH / 2.0))
    $dockBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(235, 88, 166, 255))
    $g.FillPath($dockBrush, $dockPath)

    $dockBrush.Dispose()
    $dockPath.Dispose()
    $t4.Dispose()
    $t3.Dispose()
    $t2.Dispose()
    $t1.Dispose()
    $orangePen.Dispose()
    $orangeFill.Dispose()
    $purplePen.Dispose()
    $purpleFill.Dispose()
    $greenPen.Dispose()
    $greenFill.Dispose()
    $bluePen.Dispose()
    $blueFill.Dispose()
    $borderPen.Dispose()
    $glowBrush2.Dispose()
    $glow2.Dispose()
    $glowBrush1.Dispose()
    $glow1.Dispose()
    $bgBrush.Dispose()
    $bgPath.Dispose()
    $g.Dispose()

    return $bmp
}

function Write-MultiSizeIco {
    param(
        [string]$IcoPath,
        [int[]]$Sizes
    )

    $pngBuffers = New-Object System.Collections.ArrayList
    foreach ($sz in $Sizes) {
        $bmp = New-AppDockBitmap -Size $sz
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        [void]$pngBuffers.Add(@($sz, $ms.ToArray()))
        $ms.Dispose()
        $bmp.Dispose()
    }

    $fs = [System.IO.File]::Open($IcoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    $bw = New-Object System.IO.BinaryWriter($fs)

    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$pngBuffers.Count)

    $offset = [UInt32](6 + (16 * $pngBuffers.Count))
    foreach ($entry in $pngBuffers) {
        $sz = [int]$entry[0]
        $bytes = [byte[]]$entry[1]
        $wByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $hByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($wByte)
        $bw.Write($hByte)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$bytes.Length)
        $bw.Write($offset)
        $offset += [UInt32]$bytes.Length
    }

    foreach ($entry in $pngBuffers) {
        $bytes = [byte[]]$entry[1]
        $bw.Write($bytes)
    }

    $bw.Flush()
    $bw.Dispose()
    $fs.Dispose()
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$pngPath = Join-Path $OutputDir 'appicon.png'
$icoPath = Join-Path $OutputDir 'icon.ico'

$heroBmp = New-AppDockBitmap -Size 256
$heroBmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$heroBmp.Dispose()

Write-MultiSizeIco -IcoPath $icoPath -Sizes @(16, 24, 32, 48, 64, 128, 256)

Write-Host "Generated AppDock icons:"
Write-Host "  PNG: $pngPath"
Write-Host "  ICO: $icoPath"
