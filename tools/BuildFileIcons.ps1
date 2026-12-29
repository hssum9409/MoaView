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
# Use the same geometry and brushes as the app and its .ico. Only the
# extension changes from one file type to the next.
[xml]$theme = [IO.File]::ReadAllText("$root\src\Viewer.App\Theme.xaml")
$node = $theme.SelectSingleNode("//*[local-name()='DrawingImage' and @*[local-name()='Key']='Mark']/*/*")
$mark = [Markup.XamlReader]::Parse($node.OuterXml)
if ($mark.Children.Count -ne 3 -or $mark.Bounds -ne [Rect]::new(0, 0, 40, 40)) {
    throw 'Check the application mark layout before generating file icons.'
}
$mark.Freeze()
$background, $mountains, $sun = $mark.Children
$ink = $mountains.Brush
$face = [Typeface]::new([FontFamily]::new('Segoe UI'), [FontStyles]::Normal, [FontWeights]::Bold, [FontStretches]::Normal)
$sizes = 16,20,24,32,40,48,64,96,128,256

function Write-FormatIcon([string]$Extension) {
    $text = [FormattedText]::new($Extension.ToUpperInvariant(), [Globalization.CultureInfo]::InvariantCulture,
        [FlowDirection]::LeftToRight, $face, 48, $ink, 1)
    $label = $text.BuildGeometry([Point]::new(0, 0))
    $box = $label.Bounds
    $frames = foreach ($size in $sizes) {
        # Align the cap height and baseline to whole pixels at Explorer sizes.
        # At larger sizes the original 24-unit mountain/sun group simply moves up.
        $cap, $bottom, $gap, $top = switch ($size) {
            16 { 5, 2, 1, 1 }
            20 { 5, 2, 1, 2 }
            24 { 6, 2, 1, 2 }
            32 { 7, 3, 1, 3 }
            40 { 8, 3, 2, 3 }
            default { (7.5 * $size / 40), (3 * $size / 40), (2 * $size / 40), (3.5 * $size / 40) }
        }
        $scale = [Math]::Min($size / 40, ($size - $cap - $bottom - $gap - $top) / 24)
        $drawing = [DrawingVisual]::new()
        $context = $drawing.RenderOpen()
        try {
            $context.PushTransform([ScaleTransform]::new($size / 40, $size / 40))
            $context.DrawDrawing($background)
            $context.Pop()

            $context.PushTransform([TranslateTransform]::new(($size - 40 * $scale) / 2, $top - 7 * $scale))
            $context.PushTransform([ScaleTransform]::new($scale, $scale))
            $context.DrawDrawing($mountains)
            $context.DrawDrawing($sun)
            $context.Pop()
            $context.Pop()

            $sy = $cap / $box.Height
            $margin = [Math]::Max(1, [Math]::Round($size * 0.09))
            $sx = [Math]::Min($sy, ($size - 2 * $margin) / $box.Width)
            $context.PushTransform([TranslateTransform]::new($size / 2 - $sx * ($box.X + $box.Width / 2),
                $size - $bottom - $sy * $box.Bottom))
            $context.PushTransform([ScaleTransform]::new($sx, $sy))
            $context.DrawGeometry($ink, $null, $label)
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

$icons = @{}
foreach ($group in 'Pictures','RawPictures','Videos','Ebooks','Audio') {
    $spec = [regex]::Match($library, 'public const string ' + $group + ' = "([^"]+)";').Groups[1].Value
    foreach ($pattern in $spec.Split(';')) {
        if ($pattern -cnotmatch '^\*\.([a-z0-9]+)$') { throw "Invalid format: $pattern" }
        $ext = $Matches[1]
        # Stable resource IDs do not depend on the order of future formats.
        # See FileAssociations.IconId. A collision is a build error.
        $id = 0
        foreach ($ch in ".$ext".ToCharArray()) { $id = (37 * $id + [int]$ch) % 30000 }
        $icons.Add($id + 1, $ext)
        Write-FormatIcon $ext
    }
}
$resources = foreach ($id in $icons.Keys | Sort-Object) {
    '{0} ICON ".tools/native/file-icons/{1}.ico"' -f $id,$icons[$id]
}
[IO.File]::WriteAllLines("$output\Formats.rc", [string[]]$resources, [Text.Encoding]::ASCII)
Write-Host "Generated $($icons.Count) file icons at $($sizes.Count) sizes."
