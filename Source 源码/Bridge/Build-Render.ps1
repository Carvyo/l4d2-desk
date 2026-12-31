#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Out, [ValidateSet('All','Host','Client','Probe')][string]$Target='All',[switch]$IncludeTestProvider)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$Out=[IO.Path]::GetFullPath($Out,$root)
$allowed=[IO.Path]::GetFullPath((Join-Path $root 'Scratch 临时\L4D2\'))
if(!$Out.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase) -or $Out -match '["%&!^|<>]'){ throw 'Select a build directory under Scratch 临时\L4D2.' }
for ($d=[IO.DirectoryInfo]::new($Out); $d; $d=$d.Parent){
    if($d.Exists -and ($d.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked output paths are not allowed.'}
}
$vswhere=Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(!$vs){throw 'Install Visual Studio C++ x86/x64 Build Tools and Windows SDK.'}
$vc=Join-Path $vs 'VC\Auxiliary\Build\vcvarsall.bat'
$bin=Join-Path $Out 'bin'
[IO.Directory]::CreateDirectory((Join-Path $bin 'DeskRender'))|Out-Null
function Invoke-NativeBuild([string]$Arch,[string]$Source,[string]$Product,[string]$Extra) {
    $obj=Join-Path $Out ("obj\"+$Arch)
    [IO.Directory]::CreateDirectory($obj)|Out-Null
    Push-Location -LiteralPath $obj
    try {
        $cpp=Join-Path $PSScriptRoot $Source
        $dest=Join-Path $bin $Product
        $command='call "'+$vc+'" '+$Arch+' >nul && set "TEMP='+$obj+'" && set "TMP='+$obj+'" && cl /nologo /std:c++17 /O2 /Oi /utf-8 /MT /W4 /WX /EHsc /permissive- /DUNICODE /D_UNICODE /D_WIN32_WINNT=0x0A00 /DNDEBUG /guard:cf "'+$cpp+'" /link /OUT:"'+$dest+'" /INCREMENTAL:NO /OPT:REF /OPT:ICF /GUARD:CF /DYNAMICBASE /NXCOMPAT /Brepro user32.lib d3d9.lib dxguid.lib shell32.lib advapi32.lib psapi.lib '+$Extra
        & $env:ComSpec /d /s /c $command
        if($LASTEXITCODE -ne 0){throw "Failed to compile $Source"}
    } finally {Pop-Location}
}
if($Target -in 'All','Host'){ Invoke-NativeBuild x64 'Host.cpp' 'DeskRender\DeskRender64.exe' '/SUBSYSTEM:CONSOLE' }
if($Target -in 'All','Client'){ Invoke-NativeBuild x86 'Client.cpp' 'dxvk_d3d9.dll' ('/DLL /DEF:"'+$PSScriptRoot+'\Client.def" /IMPLIB:client.lib') }
if($Target -in 'All','Probe'){ Invoke-NativeBuild x86 'Probe.cpp' 'DeskProbe32.exe' '/SUBSYSTEM:CONSOLE /LARGEADDRESSAWARE d3dcompiler.lib' }
if($IncludeTestProvider){
    Invoke-NativeBuild x64 '..\Tests\RejectedProvider.cpp' 'RejectedProvider.dll' '/DLL /IMPLIB:negative.lib'
    Invoke-NativeBuild x86 '..\Tests\HintChecks.cpp' 'HintChecks32.exe' '/SUBSYSTEM:CONSOLE'
    Invoke-NativeBuild x64 '..\Tests\HintChecks.cpp' 'HintChecks.exe' '/SUBSYSTEM:CONSOLE'
    Invoke-NativeBuild x64 '..\Tests\TextureReader.cpp' 'TextureReader64.exe' '/SUBSYSTEM:CONSOLE'
    Invoke-NativeBuild x86 '..\Tests\WriteQueue.cpp' 'WriteQueue32.exe' '/SUBSYSTEM:CONSOLE'
    Invoke-NativeBuild x64 '..\Tests\WriteQueue.cpp' 'WriteQueue64.exe' '/SUBSYSTEM:CONSOLE'
}
