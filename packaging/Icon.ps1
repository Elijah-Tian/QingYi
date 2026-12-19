# 通过 WPF 矢量路径绘制多分辨率应用图标，保证托盘与安装程序使用同一标识。
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
function New-IconBrush([string]$Color) {
    return [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($Color))
}
function Add-IconStroke($Context,[string]$Path,[double]$Width,[string]$Color) {
    $pen=[Windows.Media.Pen]::new((New-IconBrush $Color),$Width)
    $pen.StartLineCap=$pen.EndLineCap=$pen.LineJoin='Round'
    $Context.DrawGeometry($null,$pen,[Windows.Media.Geometry]::Parse($Path))
}
$frames=@()
foreach ($size in 16,20,24,32,40,48,64,128,256) {
    $visual=[Windows.Media.DrawingVisual]::new()
    $dc=$visual.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new(($size/100),($size/100)))
    $blue=[Windows.Media.LinearGradientBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#41B6FF'),[Windows.Media.ColorConverter]::ConvertFromString('#3943ED'),65)
    $dc.DrawRoundedRectangle($blue,$null,[Windows.Rect]::new(2,2,96,96),24,24)
    Add-IconStroke $dc 'M 36,19 L 36,26 M 16,29 L 57,29 M 48,30 Q 44,53 18,64 M 26,39 Q 31,51 44,57' 6.3 '#FFFFFF'
    Add-IconStroke $dc 'M 48,80 L 64.5,40 L 81,80 M 54,68 L 75,68' 7.2 '#FFFFFF'
    $dc.Pop()
    $dc.Close()
    $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream=[IO.MemoryStream]::new()
    $encoder.Save($stream)
    $frames+=@{Size=$size; Bytes=$stream.ToArray()}
    $stream.Dispose()
}
$writer=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '..\src\QingYi.ico')))
try {
    $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$frames.Count)
    $offset=6+16*$frames.Count
    foreach($frame in $frames) {
        $writer.Write([byte]($frame.Size%256));$writer.Write([byte]($frame.Size%256))
        $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]32)
        $writer.Write([int]$frame.Bytes.Length);$writer.Write([int]$offset)
        $offset+=$frame.Bytes.Length
    }
    foreach($frame in $frames) { $writer.Write([byte[]]$frame.Bytes) }
} finally { $writer.Dispose() }
