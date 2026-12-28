# Optional Windows-only refresh of the checked-in assets. macOS builds use them offline.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $root 'src\theme\Pack.ps1')
$theme = Join-Path $root 'tmp\theme'
$out = Join-Path $PSScriptRoot 'Resources'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -LiteralPath "$theme\Buddy.png" -Destination "$out\Skin0.png"
1..8 | ForEach-Object { Copy-Item -LiteralPath "$theme\Skin$_.png" -Destination $out }
Copy-Item -LiteralPath "$theme\Skins.inc" -Destination "$PSScriptRoot\App\Skins.inc"

function Get-ThemePng([string]$file, [int]$size) {
    [byte[]]$bytes = [IO.File]::ReadAllBytes($file)
    for ($i = 0; $i -lt [BitConverter]::ToUInt16($bytes,4); $i++) {
        $n = 6 + 16 * $i
        if ($bytes[$n] -ne ($size % 256)) { continue }
        $start = [BitConverter]::ToInt32($bytes, $n+12)
        $length = [BitConverter]::ToInt32($bytes, $n+8)
        if ($bytes[$start] -ne 137) { throw "Expected PNG at $size" }
        return ,([byte[]]$bytes[$start..($start+$length-1)])
    }
    throw "Missing size $size"
}
$stream = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($stream)
$writer.Write([Text.Encoding]::ASCII.GetBytes('icns'))
$writer.Write([int]0)
$types = [ordered]@{ icp4=16; icp5=32; icp6=64; ic07=128; ic08=256; ic11=32; ic12=64; ic13=256 }
foreach ($type in $types.Keys) {
    [byte[]]$png = Get-ThemePng "$theme\Face.ico" $types[$type]
    $writer.Write([Text.Encoding]::ASCII.GetBytes($type))
    $writer.Write([Net.IPAddress]::HostToNetworkOrder([int]($png.Length+8)))
    $writer.Write($png)
}
$stream.Position = 4
$writer.Write([Net.IPAddress]::HostToNetworkOrder([int]$stream.Length))
[IO.File]::WriteAllBytes("$out\EEVEE.icns", $stream.ToArray())
$writer.Dispose()

Add-Type -AssemblyName PresentationCore
$inputStream = [IO.MemoryStream]::new((Get-ThemePng "$theme\ModeHan.ico" 16))
$encoder = [System.Windows.Media.Imaging.TiffBitmapEncoder]::new()
$encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($inputStream))
$target = [IO.File]::Create("$out\Menu.tiff")
try { $encoder.Save($target) } finally { $target.Dispose(); $inputStream.Dispose() }
