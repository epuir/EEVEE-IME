# Windows offline test. Exercise the same manifest contract as the Mac packager.
# Load only the embedded player metadata. Never start a drawing or a shell.
$ErrorActionPreference = 'Stop'
$bytes = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '../Resources/Scene.windows.bin'))
$script = '<#EeveePanel:color|Spark|#123456#>EeveeJS/1;duration|1;function draw(g,t,d,w,h,p){g.circle(1,2,3,p[0]);}'
$stream = [IO.MemoryStream]::new()
$writer = [IO.BinaryWriter]::new($stream)
$writer.Write([int]2)
$writer.Write('Demo')
$writer.Write('EEVEE')
$writer.Write($true)
$writer.Write($false)
$writer.Write([int]2)
$writer.Write($true)
$writer.Write([byte]1)
$writer.Write([double]0x123456)
$writer.Flush()
function Set-PlayerResource([string]$key, [byte[]]$content, [int]$capacity) {
    $i = [Text.Encoding]::ASCII.GetString($bytes).IndexOf($key, [StringComparison]::Ordinal)
    if ($i -lt 4 -or [BitConverter]::ToInt32($bytes, $i-4) -ne $capacity -or $content.Length -gt $capacity) {
        throw 'Player manifest changed'
    }
    [BitConverter]::GetBytes([int]$content.Length).CopyTo($bytes, $i-4)
    $content.CopyTo($bytes, $i)
}
Set-PlayerResource 'EEVEE-METADATA-01' $stream.ToArray() 1024
Set-PlayerResource 'EEVEE-DRAWINGS-01' ([Text.Encoding]::UTF8.GetBytes($script)) 73728
$writer.Dispose()
$assembly = [Reflection.Assembly]::Load($bytes)
$type = $assembly.GetType('EeveeIme.PortableTask', $true)
$task = $type.GetMethod('Load', [Reflection.BindingFlags]'NonPublic,Static').Invoke($null, $null)
if ($type.GetField('Code','Instance,NonPublic').GetValue($task) -cne $script -or
    $type.GetField('Values','Instance,NonPublic').GetValue($task)[0] -ne 0x123456) { throw 'Unexpected script or defaults' }
Write-Output 'Standalone Windows player accepted the scene and panel defaults.'
