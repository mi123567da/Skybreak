param(
    [string]$Project = (Join-Path $PSScriptRoot '..')
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Project).Path
$utf8 = [System.Text.UTF8Encoding]::new($false, $true)

$files = @(
    'Game\Assets\Skybreak\ConsoleUI.cs',
    'Game\Assets\Skybreak\Relay.cs',
    'Game\Assets\Skybreak\Room.cs',
    'Game\Assets\Skybreak\Visor.cs',
    'Game\Assets\Skybreak\Cockpit.cs',
    'Tools\Play.txt'
)

foreach($relative in $files){
    $path = Join-Path $root $relative
    $text = $utf8.GetString([IO.File]::ReadAllBytes($path))
    if($text.Contains([char]0xfffd)){ throw "Replacement character found in $relative" }
    if($text.Contains([char]0)){ throw "NUL character found in $relative" }
}

function Read-ProjectText([string]$relative){
    return $utf8.GetString([IO.File]::ReadAllBytes((Join-Path $root $relative)))
}

$ui = Read-ProjectText 'Game\Assets\Skybreak\ConsoleUI.cs'
$relay = Read-ProjectText 'Game\Assets\Skybreak\Relay.cs'
$room = Read-ProjectText 'Game\Assets\Skybreak\Room.cs'
$visor = Read-ProjectText 'Game\Assets\Skybreak\Visor.cs'
$cockpit = Read-ProjectText 'Game\Assets\Skybreak\Cockpit.cs'
$play = Read-ProjectText 'Tools\Play.txt'

$required = @(
    @($ui, '第一次起飞'), @($ui, '开始练习'), @($ui, '完整操作指南'),
    @($ui, '默认 3 个机器人'), @($ui, '正在连接'), @($ui, '武器库'), @($ui, '狙击开火模式'),
    @($relay, 'introSeen'), @($relay, '团队分队'),
    @($room, '地址格式不对'), @($room, '版本不一致'), @($room, '连接超时'),
    @($visor, '本局无胜者'), @($cockpit, '本无第'),
    @($play, '首次进入会看到“第一次起飞”提示')
)
foreach($entry in $required){
    if(!$entry[0].Contains($entry[1])){ throw "Missing localized text: $($entry[1])" }
}

if($ui.Contains('Button("快速开战","VS  AI"')){ throw 'Old English quick-play hint remains' }
if($ui.Contains('Button("加入房间","JOIN"')){ throw 'Old English join hint remains' }

# The match HUD only draws glyphs explicitly requested from its dynamic font.
$alphabet = [regex]::Match($cockpit, '(?s)const string GlyphSet\s*=(.*?);').Groups[1].Value
$summary = [regex]::Match($relay, '(?s)internal string GetPodiumSummaryText\(\).*?\n        }').Value
$hudText = -join ([regex]::Matches($visor + $summary, '"([^"\r\n]*)"') | ForEach-Object { $_.Groups[1].Value })
$missing = ($hudText.ToCharArray() | Where-Object { !$alphabet.Contains([string]$_) } | Sort-Object -Unique) -join ''
if (!$alphabet -or !$summary -or $missing) { throw "Unregistered match HUD characters [$missing]" }

# All coordinates below are the virtual 1440x900 canvas used by ConsoleUI.cs.
# Recalculate the canvas for common small windows and ensure every interactive
# rectangle remains visible after the same scale transform used by the game.
$screens = @(@(640,360), @(800,600), @(1280,720), @(1920,1080))
foreach($screen in $screens){
    $sw = [double]$screen[0]
    $sh = [double]$screen[1]
    $scale = [Math]::Min($sw / 1440.0, $sh / 900.0)
    $w = $sw / $scale
    $h = $sh / $scale
    function Assert-Rect([double]$x,[double]$y,[double]$rw,[double]$rh,[string]$name,[double]$canvasW,[double]$canvasH){
        if($x -lt 0 -or $y -lt 0 -or $x + $rw -gt $canvasW + 0.01 -or $y + $rh -gt $canvasH + 0.01){
            throw "$name is outside ${canvasW}x${canvasH} at $($screen -join 'x')"
        }
    }

    $introW = 760; $introH = 520
    $introX = ($w - $introW) / 2; $introY = ($h - $introH) / 2
    Assert-Rect $introX $introY $introW $introH 'first-run intro' $w $h
    $cell = ($introW - 84 - 24) / 3
    for($i = 0; $i -lt 3; $i++){
        Assert-Rect ($introX + 42 + ($cell + 12) * $i) ($introY + 145) $cell 151 "intro card $i" $w $h
    }
    Assert-Rect ($introX + 42) ($introY + $introH - 86) 300 58 'intro practice button' $w $h
    Assert-Rect ($introX + 366) ($introY + $introH - 86) 300 58 'intro guide button' $w $h

    $menuY = $h * .5 - 308
    $mainMenuTop = $menuY + 201
    Assert-Rect 58 $mainMenuTop 414 70 'quick-play button' $w $h
    Assert-Rect 58 ($mainMenuTop + 380) 414 50 'exit button' $w $h
    $panelY = $menuY + 133
    Assert-Rect 58 ($panelY + 433) 414 56 'panel back button' $w $h
    Assert-Rect ($w * .5 - 143) ($h * .5 + 20) 286 62 'connection cancel button' $w $h
    Assert-Rect 58 ($h - 110) ([Math]::Min(720, $w - 58)) 44 'notice banner' $w $h
}

Write-Output "Localization, UTF-8, and low-resolution layout checks passed for $($screens.Count) window sizes."
