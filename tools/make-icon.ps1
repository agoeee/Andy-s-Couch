# Draws src/AndysCouch/hotdog.ico from the HotDogLogo drawing in App.xaml. Run it again after changing the logo.
param([string]$Preview)
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$app = Join-Path $PSScriptRoot '..\src\AndysCouch'
[xml]$xaml = Get-Content (Join-Path $app 'App.xaml') -Raw -Encoding UTF8
$node = $xaml.Application.'Application.Resources'.DrawingImage | Where-Object { $_.Key -eq 'HotDogLogo' }
$node.RemoveAttribute('Key', 'http://schemas.microsoft.com/winfx/2006/xaml')
$logo = [Windows.Markup.XamlReader]::Parse($node.OuterXml)

function Get-Png([int]$size) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.DrawImage($logo, (New-Object Windows.Rect 0, 0, $size, $size))
    $dc.Close()
    $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $png = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object IO.MemoryStream
    $png.Save($ms)
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 48, 64, 128, 256
$images = foreach ($s in $sizes) { , (Get-Png $s) }
$ms = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $ms
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256) # 0 means 256
    $w.Write($side); $w.Write($side); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
[IO.File]::WriteAllBytes((Join-Path (Resolve-Path $app) 'hotdog.ico'), $ms.ToArray())
if ($Preview) { [IO.File]::WriteAllBytes($Preview, (Get-Png 512)) }
