# Rasterize vector labels at each shell size. No fonts, image libraries or
# third-party icon packs are redistributed. CompileNative links only resources.
using namespace System.Windows
using namespace System.Windows.Media
using namespace System.Windows.Media.Imaging

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase,PresentationCore,PresentationFramework
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output = Join-Path $root '.tools\native\file-icons'
[IO.Directory]::CreateDirectory($output) | Out-Null
$library = [IO.File]::ReadAllText("$root\src\Viewer.Core\MediaLibrary.cs")
$face = [Typeface]::new([FontFamily]::new('Segoe UI'), [FontStyles]::Normal, [FontWeights]::Bold, [FontStretches]::Normal)
$page = [Geometry]::Parse('M21,3 H62 L86,27 V90 Q86,97 79,97 H21 Q14,97 14,90 V10 Q14,3 21,3 Z')
$fold = [Geometry]::Parse('M62,3 V21 Q62,27 68,27 H86 Z')
$mountains = [Geometry]::Parse('M23,41 L33,24 Q34,22 35,24 L40,32 44,27 Q45,25 46,27 L55,41 Q56,43 54,43 H24 Q22,43 23,41 Z')
$outline = [Pen]::new([BrushConverter]::new().ConvertFromString('#91A1B4'), 2)
$sizes = 16,20,24,32,40,48,64,96,128,256

function Write-FormatIcon([string]$Extension, [string]$Color) {
    $ink = [BrushConverter]::new().ConvertFromString($Color)
    $text = [FormattedText]::new($Extension.ToUpperInvariant(), [Globalization.CultureInfo]::InvariantCulture,
        [FlowDirection]::LeftToRight, $face, 48, [Brushes]::White, 1)
    $label = $text.BuildGeometry([Point]::new(0, 0))
    $box = $label.Bounds
    $frames = foreach ($size in $sizes) {
        $small = $size -le 24
        $drawing = [DrawingVisual]::new()
        $context = $drawing.RenderOpen()
        try {
            $context.PushTransform([ScaleTransform]::new($size / 100, $size / 100))
            $context.DrawGeometry([Brushes]::White, $outline, $page)
            $context.PushOpacity(0.42)
            $context.DrawGeometry($ink, $null, $fold)
            $context.Pop()
            # The same mountain and sun motif as the application mark.
            $context.DrawGeometry($ink, $null, $mountains)
            $context.DrawEllipse($ink, $null, [Point]::new(46, 19), 4, 4)
            $band = if ($small) { [Rect]::new(1, 48, 98, 49) } else { [Rect]::new(5, 51, 90, 39) }
            $context.DrawRoundedRectangle($ink, $null, $band, 6, 6)
            $sy = $(if ($small) { 31 } else { 21 }) / $box.Height
            $sx = [Math]::Min($sy, ($band.Width - 12) / $box.Width)
            $context.PushTransform([TranslateTransform]::new(50 - $sx * ($box.X + $box.Width / 2),
                $band.Y + $band.Height / 2 - $sy * ($box.Y + $box.Height / 2)))
            $context.PushTransform([ScaleTransform]::new($sx, $sy))
            $context.DrawGeometry([Brushes]::White, $null, $label)
            $context.Pop()
            $context.Pop()
            $context.Pop()
        } finally { $context.Close() }
        $image = [RenderTargetBitmap]::new($size, $size, 96, 96, [PixelFormats]::Pbgra32)
        $image.Render($drawing)
        $encoder = [PngBitmapEncoder]::new()
        $encoder.Frames.Add([BitmapFrame]::Create($image))
        $buffer = [IO.MemoryStream]::new()
        try { $encoder.Save($buffer); ,$buffer.ToArray() } finally { $buffer.Dispose() }
    }
    $writer = [IO.BinaryWriter]::new([IO.File]::Create("$output\$Extension.ico"))
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
        $offset = 6 + 16 * $frames.Count
        for ($i = 0; $i -lt $frames.Count; $i++) {
            $dimension = [byte]($sizes[$i] % 256)
            $writer.Write($dimension); $writer.Write($dimension); $writer.Write([uint16]0)
            $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([int]$frames[$i].Length); $writer.Write([int]$offset)
            $offset += $frames[$i].Length
        }
        foreach ($frame in $frames) { $writer.Write([byte[]]$frame) }
    } finally { $writer.Dispose() }
}

$colors = [ordered]@{ Pictures='#1764AF'; RawPictures='#A34E0E'; Videos='#7047B5'; Ebooks='#007758' }
$icons = @{}
foreach ($group in $colors.Keys) {
    $spec = [regex]::Match($library, 'public const string ' + $group + ' = "([^"]+)";').Groups[1].Value
    foreach ($pattern in $spec.Split(';')) {
        if ($pattern -cnotmatch '^\*\.([a-z0-9]+)$') { throw "Invalid format: $pattern" }
        $ext = $Matches[1]
        # Stable resource IDs do not depend on the order of future formats.
        # See FileAssociations.IconId. A collision is a build error.
        $id = 0
        foreach ($ch in ".$ext".ToCharArray()) { $id = (37 * $id + [int]$ch) % 30000 }
        $icons.Add($id + 1, $ext)
        $color = switch ($ext) {
            'pdf' { '#CC2A38' }
            'png' { '#087B8D' }
            'gif' { '#B12F76' }
            'webp' { '#345BC6' }
            default { $colors[$group] }
        }
        Write-FormatIcon $ext $color
    }
}
$resources = foreach ($id in $icons.Keys | Sort-Object) {
    '{0} ICON ".tools/native/file-icons/{1}.ico"' -f $id,$icons[$id]
}
[IO.File]::WriteAllLines("$output\Formats.rc", [string[]]$resources, [Text.Encoding]::ASCII)
Write-Host "Generated $($icons.Count) file icons at $($sizes.Count) sizes."
