# Generate the shell icon from the same vector that appears in the header.
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$document = [xml](Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $PSScriptRoot 'Main.xaml'))
$node = $document.SelectSingleNode("//*[@Name='AppIcon']")
if (-not $node) { throw 'Missing AppIcon in Main.xaml' }
$art = [Windows.Markup.XamlReader]::Parse($node.OuterXml)
$side = $art.Width
$art.Measure([Windows.Size]::new($side,$side))
$art.Arrange([Windows.Rect]::new(0,0,$side,$side))
$art.UpdateLayout()
$scale = 1024 / $side
$source = [Windows.Media.Imaging.RenderTargetBitmap]::new(1024,1024,96*$scale,96*$scale,[Windows.Media.PixelFormats]::Pbgra32)
$source.Render($art)
$source.Freeze()

$dimensions = @(16,20,24,32,40,48,64,96,128,256)
$buffer = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($buffer)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$dimensions.Count)
    $offset = 6 + 16*$dimensions.Count
    $payload = [Collections.Generic.List[byte[]]]::new()
    foreach ($n in $dimensions) {
        $visual = [Windows.Media.DrawingVisual]::new()
        [Windows.Media.RenderOptions]::SetBitmapScalingMode($visual,[Windows.Media.BitmapScalingMode]::HighQuality)
        $drawing = $visual.RenderOpen()
        $drawing.DrawImage($source,[Windows.Rect]::new(0,0,$n,$n))
        $drawing.Close()
        $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($n,$n,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($visual)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $stream = [IO.MemoryStream]::new()
        try {
            $encoder.Save($stream)
            $png = $stream.ToArray()
        } finally { $stream.Dispose() }
        if ($n -eq 256) { [IO.File]::WriteAllBytes((Join-Path $OutputDirectory 'Icon.png'),$png) }
        $payload.Add($png)
        $writer.Write([byte]($n % 256))
        $writer.Write([byte]($n % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$png.Length)
        $writer.Write([uint32]$offset)
        $offset += $png.Length
    }
    foreach ($png in $payload) { $writer.Write($png) }
    $writer.Flush()
    $buffer.Position = 0
    $decoded = [Windows.Media.Imaging.IconBitmapDecoder]::new($buffer,'PreservePixelFormat','OnLoad')
    if (($decoded.Frames.PixelWidth -join ',') -ne ($dimensions -join ',')) { throw 'Icon size check failed' }
    [IO.File]::WriteAllBytes((Join-Path $OutputDirectory 'clean.ico'),$buffer.ToArray())
} finally {
    $writer.Dispose()
    $buffer.Dispose()
}
