#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$source=$PSScriptRoot
$base=Split-Path $source -Parent
$project=Split-Path $base -Parent
$scratch=Join-Path $project 'Scratch 临时'
$build=[IO.Path]::GetFullPath($Out,$project)
if(!$build.StartsWith(($scratch+'\'),[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $build)){throw '请在本项目 Scratch 临时 下指定未使用过的构建目录。'}
foreach($path in @($build,$source,$base)){
 for($p=[IO.DirectoryInfo]$path;$p;$p=$p.Parent){
  if($p.Exists -and ($p.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw '不支持链接目录。'}
 }
}
$dotnet=(Get-Command dotnet.exe -CommandType Application|Select-Object -First 1).Source
$matchesSdk=@(& $dotnet --list-sdks |ForEach-Object {
    if($_ -match '^(\d+\.\d+\.\d+)\s+\[(.*)\]$'){[pscustomobject]@{Version=[Version]$Matches[1];Path=$Matches[2]}}
}|Sort-Object Version -Descending)
if(!$matchesSdk.Count){throw '需要 .NET SDK。'}
$compiler=Join-Path $matchesSdk[0].Path ($matchesSdk[0].Version.ToString()+'\Roslyn\bincore\csc.dll')
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$icon=Join-Path $base 'Brand\L4D2Desk.ico'
$nut=Join-Path $source 'DeskDrop15.nut'
$xaml=Join-Path $source 'DropUI.xaml'
$lease=Join-Path $source 'Lease.cs'
$ui=Join-Path $source 'DropUI.cs'
$checks=Join-Path $source 'CheckLease.cs'
foreach($file in @($compiler,$icon,$nut,$xaml,$lease,$ui,$checks)){
 if(!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).LinkType){throw '构建输入不存在或为重定向路径。'}
}
$opts=@($compiler,'/noconfig','/nostdlib+','/langversion:7.3','/nologo','/utf8output','/codepage:65001','/optimize+','/deterministic+','/platform:x64','/warn:4','/warnaserror+',"/lib:$fx,$fx\WPF",'/r:mscorlib.dll,System.dll,System.Core.dll,System.Management.dll,System.Xaml.dll,System.Xml.dll,System.Drawing.dll,PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Security.dll',"/resource:$nut,DeskDrop15.nut",$lease)
[void][IO.Directory]::CreateDirectory($build)
$checkdir=Join-Path $build 'Tests'
[void][IO.Directory]::CreateDirectory($checkdir)
Push-Location -LiteralPath $build
try {
 $test=Join-Path $checkdir 'CheckLease.exe'
 & $dotnet @opts '/target:exe' '/define:VERIFICATION' "/out:$test" $checks
 if($LASTEXITCODE){throw '临时文件检查编译失败。'}
 & $test
 if($LASTEXITCODE){throw '临时文件检查失败。'}
 $view=Join-Path $checkdir 'CheckUI.exe'
 & $dotnet @opts '/target:exe' '/define:VERIFICATION' "/out:$view" "/resource:$xaml,DropUI.xaml" $ui
 if($LASTEXITCODE){throw '界面检查编译失败。'}
 & $view
 if($LASTEXITCODE){throw '界面检查失败。'}
 $product=Join-Path $build 'L4D2Desk.LocalDrops.exe'
 & $dotnet @opts '/target:winexe' "/out:$product" "/win32icon:$icon" "/resource:$xaml,DropUI.xaml" $ui
 if($LASTEXITCODE){throw '构建失败。'}
 $f=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($product))
 foreach($pair in @(@{resource='DeskDrop15.nut';file=$nut},@{resource='DropUI.xaml';file=$xaml})){
  $resource=$f.GetManifestResourceStream($pair.resource)
  try{
    if(!$resource -or (Get-FileHash -InputStream $resource).Hash -ne (Get-FileHash -LiteralPath $pair.file).Hash){throw '内嵌资源不一致。'}
  }finally{if($resource){$resource.Dispose()}}
 }
 if($f.GetType('L4D2Desk.LocalDrops.Check',$false) -or $f.GetType('L4D2Desk.LocalDrops.Lease').GetMethod('LiveTest',[Reflection.BindingFlags]'Static,NonPublic')){throw '测试入口不应编入交付文件。'}
 Get-FileHash -LiteralPath $product,$nut
}finally{Pop-Location}
