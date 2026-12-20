param(
    [string]$Project = (Join-Path $PSScriptRoot '..')
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Project).Path
$tool = Join-Path $root 'Tools\Replay\Inspect-SkybreakRecord.ps1'
$temp = Join-Path $PSScriptRoot ('.record-' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($temp)
$record = Join-Path $temp 'sample.skylog'
try {
    @(
        '{"type":"header","format":1,"version":"0.2.2","stage":2,"sector":"HARBOR 24","goal":12,"players":[{"id":1,"name":"HOST"}]}'
        '{"type":"round_start","t":0,"round":1}'
        '{"type":"snapshot","t":0.04,"round":1,"players":[]}'
        '{"type":"shot","t":0.08,"id":1,"gun":0}'
        '{"type":"damage","t":0.08,"attacker":1,"victim":2,"amount":24,"died":false}'
        '{"type":"kill","t":0.08,"attacker":1,"victim":2,"head":false}'
        '{"type":"footer","t":0.08,"events":4}'
        '{"type":"broken"'
    ) | Set-Content -LiteralPath $record -Encoding utf8
    $json = & pwsh -NoProfile -File $tool -InputPath $record -Json 3>$null
    if ($LASTEXITCODE -ne 0) { throw 'Record inspector exited with a failure.' }
    $summary = $json | ConvertFrom-Json
    if ($summary.stage -ne 2 -or $summary.rounds -ne 1 -or $summary.snapshots -ne 1 -or
        $summary.shots -ne 1 -or $summary.damage -ne 1 -or $summary.kills -ne 1 -or
        !$summary.closed -or !$summary.partialFinalLine) {
        throw ('Unexpected record summary: ' + ($summary | ConvertTo-Json -Compress))
    }
    & pwsh -NoProfile -File $tool -InputPath $record -Json -Strict 3>$null 1>$null 2>$null
    if ($LASTEXITCODE -eq 0) { throw 'Strict record inspection accepted a damaged final line.' }
    Write-Output "PASS record inspector recovered $($summary.validEvents) complete lines and marked the damaged final line"
}
finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force -Recurse }
}
