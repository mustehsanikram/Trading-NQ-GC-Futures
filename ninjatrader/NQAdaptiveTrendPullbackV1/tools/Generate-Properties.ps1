# Generates Adapter/NQAdaptiveTrendPullbackV1.Properties.cs and docs/STRATEGY-PROPERTIES.md
# from one table so the NinjaScript properties and the documentation cannot drift.
# Table columns: Group|Name|Type|Default|Min|Max|Display name|Description|Optimize (Y/N)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$rows = @'
01. General|EnableLong|bool|true|||Enable Long Trading|Allow long entries.|N
01. General|EnableShort|bool|true|||Enable Short Trading|Allow short entries.|N
01. General|EnableDebugLogging|bool|false|||Enable Debug Logging|Write signal diagnostics for every evaluated bar to the NinjaScript Output window.|N
02. Position Sizing|Target1Quantity|int|1|1|100|Contracts for Target 1|Contracts in the first target leg (contracts).|N
02. Position Sizing|Target2Quantity|int|1|0|100|Contracts for Target 2|Contracts in the second target leg; 0 disables the T2 leg (contracts).|N
02. Position Sizing|MaxPositionSize|int|2|1|100|Maximum Position Size|Hard cap on total strategy position; Target 1 + Target 2 contracts must not exceed it (contracts).|N
03. Stops and Targets|Target1Ticks|int|40|1|500|Profit Target 1 (Ticks)|Distance of the first profit target from the actual fill price (ticks).|N
03. Stops and Targets|Target2Ticks|int|60|1|500|Profit Target 2 (Ticks)|Distance of the second profit target; must exceed Target 1 when Target 2 is used (ticks).|N
03. Stops and Targets|MaxStopLossTicks|int|80|1|80|Maximum Stop Loss (Ticks)|Largest allowed initial stop; trades needing a wider stop are rejected. Never above 80 (ticks).|Y
03. Stops and Targets|MinStopLossTicks|int|20|1|80|Minimum Stop Loss (Ticks)|Smallest initial stop used by the adaptive stop (ticks).|N
03. Stops and Targets|UseATRStop|bool|true|||Enable Adaptive ATR Stop|On: stop = max(ATR stop, structural stop, minimum). Off: stop = Maximum Stop Loss.|N
03. Stops and Targets|ATRStopMultiplier|double|1.5|0.1|5.0|ATR Stop Multiplier|ATR multiples used for the ATR-based stop distance (x ATR).|Y
03. Stops and Targets|SwingStopBufferTicks|int|2|0|20|Swing Stop Buffer (Ticks)|Extra distance beyond the pullback extreme for the structural stop (ticks).|N
04. Breakeven|EnableBreakEven|bool|true|||Enable Breakeven|Move the remaining stop to breakeven.|N
04. Breakeven|BreakEvenAfterTarget1|bool|true|||Move Stop After Target 1|On: breakeven only after Target 1 is confirmed filled. Off: after the trigger distance.|N
04. Breakeven|BreakEvenTriggerTicks|int|40|1|200|Breakeven Trigger (Ticks)|Favorable move that triggers breakeven when Move Stop After Target 1 is off (ticks).|N
04. Breakeven|BreakEvenOffsetTicks|int|2|0|20|Breakeven Offset (Ticks)|Ticks beyond the average entry where the breakeven stop is placed (ticks).|N
05. Trailing Stop|EnableTrailingStop|bool|false|||Enable Trailing Stop|Trail the protective stop once activated.|N
05. Trailing Stop|TrailingActivationTicks|int|40|1|200|Trailing Activation (Ticks)|Favorable move before trailing starts (ticks).|N
05. Trailing Stop|TrailingStopTicks|int|20|1|80|Trailing Distance (Ticks)|Distance between the best price since entry and the trailing stop (ticks).|N
05. Trailing Stop|TrailingStepTicks|int|4|1|40|Trailing Step (Ticks)|Minimum improvement before the stop is amended again (ticks).|N
06. Indicator Parameters|FastEMA|int|9|2|100|Fast EMA Period|Fast EMA length (bars).|Y
06. Indicator Parameters|SlowEMA|int|21|3|200|Slow EMA Period|Slow EMA length; must exceed the fast EMA (bars).|Y
06. Indicator Parameters|ATRPeriod|int|14|2|100|ATR Period|ATR length (bars).|N
06. Indicator Parameters|ADXPeriod|int|14|2|100|ADX Period|ADX length (bars).|N
06. Indicator Parameters|EnableADXFilter|bool|true|||Enable ADX Filter|Require trend strength from ADX.|N
06. Indicator Parameters|MinimumADX|double|25|5|60|Minimum ADX Strength|Lowest ADX that counts as a trend (ADX points).|Y
06. Indicator Parameters|EnableVWAPFilter|bool|true|||Enable Session VWAP Filter|Longs need close above, shorts below the bar-based session VWAP (approximation, not trade-level VWAP).|N
06. Indicator Parameters|EnableRSIFilter|bool|false|||Enable RSI Filter|Require RSI confirmation on the signal bar.|N
06. Indicator Parameters|RSIPeriod|int|14|2|100|RSI Period|RSI length (bars).|N
06. Indicator Parameters|RSIOverbought|int|70|50|99|RSI Overbought Level|Longs need RSI above 50 and below this level (RSI points).|N
06. Indicator Parameters|RSIOversold|int|30|1|50|RSI Oversold Level|Shorts need RSI below 50 and above this level (RSI points).|N
07. Pullback Detection|PullbackWindowBars|int|3|1|20|Pullback Window (Bars)|Number of completed bars before the signal bar searched for the pullback extreme (bars).|Y
07. Pullback Detection|SwingLookbackBars|int|10|2|50|Swing Lookback (Bars)|Completed bars searched for the swing high/low; must be at least the pullback window (bars).|N
07. Pullback Detection|MinPullbackDepthATR|double|0.75|0.1|3|Minimum Pullback Depth (ATR)|Smallest retracement from the swing extreme (x ATR).|Y
07. Pullback Detection|FastEMAZoneATR|double|0.25|0.05|2|Fast EMA Zone (ATR)|How close the pullback must come to the fast EMA (x ATR).|N
07. Pullback Detection|MaxSlowEMAPenetrationATR|double|0.5|0|3|Maximum Slow EMA Penetration (ATR)|Deepest allowed move through the slow EMA (x ATR).|N
08. Entry Orders|EntryOffsetATR|double|0.1|0|1|Entry Offset Beyond Signal Bar (ATR)|Stop-entry distance beyond the signal bar high/low (x ATR).|Y
08. Entry Orders|EntryOrderValidBars|int|2|1|10|Entry Order Validity (Bars)|Bars an unfilled entry stays working before it is cancelled (bars).|N
08. Entry Orders|EnableLimitEntries|bool|false|||Enable Limit Entries|Use limit entries instead of stop-market entries.|N
08. Entry Orders|LimitOffsetTicks|int|2|0|40|Limit Entry Offset (Ticks)|Limit entry offset in ticks.|N
08. Entry Orders|CooldownBars|int|3|0|30|Cooldown After Trade (Bars)|Bars to wait after a trade closes before a new signal (bars).|N
09. Volatility Filters|EnableVolatilityFilter|bool|true|||Enable Volatility Filter|Skip bars whose ATR is outside the configured range.|N
09. Volatility Filters|MinimumATRTicks|int|16|1|200|Minimum ATR (Ticks)|ATR below this is too quiet (ticks).|N
09. Volatility Filters|MaximumATRTicks|int|120|1|500|Maximum ATR (Ticks)|ATR above this is too volatile (ticks).|N
09. Volatility Filters|MaxSignalBarATR|double|1.5|0.5|5|Maximum Signal Bar Size (ATR)|Largest signal bar range allowed (x ATR).|N
10. Daily Risk Limits|MaxTradesPerDay|int|4|1|50|Maximum Trades Per Day|Logical trades (T1+T2 count once) allowed per trading day (trades).|Y
10. Daily Risk Limits|MaxLossesPerDay|int|2|1|20|Maximum Losing Trades Per Day|Entries stop after this many losing trades (trades).|N
10. Daily Risk Limits|DailyLossLimitUSD|double|800|0|100000|Daily Loss Limit (USD, 0 = Off)|Strategy-level realized plus unrealized loss limit; 0 disables it (USD).|N
10. Daily Risk Limits|DailyProfitLimitUSD|double|0|0|100000|Daily Profit Limit (USD, 0 = Off)|Stop trading for the day at this strategy-level profit; 0 disables it (USD).|N
10. Daily Risk Limits|FlattenOnDailyLoss|bool|true|||Close Positions on Daily Loss Limit|Flatten the strategy position when the daily loss limit is reached.|N
11. Time and Session|TradingStartTime|int|93500|0|235959|Trading Start Time (HHMMSS)|First time of day entries are allowed, in the trading time zone.|N
11. Time and Session|LastEntryTime|int|121500|0|121500|Last Entry Time (HHMMSS)|Entries are blocked from this time on; working entries are cancelled. Not later than 12:15:00.|N
11. Time and Session|ForceFlatTime|int|130000|0|130000|Force Close Time (HHMMSS)|Strategy position is closed at this time. Not later than 13:00:00.|N
11. Time and Session|TradingTimeZoneId|string|Eastern Standard Time|||Trading Time Zone|Windows time zone id used for all session times; daylight saving is handled automatically.|N
11. Time and Session|DataTimeZoneId|string|Local|||Data Time Zone|Time zone in which NinjaTrader stamps bar times: Local (PC time zone) or a Windows time zone id. Must match NinjaTrader Options - General - Time zone. A realtime check blocks trading if it is wrong.|N
12. Day Filters - Long|BuyMonday|bool|true|||Buy Monday|Allow long entries on Monday.|N
12. Day Filters - Long|BuyTuesday|bool|true|||Buy Tuesday|Allow long entries on Tuesday.|N
12. Day Filters - Long|BuyWednesday|bool|true|||Buy Wednesday|Allow long entries on Wednesday.|N
12. Day Filters - Long|BuyThursday|bool|true|||Buy Thursday|Allow long entries on Thursday.|N
12. Day Filters - Long|BuyFriday|bool|true|||Buy Friday|Allow long entries on Friday.|N
13. Day Filters - Short|SellMonday|bool|true|||Sell Monday|Allow short entries on Monday.|N
13. Day Filters - Short|SellTuesday|bool|true|||Sell Tuesday|Allow short entries on Tuesday.|N
13. Day Filters - Short|SellWednesday|bool|true|||Sell Wednesday|Allow short entries on Wednesday.|N
13. Day Filters - Short|SellThursday|bool|true|||Sell Thursday|Allow short entries on Thursday.|N
13. Day Filters - Short|SellFriday|bool|true|||Sell Friday|Allow short entries on Friday.|N
'@ -split "`r?`n" | Where-Object { $_.Trim() -ne '' }

$days = @('Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday')
$props = New-Object System.Collections.Generic.List[object]
$orderInGroup = @{}
foreach ($line in $rows) {
    $f = $line.Split('|')
    if ($f.Count -ne 9) { throw "Bad row (needs 9 columns): $line" }
    if (-not $orderInGroup.ContainsKey($f[0])) { $orderInGroup[$f[0]] = 0 }
    $orderInGroup[$f[0]]++
    $props.Add([pscustomobject]@{
            Group = $f[0]; Name = $f[1]; Type = $f[2]; Default = $f[3]; Min = $f[4]; Max = $f[5]
            Display = $f[6]; Desc = $f[7]; Opt = $f[8]; Order = $orderInGroup[$f[0]]
        })
}

function CfgTarget($p) {
    if ($p.Name -match '^(Buy|Sell)(Monday|Tuesday|Wednesday|Thursday|Friday)$') {
        $arr = if ($Matches[1] -eq 'Buy') { 'BuyDays' } else { 'SellDays' }
        return "$arr[$([array]::IndexOf($days, $Matches[2]))]"
    }
    return $p.Name
}
function Lit($p) {
    switch ($p.Type) {
        'string' { return '"' + $p.Default + '"' }
        'double' { return ([double]$p.Default).ToString([cultureinfo]::InvariantCulture) }
        default { return $p.Default }
    }
}
function Num($s, $type) {
    if ($type -eq 'double') { return ([double]$s).ToString([cultureinfo]::InvariantCulture) }
    return $s
}

$cs = New-Object System.Text.StringBuilder
[void]$cs.AppendLine('// <auto-generated>')
[void]$cs.AppendLine('// Generated by tools/Generate-Properties.ps1. Do not edit by hand; edit the table in the script.')
[void]$cs.AppendLine('// </auto-generated>')
[void]$cs.AppendLine('using System.ComponentModel.DataAnnotations;')
[void]$cs.AppendLine('using NinjaTrader.NinjaScript.NQSuite;')
[void]$cs.AppendLine('')
[void]$cs.AppendLine('namespace NinjaTrader.NinjaScript.Strategies')
[void]$cs.AppendLine('{')
[void]$cs.AppendLine('    public partial class NQAdaptiveTrendPullbackV1')
[void]$cs.AppendLine('    {')
foreach ($p in $props) {
    [void]$cs.AppendLine('        [NinjaScriptProperty]')
    if ($p.Min -ne '' -and $p.Max -ne '') {
        [void]$cs.AppendLine("        [Range($(Num $p.Min $p.Type), $(Num $p.Max $p.Type))]")
    }
    $desc = $p.Desc.Replace('"', '\"')
    [void]$cs.AppendLine("        [Display(Name = `"$($p.Display)`", Description = `"$desc`", GroupName = `"$($p.Group)`", Order = $($p.Order))]")
    [void]$cs.AppendLine("        public $($p.Type) $($p.Name) { get; set; }")
    [void]$cs.AppendLine('')
}
[void]$cs.AppendLine('        /// <summary>Sets every property to its documented default.</summary>')
[void]$cs.AppendLine('        private void ApplyPropertyDefaults()')
[void]$cs.AppendLine('        {')
foreach ($p in $props) { [void]$cs.AppendLine("            $($p.Name) = $(Lit $p);") }
[void]$cs.AppendLine('        }')
[void]$cs.AppendLine('')
[void]$cs.AppendLine('        /// <summary>Copies the properties into the pure-logic configuration object used for validation and signals.</summary>')
[void]$cs.AppendLine('        private StrategyConfiguration BuildConfiguration()')
[void]$cs.AppendLine('        {')
[void]$cs.AppendLine('            StrategyConfiguration cfg = new StrategyConfiguration();')
foreach ($p in $props) { [void]$cs.AppendLine("            cfg.$(CfgTarget $p) = $($p.Name);") }
[void]$cs.AppendLine('            return cfg;')
[void]$cs.AppendLine('        }')
[void]$cs.AppendLine('    }')
[void]$cs.AppendLine('}')
$out = Join-Path $root 'Adapter\NQAdaptiveTrendPullbackV1.Properties.cs'
[IO.File]::WriteAllText($out, $cs.ToString().Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding($false)))

$md = New-Object System.Text.StringBuilder
[void]$md.AppendLine('# Strategy Properties')
[void]$md.AppendLine('')
[void]$md.AppendLine('Generated by `tools/Generate-Properties.ps1`; do not edit by hand. The NinjaScript properties are generated from the same table.')
[void]$md.AppendLine('Optimize = suggested for Strategy Analyzer per the approved optimization plan. All other properties should stay fixed during optimization.')
[void]$md.AppendLine('')
foreach ($g in ($props | Group-Object Group)) {
    [void]$md.AppendLine("## $($g.Name)")
    [void]$md.AppendLine('')
    [void]$md.AppendLine('| Property | Display name | Default | Range | Optimize | Description |')
    [void]$md.AppendLine('|---|---|---|---|---|---|')
    foreach ($p in $g.Group) {
        $range = if ($p.Min -ne '') { "$($p.Min) to $($p.Max)" } else { '-' }
        [void]$md.AppendLine("| ``$($p.Name)`` | $($p.Display) | $($p.Default) | $range | $($p.Opt) | $($p.Desc) |")
    }
    [void]$md.AppendLine('')
}
$docOut = Join-Path $root 'docs\STRATEGY-PROPERTIES.md'
[IO.File]::WriteAllText($docOut, $md.ToString().Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding($false)))
"Generated $($props.Count) properties."
