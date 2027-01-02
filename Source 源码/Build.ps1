#Requires -Version 7.0
<#
    Run in PowerShell 7 on Windows x64. No restore, dependency downloads or application installs.
    -English sets English as the default for a fresh portable folder. Both builds can switch languages.
    -VerifyPortable checks both languages, import routing, release metadata, demo campaigns, embedded files, texture reader and write queues.
    It needs no game data and never deploys or launches the game. Use this switch by itself.
    -VerifyRender checks an isolated game directory, argument rejection, D3D9 texture writes, HUD edits and renderer lifecycle. It does not launch L4D2.
    -VerifyRenderLarge adds a 4160 MiB system-texture stress test. A low-memory system will skip the large allocation.
    -VerifyGenerated accepts a JS-MODS directory as input for offline, isolated regression tests.
    -PlatformLibrary can supply the reviewed Windows platform separately during testing.
    -VerifyLocal and -VerifyRemovalCopy require L4D2_DESK_TEST_ROOT and the historical test collection.
    -VerifyRemovalCopy additionally tests the entire reviewed set in a new isolated replica.
    This separate opt-in can use several GB in the test folder. No Steam or game process is launched.
#>
[CmdletBinding()]
param(
    [string]$OutputDirectory,
    [switch]$English,
    [switch]$VerifyLocal,
    [switch]$VerifyRender,
    [switch]$VerifyRenderLarge,
    [string]$VerifyGenerated,
    [string]$PlatformLibrary,
    [switch]$VerifyRemovalCopy,
    [switch]$VerifyPortable
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or -not [Environment]::Is64BitOperatingSystem) { throw '此项目需要 Windows x64。' }
if ($VerifyRenderLarge) { $VerifyRender = $true }
if ($VerifyPortable -and ($VerifyLocal -or $VerifyRemovalCopy -or $VerifyRender -or $VerifyGenerated -or $PlatformLibrary)) {
    throw '请单独使用 -VerifyPortable。它只运行不依赖游戏的检查。'
}
if ($VerifyLocal -or $VerifyRemovalCopy) {
    $fixture = $env:L4D2_DESK_TEST_ROOT
    if ($fixture -notmatch '^[a-zA-Z]:\\' -or
        !(Test-Path -LiteralPath (Join-Path $fixture 'left4dead2.exe') -PathType Leaf) -or
        !(Test-Path -LiteralPath (Join-Path $fixture 'left4dead2\gameinfo.txt') -PathType Leaf)) {
        throw '旧样本回归需要 L4D2_DESK_TEST_ROOT 指向配套的游戏目录。普通构建或 -VerifyRender 无需游戏。'
    }
}
$source = $PSScriptRoot
$root = [IO.Path]::GetDirectoryName($source)
$scratch = Join-Path $root 'Scratch 临时\L4D2'
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $scratch ('Build 构建 ' + (Get-Date -Format 'yyyy-MM-dd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,6))
}
$out = [IO.Path]::GetFullPath($OutputDirectory,$root).TrimEnd('\')
if (-not $out.StartsWith($scratch+'\',[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $out)) {
    throw '请选择 Scratch 临时\L4D2 下尚不存在的新目录，不可覆盖旧构建。'
}
$cursor = [IO.DirectoryInfo]::new($out)
while ($null -ne $cursor) {
    if ($cursor.Exists -and (($cursor.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)) {
        throw '输出目录或父目录不能为链接。'
    }
    $cursor = $cursor.Parent
}
$dotnet = (Get-Command dotnet.exe -CommandType Application | Select-Object -First 1).Source
if (-not (Test-Path -LiteralPath 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationFramework.dll')) {
    throw '找不到本项目使用的 .NET Framework x64 WPF 运行库。'
}
$temp = Join-Path $out 'Work 临时'
$product = Join-Path $out 'App 便携版'
[IO.Directory]::CreateDirectory($temp) | Out-Null
[IO.Directory]::CreateDirectory($product) | Out-Null
$environmentBefore = @{}
$buildEnvironment = @{ TEMP=$temp; TMP=$temp; TMPDIR=$temp; DOTNET_CLI_HOME=$temp; DOTNET_CLI_TELEMETRY_OPTOUT='1'; DOTNET_NOLOGO='1' }

function Invoke-DeskCompiler([string]$ClassName,[string]$Executable) {
    $parameters = @('/noconfig','@Source 源码\Build.rsp',"/main:L4D2Desk.$ClassName","/out:$Executable")
    $parameters += @("/resource:$render\dxvk_d3d9.dll,DeskRender.x86","/resource:$render\DeskRender\DeskRender64.exe,DeskRender.x64","/resource:$render\DeskProbe32.exe,DeskRender.test")
    if ($ClassName -eq 'Desktop') { $parameters += '/target:winexe' }
    else {
        $parameters += @('/target:exe','/define:VERIFICATION','Source 源码\Tests\Verify.cs','Source 源码\Tests\CampaignChecks.cs','Source 源码\Tests\VolumeChecks.cs','Source 源码\Tests\PhaseTwo.cs',
            'Source 源码\Plugins\PluginRuleChecks.cs','Source 源码\Checklist\AddonListChecks.cs')
        if ($ClassName -in 'LanguageChecks','SourceChecks','UpdateChecks') { $parameters += "Source 源码\Tests\$ClassName.cs" }
        if ($ClassName -in 'RenderChecks','RecoveryChecks','SessionChecks') { $parameters += "Source 源码\Tests\$ClassName.cs" }
        if ($ClassName -eq 'RenderChecks') { $parameters += 'Source 源码\Tests\MaterialChecks.cs' }
        if ($ClassName -eq 'RemovalMirror') { $parameters += 'Source 源码\Tests\RemovalMirror.cs' }
        if ($ClassName -eq 'PhaseThree') { $parameters += @('Source 源码\Tests\PhaseThree.cs','Source 源码\Tests\PhaseFour.cs','Source 源码\Tests\PhaseFive.cs','Source 源码\Tests\PhaseSix.cs') }
    }
    & $dotnet $compiler @parameters
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $Executable -PathType Leaf)) {
        throw "编译失败  $ClassName"
    }
}

function Invoke-DeskVerification([string]$Executable,[string[]]$Arguments,[string]$Log) {
    & $Executable @Arguments 2>&1 | Out-File -LiteralPath $Log -Encoding utf8
    $result = $LASTEXITCODE
    if ($result -ne 0) {
        Get-Content -LiteralPath $Log -Tail 12 | Write-Host
        throw "验收失败，详见 $Log"
    }
    Get-Content -LiteralPath $Log -Tail 1 | Write-Host
}

function Invoke-DeskReaderChecks {
    & (Join-Path $source 'Tests\TextureFixture.ps1') -Native $native -Burst
    Invoke-DeskVerification (Join-Path $render 'HintChecks32.exe') @() (Join-Path $out 'HintChecks32.log')
    Invoke-DeskVerification (Join-Path $render 'HintChecks.exe') @() (Join-Path $out 'HintChecks.log')
    Invoke-DeskVerification (Join-Path $render 'TextureReader64.exe') @() (Join-Path $out 'TextureReader.log')
    foreach($bits in 32,64) {
        Invoke-DeskVerification (Join-Path $render "WriteQueue$bits.exe") @() (Join-Path $out "WriteQueue$bits.log")
    }
}

function Test-DeskResources {
    $manifest = [ordered]@{
        'Shell.xaml'          = Join-Path $source 'Shell.xaml'
        'Help.txt'            = Join-Path $source 'Help.txt'
        'Help.en.txt'         = Join-Path $source 'Help.en.txt'
        'English.tsv'         = Join-Path $source 'UI\English.tsv'
        'Horde.nut'           = Join-Path $source 'Features\Horde.nut'
        'Install.tsv'         = Join-Path $source 'Catalog\Install.tsv'
        'LegacyCatalog.tsv'   = Join-Path $source 'Catalog\LegacyCatalog.tsv'
        'WorkshopCatalog.tsv' = Join-Path $source 'Workshop\WorkshopCatalog.tsv'
        'DeskRender.x86'      = Join-Path $render 'dxvk_d3d9.dll'
        'DeskRender.x64'      = Join-Path $render 'DeskRender\DeskRender64.exe'
        'DeskRender.test'     = Join-Path $render 'DeskProbe32.exe'
    }
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($app))
    if ((Compare-Object @($manifest.Keys) @($assembly.GetManifestResourceNames()) -CaseSensitive) -or
        $assembly.GetType('L4D2Desk.Verify',$false) -or $assembly.GetType('L4D2Desk.PhaseThree',$false)) {
        throw '正式程序内嵌资源或测试入口异常。'
    }
    foreach ($entry in $manifest.GetEnumerator()) {
        $stream=$assembly.GetManifestResourceStream($entry.Key)
        try {
            if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $entry.Value).Hash) {
                throw "内嵌资源与构建输入不一致  $($entry.Key)"
            }
        } finally { $stream.Dispose() }
    }
    Write-Host "PASS $($manifest.Count) embedded resources"
}

Push-Location -LiteralPath $root
try {
    foreach ($name in $buildEnvironment.Keys) {
        $environmentBefore[$name]=[Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name,$buildEnvironment[$name])
    }
    $sdks = & $dotnet --list-sdks
    if ($LASTEXITCODE -ne 0) { throw '无法列出本机 .NET SDK。' }
    $compiler = $sdks | ForEach-Object {
        if ($_ -match '^(\d+\.\d+\.\d+\S*)\s+\[([^\]]+)\]') {
            $path = Join-Path $Matches[2] $Matches[1] 'Roslyn\bincore\csc.dll'
            if (Test-Path -LiteralPath $path -PathType Leaf) { $path }
        }
    } | Select-Object -Last 1
    if (-not $compiler) { throw '构建需要带 Roslyn C# 编译器的本地 .NET SDK。' }
    Write-Host "Compiler  $compiler"
    $native = Join-Path $temp 'Render'
    & (Join-Path $source 'Bridge\Build-Render.ps1') -Out $native -IncludeTestProvider:($VerifyRender -or $VerifyPortable)
    $render = Join-Path $native 'bin'
    $app = Join-Path $product 'L4D2Desk.exe'
    Invoke-DeskCompiler 'Desktop' $app
    Copy-Item -LiteralPath (Join-Path $source 'Help.txt') -Destination (Join-Path $product '使用说明.txt')
    Copy-Item -LiteralPath (Join-Path $source 'Help.en.txt') -Destination (Join-Path $product 'User Guide.txt')
    if ($English) {
        [IO.File]::WriteAllText((Join-Path $product 'Language.txt'),"en`n",[Text.UTF8Encoding]::new($false))
    }
    foreach ($notice in @('LICENSE','NOTICE.txt')) {
        $file=Join-Path $root $notice
        if (Test-Path -LiteralPath $file -PathType Leaf) {
            Copy-Item -LiteralPath $file -Destination $product
        }
    }
    if ($VerifyPortable) {
        $tests = Join-Path $out 'Tests 验收'
        [IO.Directory]::CreateDirectory($tests) | Out-Null
        $test = Join-Path $tests 'Verify.exe'
        Invoke-DeskCompiler 'Verify' $test
        Invoke-DeskVerification $test @($tests) (Join-Path $out 'Verify.log')
        foreach ($name in 'SourceChecks','UpdateChecks','LanguageChecks') {
            $check = Join-Path $tests "$name.exe"
            Invoke-DeskCompiler $name $check
            Invoke-DeskVerification $check @() (Join-Path $out "$name.log")
        }
        Test-DeskResources
        Invoke-DeskReaderChecks
    }
    if ($VerifyLocal -or $VerifyGenerated -or $VerifyRender) {
        $tests = Join-Path $out 'Tests 验收'
        [IO.Directory]::CreateDirectory($tests) | Out-Null
        $suites = @('Verify')
        if ($VerifyRender) { $suites += @('RenderChecks','RecoveryChecks','SessionChecks') }
        if ($VerifyLocal) { $suites += 'PhaseTwo' }
        $suites += 'PhaseThree'
        foreach ($name in $suites) {
            $test = Join-Path $tests "$name.exe"
            Invoke-DeskCompiler $name $test
            $parameters = @($tests)
            if ($name -eq 'Verify' -and $VerifyLocal) { $parameters += '--local' }
            if ($name -ne 'PhaseThree' -or $VerifyLocal) { Invoke-DeskVerification $test $parameters (Join-Path $out "$name.log") }
            if ($name -eq 'PhaseThree' -and $VerifyGenerated) {
                $inputs = @($tests, '--generated', $VerifyGenerated)
                if ($PlatformLibrary) { $inputs += $PlatformLibrary }
                Invoke-DeskVerification $test $inputs (Join-Path $out 'Generated.log')
            }
        }
        if ($VerifyRender) {
            $probe = Join-Path $render 'DeskProbe32.exe'
            $guardLog = Join-Path $out 'EntryChecks.log'
            foreach ($invalid in @(
                @('-vulkan','-windowed'),
                @('-insecure','-vulkan','-windowed','-secure'),
                @('-insecure','-vulkan'),
                @('-insecure','-vulkan','-windowed','-fullscreen'),
                @('-insecure','-windowed'),
                @('-insecureFlag','-vulkan','-windowed')
            )) {
                $answer = & $probe --expect-closed @invalid
                if ($LASTEXITCODE -ne 0 -or $answer -ne 'PASS guarded entry') { throw "渲染入口未拒绝无效参数  $invalid" }
                "$answer  $invalid" | Add-Content -LiteralPath $guardLog -Encoding utf8
            }
            # Never stage these failure fixtures in a game folder or in the shipped EXE.
            $reject = Join-Path $temp 'BackendChecks'
            $private = Join-Path $reject 'DeskRender'
            [IO.Directory]::CreateDirectory($private) | Out-Null
            foreach($file in @('dxvk_d3d9.dll','DeskProbe32.exe','DeskRender\DeskRender64.exe')) {
                [IO.File]::Copy((Join-Path $render $file),(Join-Path $reject $file))
            }
            foreach($reason in @('missing verified Vulkan provider','graphics device verification failed')) {
                if ($reason -eq 'graphics device verification failed') {
                    [IO.File]::Copy((Join-Path $render 'RejectedProvider.dll'),(Join-Path $private 'DeskVk64.dll'))
                }
                & (Join-Path $reject 'DeskProbe32.exe') -insecure -windowed -vulkan -desk-vulkan 2>&1 |
                    Out-File -LiteralPath (Join-Path $reject "$reason.log") -Encoding utf8
                $code = $LASTEXITCODE
                $hostText = Get-Content -LiteralPath (Join-Path $private 'host.log') -Raw
                if ($code -ne 1 -or $hostText.Contains('verified backend=') -or !$hostText.Contains($reason)) {
                    throw "Unexpected result testing $reason"
                }
                "PASS rejected $reason" | Add-Content -LiteralPath $guardLog -Encoding utf8
            }
            Invoke-DeskReaderChecks
            Invoke-DeskVerification $probe @('--channel-test','-insecure','-windowed','-vulkan') (Join-Path $out 'DeviceTimeout.log')
            Invoke-DeskVerification $probe @('--replay-test','-insecure','-windowed','-vulkan') (Join-Path $out 'Replay.log')
            Invoke-DeskVerification $probe @('--warmup-test','-insecure','-windowed','-vulkan','-desk-warmup') (Join-Path $out 'Warmup.log')
            $hintLog = Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') | Where-Object { $_ -match 'textures queued=' } | Select-Object -Last 1
            # Up to 14 first uses, then up to 8 reused images after explicit
            # evictions. Seven of the 15 bound images are rebound by the game.
            $hintCount = [regex]::Match([string]$hintLog,'textures queued=19 hints=(\d+) bytes=(\d+) .*?stopped=(\d) .*?requeued=(\d+) reused=(\d+)$')
            if (!$hintCount.Success) { throw "Incomplete texture test counters $hintLog" }
            $totalHints = [int]$hintCount.Groups[1].Value
            $reusedHints = [int]$hintCount.Groups[5].Value
            if ($totalHints -lt $reusedHints -or $totalHints-$reusedHints -gt 14 -or $reusedHints -gt 8 -or
                [long]$hintCount.Groups[2].Value -ne $totalHints*348160 -or
                ($hintCount.Groups[3].Value -eq '0' -and [int]$hintCount.Groups[4].Value -ne 30)) {
                throw "Unexpected texture candidates or stale hints $hintLog"
            }
            $geometryLog = Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') | Where-Object { $_ -match 'geometry queued=' } | Select-Object -Last 1
            $geometry = [regex]::Match([string]$geometryLog,'geometry queued=21 requeued=(\d+) hints=(\d+) bytes=(\d+)$')
            if (!$geometry.Success -or [int]$geometry.Groups[2].Value -gt 16 -or
                [long]$geometry.Groups[3].Value -gt 31744 -or
                ($hintCount.Groups[3].Value -eq '0' -and [int]$geometry.Groups[1].Value -ne 36)) {
                throw "Unexpected buffer candidates or stale hints $geometryLog"
            }
            $programLog = Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') | Where-Object { $_ -match 'programs candidates=' } | Select-Object -Last 1
            $pool = [regex]::Match([string]$programLog,'programs candidates=(\d+) saved=(\d+) reused=(\d+) bound=(\d+) rejected=(\d+) expired=\d+ pressure=(\d+) blocks=1 peak=(\d+) size=\d+ bytes=(\d+)$')
            if (!$pool.Success -or [int]$pool.Groups[3].Value -gt [int]$pool.Groups[2].Value -or
                [int]$pool.Groups[4].Value -gt [int]$pool.Groups[3].Value -or
                [int]$pool.Groups[7].Value -gt 1536 -or [int]$pool.Groups[8].Value -gt 8MB -or
                ([int]$pool.Groups[6].Value -eq 0 -and
                    ([int]$pool.Groups[3].Value -lt 1 -or [int]$pool.Groups[5].Value -lt 2))) {
                throw "Unexpected released shader counters $programLog"
            }
            @($hintLog,$geometryLog,$programLog) | Add-Content -LiteralPath (Join-Path $out 'Warmup.log')
            # Reload bound SM2 and SM3 programs after the old retention window.
            $historyLog = Join-Path $out 'ShaderLifetime.log'
            Invoke-DeskVerification $probe @('--history-test','-insecure','-windowed','-vulkan','-desk-warmup') $historyLog
            $counts = Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') |
                Where-Object { $_ -match ' (warmPrograms saved|programs candidates)=' } | Select-Object -Last 2
            $counts | Add-Content -LiteralPath $historyLog -Encoding utf8
            $hot = [regex]::Match([string]$counts[0],'warmPrograms saved=(\d+) aged=(\d+) two=(\d+) expiry=(\d+) lost=(\d+) peak=(\d+)$')
            $programTotals = [regex]::Match([string]$counts[1],'programs candidates=\d+ saved=\d+ reused=(\d+) bound=(\d+) rejected=\d+ expired=\d+ pressure=(\d+) blocks=1 peak=(\d+) size=0 bytes=0$')
            if (!$hot.Success -or !$programTotals.Success -or [int]$hot.Groups[6].Value -gt 256 -or [int]$programTotals.Groups[4].Value -gt 1536 -or
                [int]$hot.Groups[2].Value -gt [int]$programTotals.Groups[2].Value -or [int]$hot.Groups[3].Value -gt [int]$programTotals.Groups[1].Value -or
                ([int]$programTotals.Groups[3].Value -eq 0 -and ([int]$hot.Groups[2].Value -lt 4 -or [int]$hot.Groups[3].Value -lt 2 -or
                    [int]$hot.Groups[4].Value -lt 1 -or [int]$hot.Groups[5].Value -lt 1 -or [int]$hot.Groups[6].Value -ne 256))) {
                throw "Unexpected program lifetime, state-block retention or cache size. See $historyLog"
            }
            Invoke-DeskVerification $probe @('--drain-test','-insecure','-windowed','-vulkan','-desk-warmup') (Join-Path $out 'ManagedRelease.log')
            # Low-memory and unidentified adapters must pass the same pixel checks on the normal path.
            $redrawLog = Join-Path $out 'Redraw.log'
            Invoke-DeskVerification $probe @('--redraw-test','-insecure','-windowed','-vulkan','-desk-warmup') $redrawLog
            $copies = Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') |
                Where-Object { $_ -match ' redraw (replays|slots|enabled)=' } | Select-Object -Last 3
            $copies | Add-Content -LiteralPath $redrawLog -Encoding utf8
            $finalCopies = [regex]::Match([string]$copies[-1],'redraw enabled=[01] .* live=0 bytes=0 peak=(\d+) scratch=(\d+) misses=0 ')
            if (!$finalCopies.Success -or [long]$finalCopies.Groups[1].Value -gt 2GB -or
                [long]$finalCopies.Groups[2].Value -gt 96MB -or
                !(Select-String -LiteralPath $redrawLog -SimpleMatch 'PASS redraw colors' -Quiet)) {
                throw "Unexpected redraw pixels, copies or memory bounds. See $redrawLog"
            }
            $initialLog=Join-Path $out 'FirstWrites.log'
            $unplannedLog=Join-Path $out 'FirstWritesDefault.log'
            Invoke-DeskVerification $probe @('--initial-test','-insecure','-windowed','-vulkan') $unplannedLog
            Invoke-DeskVerification $probe @('--initial-test','-insecure','-windowed','-vulkan','-desk-warmup') $initialLog
            if (!(Select-String -LiteralPath $initialLog -Pattern 'PASS first writes, .* fresh=1' -Quiet) -or
                !(Select-String -LiteralPath $unplannedLog -Pattern 'PASS first writes, .* fresh=0' -Quiet)) {
                throw 'Initial writes and HUD-region validation did not finish.'
            }
            Invoke-DeskVerification $probe @('--lanes-test','-insecure','-windowed','-vulkan') (Join-Path $out 'ReplayOrder.log')
            $streamLog=Join-Path $out 'TextureProbe.log'
            Invoke-DeskVerification $probe @('--stream-test','-insecure','-windowed','-vulkan','-desk-hd') $streamLog
            $clientLog=Get-Content -LiteralPath (Join-Path $render 'DeskRender\client.log') -Raw
            $hostLog=Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') -Raw
            if ($clientLog -notmatch 'session frames=[1-9]\d* .*size=352x256 changes=1\r?\n[^\n]*writer ok host=(\d+)' -or
                $hostLog -notmatch ('writer ok host='+$Matches[1]+'\b')) { throw 'Reset 后缺少有效的画面尺寸、累计统计或双端回执。' }
            $residency=Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') | Where-Object {$_ -match ' hd cold='} | Select-Object -Last 1
            $sources=Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') | Where-Object {$_ -match ' hd source '} | Select-Object -Last 1
            $prefetch=Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') | Where-Object {$_ -match ' hd prefetch '} | Select-Object -Last 1
            $background=Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') | Where-Object {$_ -match ' hd reader '} | Select-Object -Last 1
            if(!$background -or $background -notmatch 'reserved=0 failures=0 skipped=1 '){
                throw "后台读取或小图筛选异常  $background"
            }
            if(!$prefetch -or $prefetch -notmatch 'requests=2 ready=([0-2]) prepared=1 used=1 fallback=([3-5]) ' -or
                ([int]$Matches[1]+[int]$Matches[2]) -ne 5){
                throw "异常的异步预取读数  $prefetch"
            }
            if(!$sources -or $sources -notmatch 'local=4 workshop=2 readLocal=4 readWorkshop=1 early=0 readEarly=0 '){
                throw "异常的纹理来源读数  $sources"
            }
            if(!$residency -or $residency -notmatch 'cold=0 bytes=0 .*matched=7 evicted=6 idle=0 restored=5 .*expired=1 .*errors=0$'){
                throw "异常的按需加载读数  $residency"
            }
            Add-Content -LiteralPath $streamLog -Value @($background,$sources,$prefetch,$residency) -Encoding utf8
            $burstLog=Join-Path $out 'TextureBurst.log'
            Invoke-DeskVerification $probe @('--burst-test','-insecure','-windowed','-vulkan','-desk-hd') $burstLog
            $burst=Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') |
                Where-Object {$_ -match ' hd (reader |reserve |prefetch |cold=|source )'}|Select-Object -Last 5
            if(!($burst -match 'matched=20 evicted=20 idle=0 restored=20 restoredBytes=61276160 expired=0 .*errors=0$') -or
               !($burst -match 'hd prefetch requests=[1-9]') -or !($burst -match 'failures=0 ')){
                throw "整批纹理恢复验证失败  $burst"
            }
            $blank=$burst | Where-Object {$_ -match ' hd reserve '} | Select-Object -Last 1
            if(!$blank -or $blank -notmatch 'bytes=0 peak=(\d+) prepared=\d+ used=[1-9]' -or [long]$Matches[1] -gt 10212693){
                throw "备用纹理空间验证失败  $blank"
            }
            Add-Content -LiteralPath $burstLog -Value $burst -Encoding utf8
            $seriesLog=Join-Path $out 'TextureGroup.log'
            Invoke-DeskVerification $probe @('--group-test','-insecure','-windowed','-vulkan','-desk-hd') $seriesLog
            $series=Get-Content -LiteralPath (Join-Path $render 'DeskRender\host.log') |
                Where-Object {$_ -match ' hd (reader |reserve |group |prefetch |cold=)'}|Select-Object -Last 5
            if(!($series -match 'matched=10 evicted=10 idle=0 restored=10 restoredBytes=30638080 expired=0 .*errors=0$') -or
               !($series -match 'hd group requests=[1-9]') -or !($series -match 'hd reader .*reserved=0 failures=0 ')){
                throw "同包分批预取验证失败  $series"
            }
            Add-Content -LiteralPath $seriesLog -Value $series -Encoding utf8
            if ($VerifyRenderLarge) {
                $stressLog = Join-Path $out 'Native.log'
                Invoke-DeskVerification $probe @('--large','-insecure','-windowed','-vulkan') $stressLog
                if (Select-String -LiteralPath $stressLog -SimpleMatch 'SKIP large') {
                    Write-Warning '当前可用物理内存或提交空间不足 12 GiB，已跳过 4160 MiB 压力测试。'
                } elseif (-not (Select-String -LiteralPath $stressLog -SimpleMatch 'PASS x64 260')) {
                    throw '缺少 4160 MiB 纹理回读结果。'
                }
            }
        }
        $smoke = Join-Path $out 'Smoke 启动'
        [IO.Directory]::CreateDirectory($smoke) | Out-Null
        Copy-Item -LiteralPath $app -Destination (Join-Path $smoke 'L4D2Desk.exe')
        $refs = @(Get-Content -LiteralPath (Join-Path $source 'Build.rsp') -Encoding utf8 | Where-Object { $_ -match '^/(lib:|r:|platform:|nostdlib|langversion:|utf8output)' })
        $test = Join-Path $smoke 'ReleaseSmoke.exe'
        & $dotnet $compiler '/nologo' '/noconfig' @refs "/out:$test" (Join-Path $source 'Tests\ReleaseSmoke.cs')
        if ($LASTEXITCODE -ne 0) { throw '无法编译独立启动测试。' }
        $launchArgs = @()
        if (-not $VerifyLocal) { $launchArgs += '--clean' }
        Invoke-DeskVerification $test $launchArgs (Join-Path $out 'ReleaseSmoke.log')
        if ($VerifyRender) {
            foreach ($language in 'zh-CN','en') {
                $dialogDir = Join-Path $smoke "Dialogs $language"
                [IO.Directory]::CreateDirectory($dialogDir) | Out-Null
                Copy-Item -LiteralPath $app -Destination (Join-Path $dialogDir 'L4D2Desk.exe')
                if ($language -eq 'en') { Set-Content -LiteralPath (Join-Path $dialogDir 'Language.txt') -Value 'en' -Encoding ascii }
                $uiTest = Join-Path $dialogDir 'RenderSmoke.exe'
                & $dotnet $compiler '/nologo' '/noconfig' @refs "/out:$uiTest" (Join-Path $source 'Tests\RenderSmoke.cs')
                if ($LASTEXITCODE -ne 0) { throw '无法编译渲染对话框测试。' }
                Invoke-DeskVerification $uiTest @('--dialogs',$language) (Join-Path $out "RenderDialogs-$language.log")
            }
        }
        $originals = [ordered]@{
            '0.6.0'='1F00DA5ADC95C7A1421AB5E2F17A0F060C2DBE34662228489CDF86E189A1106B'
            '0.7.0'='32CAC2B42B591F0A1B74E525E081CC678504DB5D9A8D622F43974CDC26423D89'
            '0.8.0'='33A8C604364E641B61FD41F5B7917699DE1C89236D17BF72B4A796DD4CAA2C42'
            '0.9.0'='498AEF3E4A18BE30AC9A3B669B1332359284E655BEA38E6801FDD3AD5CA299C2'
            '0.10.0'='F73DE361F321F2E298658E0C9267DB2E292A2345A70C81BDFB1FD64C1F05D8E9'
            '0.11.0'='CA73A6D6A40B860AC41A4F0C15614E7CAD4ACE62EF68A3B00FAB1AEB2C765147'
            '0.12.0'='FE519C0EAA6D3850B0C93AF19CB88CF2099FC30BEC0C64D0ECB736CA3C491E21'
            '0.12.1'='1E9897AECE65118C156D5F10AE5B7FA3F08865463A702F76EB3DAF2C8DC7BC9B'
            '0.13.0'='D65AB92E0FADF69BB4E319E82E9BC2DCC28B716CBD2C17687CFA915433FD9724'
            '0.14.0'='069D23E142549C0768433BF8DA5B0F839D877B26127EEC294289C778849FFA47'
            '0.14.1'='B553065652DA668353DB0848E94AD6CA3C752FB57DADD5551F479CF36F8B8946'
            '0.14.2'='A63A271FC71592FB2B1D70FD0D6784DF58270E1560550BCFE5AF818D0B09EA9A'
            '0.14.3'='5500B032C9638EDF56AD5F594C5A29A1EF169A9CFE9E3A3C7C20A344DF561197'
            '0.15.0'='5E91348B345672A0D64F8BC5B918684B72E6192E93520BA4E0C47A1A9DCBD409'
            '0.15.1'='C4DBF180271EBBF53617FEE814973F10441D1960EEF9DFDC515969FBF60D00B7'
            '0.15.2'='85660053E816AFA722DDFBAA3FC0C310CE61C9DB32916CE727DE79383EA61B76'
            '0.15.3'='A234A91714AEC48941CB9A65E13773B07E355A55179F443F739639B2E1EAC0F1'
            '0.15.4'='B22D3E7D6F6C3CA235BBD6B08933CC4536B47DA9F80BFF3632AADCBA0E37CAE3'
            '0.15.5'='37D956473F4EE6ABB363BBAE30C9E5150C39776EFECA47CB2192B003DC05ADF1'
            '0.15.6'='DB3056E96350B96FB0278F8FD77C7C3413CFFB7523EBC917B7490E197BD7C267'
            '0.15.7'='48D7B546CD51D713B4CAAAC04F8C25BEF59B21C10ED2F0A02F23949D97AD7D3D'
            '0.15.8'='9FC89FA5B556A2AB60EF9E90A738BF35074078955BFCA273E5E0A206023D0786'
            '0.15.9'='94DA183AA358799D899001AD638C68991C2065C0EB3CC1A6AC65B576346AE057'
            '0.16.0'='E087D8C676433964C41ECAF869AB72CB25E76EE8DFFCA3663893434B16415745'
        }
        foreach($release in $originals.Keys) {
            $edition = if ($release -in '0.15.2','0.15.3','0.15.4','0.15.5','0.15.6') { 'Preview 预览版' } else { 'Release 发布版' }
            # Keep previous binaries separate from the portable app. Support older workspaces too.
            $relative = "$edition $release\L4D2Desk.exe"
            $previous = Join-Path $root "Run-logs 运行记录\Archive 旧交付\$relative"
            if (!(Test-Path -LiteralPath $previous -PathType Leaf)) {
                $previous = Join-Path $root "Final 最终交付\$relative"
            }
            if (!(Test-Path -LiteralPath $previous -PathType Leaf) -or (Get-FileHash -LiteralPath $previous).Hash -ne $originals[$release]) {
                Write-Warning "原始 $release 程序不存在或指纹不符，已跳过该版本的升级验收。"
                continue
            }
            $upgradeRoot=Join-Path $out $release
            $before = Join-Path $upgradeRoot 'Upgrade\Before'
            $after = Join-Path $upgradeRoot 'Upgrade\After'
            [IO.Directory]::CreateDirectory($before) | Out-Null
            [IO.Directory]::CreateDirectory($after) | Out-Null
            $legacyApp = Join-Path $before 'L4D2Desk.exe'
            Copy-Item -LiteralPath $previous -Destination $legacyApp
            if ((Get-FileHash -LiteralPath $legacyApp).Hash -ne $originals[$release]) {
                throw "复制 $release 升级样本后校验失败。"
            }
            Copy-Item -LiteralPath $app -Destination (Join-Path $after 'L4D2Desk.exe')
            $runner = Join-Path $before 'UpgradeSmoke.exe'
            & $dotnet $compiler '/nologo' '/noconfig' @refs "/out:$runner" (Join-Path $source 'Tests\UpgradeSmoke.cs')
            if ($LASTEXITCODE -ne 0) { throw '无法编译升级测试。' }
            Copy-Item -LiteralPath $runner -Destination $after
            Invoke-DeskVerification $runner @() (Join-Path $upgradeRoot 'UpgradeBefore.log')
            Copy-Item -LiteralPath (Join-Path $before 'L4D2Desk-Data') -Destination (Join-Path $after 'L4D2Desk-Data') -Recurse
            Invoke-DeskVerification (Join-Path $after 'UpgradeSmoke.exe') @() (Join-Path $upgradeRoot 'UpgradeAfter.log')
        }

    }
    if ($VerifyRemovalCopy) {
        $replica = Join-Path $out 'Mirror'
        [IO.Directory]::CreateDirectory($replica) | Out-Null
        $verify = Join-Path $replica 'RemovalMirror.exe'
        Invoke-DeskCompiler 'RemovalMirror' $verify
        Invoke-DeskVerification $verify @($replica) (Join-Path $out 'RemovalMirror.log')
    }
    Write-Host "Product   $product"
    Write-Host "SHA-256   $((Get-FileHash -LiteralPath $app -Algorithm SHA256).Hash)"
}
finally {
    foreach ($name in $environmentBefore.Keys) { [Environment]::SetEnvironmentVariable($name,$environmentBefore[$name]) }
    Pop-Location
}
