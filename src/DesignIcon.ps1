param([string]$PreviewFolder='')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
$x=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'DiskMark.xaml'))
$tones=@{MarkIce='#E2FFFF';MarkIceBrush='#E2FFFF';MarkTop='#59F5FF';MarkMiddle='#02C8FB';MarkLower='#267CFD';MarkEdge='#2750C5';MarkSignal='#FF3A62'}
foreach($key in $tones.Keys){$x=$x.Replace(('{DynamicResource '+$key+'}'),$tones[$key])}
$art=[Windows.Markup.XamlReader]::Parse($x)
$sizes=@(16,20,24,28,32,36,40,48,56,64,72,80,96,128,256)
if($PreviewFolder){New-Item -ItemType Directory -Force -Path $PreviewFolder | Out-Null}
$frames=New-Object 'System.Collections.Generic.List[byte[]]'
foreach($size in $sizes){
    $key=if($size -lt 28){'MiniMark'}else{'DiskMark'}
    $visual=[Windows.Media.DrawingVisual]::new()
    $dc=$visual.RenderOpen()
    $dc.DrawImage($art[$key],[Windows.Rect]::new(0,0,$size,$size))
    $dc.Close()
    $image=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $image.Render($visual)
    $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($image))
    $temp=[IO.MemoryStream]::new()
    $encoder.Save($temp)
    $frames.Add($temp.ToArray())
    if($PreviewFolder){[IO.File]::WriteAllBytes((Join-Path $PreviewFolder "$size.png"),$temp.ToArray())}
    $temp.Dispose()
}
$file=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'DiskLens.ico')))
try{
    $file.Write([uint16]0);$file.Write([uint16]1);$file.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    for($i=0;$i -lt $sizes.Count;$i++){
        $dim=[byte]($sizes[$i]%256)
        $file.Write($dim);$file.Write($dim);$file.Write([uint16]0)
        $file.Write([uint16]1);$file.Write([uint16]32)
        $file.Write([int]$frames[$i].Length)
        $file.Write([int]$offset)
        $offset+=$frames[$i].Length
    }
    foreach($frame in $frames){$file.Write($frame)}
}finally{$file.Dispose()}
