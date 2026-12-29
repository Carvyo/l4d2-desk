#Requires -Version 7.0
# Synthetic BC textures. No Steam, user add-ons or game assets required.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Native,[switch]$Burst)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$prefix=[IO.Path]::GetFullPath((Join-Path $root 'Scratch 临时\L4D2\'))
$base=[IO.Path]::GetFullPath($Native)
if(!$base.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)){throw 'Fixture requires isolated build'}
for($dir=[IO.DirectoryInfo]::new($base);$dir;$dir=$dir.Parent){
    if($dir.Exists -and ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked test directory'}
}
$level=Join-Path $base 'left4dead2'
if(Test-Path -LiteralPath $level){throw 'Fixture already present'}
$addons=Join-Path $level 'addons'
$workshop=Join-Path $addons 'workshop'
[void][IO.Directory]::CreateDirectory($workshop)
function Write-DeskImageCase([string]$Destination,[bool]$Dxt1,[bool]$Dxt3=$false,[bool]$Big=$false,[int]$Tag=43){
    $levels=if($Dxt1){5}else{4}
    $head=if($Dxt1){96}else{80}
    $w=if($Dxt1 -or $Big){2048}else{1024}
    $vtf=[byte[]]::new($head)
    [Text.Encoding]::ASCII.GetBytes('VTF').CopyTo($vtf,0)
    $vtf[4]=7
    $vtf[8]=if($Dxt1){4}else{2}
    $vtf[12]=$head
    [BitConverter]::GetBytes([uint16]$w).CopyTo($vtf,16)
    $vtf[19]=if($Big){8}else{4}
    $vtf[24]=1
    $vtf[52]=if($Dxt1){13}elseif($Dxt3){14}else{15}
    $vtf[56]=$levels
    $vtf[63]=1
    if($Dxt1){$vtf[68]=1;$vtf[80]=48;$vtf[84]=$head}
    $data=[IO.MemoryStream]::new()
    $data.Write($vtf)
    $size=if($Big){4194304}else{1048576}
    for($i=$levels-1;$i -ge 0;$i--){
        $pixels=[byte[]]::new($size -shr (2*$i))
        [Array]::Fill[byte]($pixels,[byte]($Tag+$i*7))
        $data.Write($pixels)
    }
    $path=[Text.Encoding]::ASCII.GetBytes("vtf" + [char]0 + "materials" + [char]0 + "desk" + [char]0)
    $stream=[IO.File]::Open($Destination,[IO.FileMode]::CreateNew)
    $writer=[IO.BinaryWriter]::new($stream)
    try{
        $writer.Write([uint32]0x55aa1234)
        $writer.Write([int](1+[int]$Dxt1))
        $writer.Write([int]($path.Length+21))
        if($Dxt1){$writer.Write([int]$data.Length);$writer.Write([byte[]]::new(12))}
        $writer.Write($path)
        $writer.Write([int]0);$writer.Write([uint16]0)
        $writer.Write([uint16]32767);$writer.Write([int]0)
        $writer.Write([int]$data.Length);$writer.Write([uint16]65535)
        $writer.Write([byte[]]::new(3));$writer.Write($data.ToArray())
    }finally{$writer.Dispose();$data.Dispose()}
}
Write-DeskImageCase (Join-Path $addons 'synthetic.vpk') $false
Write-DeskImageCase (Join-Path $addons 'alpha.vpk') $false $true
if($Burst){
    # Distinct identities and file contents for all twenty simultaneous binds.
    for($j=0;$j -lt 20;$j++){
        Write-DeskImageCase (Join-Path $addons "burst$j.vpk") $false $false (($j % 5) -lt 2) (91+$j)
    }

    # Each image has a different body. Several binds are broken up by
    # synchronous calls to check prediction across command boundaries.
    $pieces=[IO.MemoryStream]::new()
    $table=[IO.MemoryStream]::new()
    $entry=[IO.BinaryWriter]::new($table)
    try{
        $entry.Write([Text.Encoding]::ASCII.GetBytes("vtf"+[char]0+"materials"+[char]0))
        for($j=0;$j -lt 10;$j++){
            $inputBytes=[IO.File]::ReadAllBytes((Join-Path $addons "burst$j.vpk"))
            $start=12+[BitConverter]::ToInt32($inputBytes,8)
            $len=$inputBytes.Length-$start
            $entry.Write([Text.Encoding]::ASCII.GetBytes("set$j"+[char]0))
            $entry.Write([int]0);$entry.Write([uint16]0)
            $entry.Write([uint16]32767);$entry.Write([int]$pieces.Position)
            $entry.Write([int]$len);$entry.Write([uint16]65535)
            $head=80
            $x=if(($j%5) -lt 2){4194304}else{1048576}
            for($i=3;$i -ge 0;$i--){
                $n=$x -shr (2*$i)
                [Array]::Fill[byte]($inputBytes,[byte](130+$j+$i*7),($start+$head),$n)
                $head+=$n
            }
            $pieces.Write($inputBytes,$start,$len)
        }
        $entry.Write([byte[]]::new(3))
        $path=Join-Path $addons "series.vpk"
        $stream=[IO.File]::Open($path,[IO.FileMode]::CreateNew)
        $writer=[IO.BinaryWriter]::new($stream)
        try{
            $writer.Write([uint32]0x55aa1234);$writer.Write([int]1);$writer.Write([int]$table.Length)
            $writer.Write($table.ToArray());$writer.Write($pieces.ToArray())
        }finally{$writer.Dispose()}
    }finally{$entry.Dispose();$pieces.Dispose()}
}
Write-DeskImageCase (Join-Path $workshop 'other.vpk') $true
[IO.File]::WriteAllBytes((Join-Path $addons 'short.vpk'),[byte[]](52,18,170,85,1,0,0,0,255,255,255,127,0))
[IO.File]::WriteAllBytes((Join-Path $addons 'malformed.vpk'),[byte[]](52,18,170,85,1,0,0,0,16,0,0,0,0,1,2,3,4,5,6,7,8,9,9,9,9,9,9,9))
