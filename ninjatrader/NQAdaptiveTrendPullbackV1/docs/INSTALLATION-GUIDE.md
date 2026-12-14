# Installation Guide - NQAdaptiveTrendPullbackV1

**Status: IMPLEMENTED_NOT_COMPILED.** This file has never been compiled by NinjaTrader. The steps below are the usual NinjaTrader 8 procedure and have not been run against this strategy. Use a **simulation account only**. Not for live trading.

## Before you start
- NinjaTrader 8 on Windows, with a data connection that provides NQ.
- Set NinjaTrader's time zone (Tools > Options > General) and remember it: the strategy's `DataTimeZoneId` must match it (`Local` means the PC time zone, which is NinjaTrader's default).

## Install
1. Close any chart or Strategy Analyzer window that uses an older copy of this strategy.
2. Copy **one** file: `src/NQAdaptiveTrendPullbackV1.cs` (or `delivery/NQAdaptiveTrendPullbackV1.txt` renamed to `.cs`) to `Documents\NinjaTrader 8\bin\Custom\Strategies\`.
   - Do not copy the repository's `Core` or `Adapter` folders as well. The single file already contains them, and duplicate classes make the compile fail.
3. Optional: compare the file's SHA-256 with `delivery/SHA256SUMS.txt` (`Get-FileHash <file>` in PowerShell).
4. In NinjaTrader open **New > NinjaScript Editor**, open the file and press **Compile** (F5).
5. **If the compile fails**, do not edit the file by hand. Copy the complete error list (file, line, message) and send it back. A failure is expected to be possible: the API names were taken from the help guide but never compiled against the real libraries. `docs/IMPLEMENTATION-STATUS.md` lists what is unverified.

## First run (simulation)
1. Open an NQ chart (1, 3 or 5 minute; 5 is the intended default) with enough history (at least a few hundred bars).
2. Add the strategy, choose a **simulation** account, and check the properties dialog (13 groups, 66 properties). Defaults match the specification.
3. Set `DataTimeZoneId` and `TradingTimeZoneId` as described above.
4. Work through the checklist in `docs/SESSION-AND-SAFETY.md` and the manual tests M1 to M13 in `docs/TEST-PLAN.md` before using the strategy for anything else.
5. Watch **New > Log** (Control Center) for lines beginning with `NQAdaptiveTrendPullbackV1`. Alerts (pop-ups) mean the strategy stopped itself or needs you: not flat after the flatten time, clock mismatch, protective order rejected, unmatched exit, untracked position, lost connection.

## Uninstall
Remove the file from `bin\Custom\Strategies` and recompile.

## Troubleshooting
| Symptom | Likely cause |
|---|---|
| Strategy does nothing, log says "invalid configuration" | A property is out of range or inconsistent (for example fast EMA not below slow EMA); the message names it. |
| Log says "STOPPED: bar time does not match the clock" | `DataTimeZoneId` does not match NinjaTrader's time zone. |
| No trades at all | Warm-up not finished, filters too strict, or every candidate stop is wider than 80 ticks (see `STRATEGY-RULES.md`). |
| Compile error mentioning duplicate type names | More than one copy of the strategy or its Core files is in `bin\Custom`. |
