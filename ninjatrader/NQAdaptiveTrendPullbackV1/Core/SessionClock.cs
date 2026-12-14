// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;

namespace NinjaTrader.NinjaScript.NQSuite
{
    /// <summary>
    /// Entry window, entry cutoff and force-flat decisions on a trading-time-zone time of day.
    /// Start is inclusive and the last-entry time is EXCLUSIVE (an entry at exactly 12:15:00 is rejected).
    /// Anything outside the window (before the start, or at/after the flat time) counts as "flat required",
    /// so a stray position can never survive into the evening or the next morning.
    /// </summary>
    public sealed class SessionClock
    {
        /// <summary>Safety margin kept before an early session end so the flatten order can still fill.</summary>
        public static readonly TimeSpan EarlyCloseMargin = TimeSpan.FromMinutes(1);

        private readonly TimeSpan _cfgLastEntry;
        private readonly TimeSpan _cfgFlat;
        private readonly TimeSpan _gap;

        public TimeSpan Start { get; private set; }
        public TimeSpan LastEntry { get; private set; }
        public TimeSpan Flat { get; private set; }

        public SessionClock(StrategyConfiguration cfg)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            TimeSpan start, last, flat;
            if (!StrategyConfiguration.TryParseHhmmss(cfg.TradingStartTime, out start)
                || !StrategyConfiguration.TryParseHhmmss(cfg.LastEntryTime, out last)
                || !StrategyConfiguration.TryParseHhmmss(cfg.ForceFlatTime, out flat))
                throw new ArgumentException("session times must be valid HHMMSS values");
            if (!(start < last && last < flat)) throw new ArgumentException("require start < last entry < force flat");
            Start = start;
            _cfgLastEntry = last;
            _cfgFlat = flat;
            _gap = flat - last;
            ResetDay();
        }

        /// <summary>Back to the configured times (call at the start of each trading date).</summary>
        public void ResetDay()
        {
            LastEntry = _cfgLastEntry;
            Flat = _cfgFlat;
        }

        /// <summary>
        /// Early exchange close: the session ends at <paramref name="sessionEnd"/>. Flat moves to one minute before
        /// it (never later than configured) and the last entry keeps the configured distance before the new flat.
        /// A session ending before the start leaves no entry window at all. Returns true when times changed.
        /// </summary>
        public bool ApplySessionEnd(TimeSpan sessionEnd)
        {
            TimeSpan flat = sessionEnd - EarlyCloseMargin;
            if (flat >= _cfgFlat) return false;
            if (flat <= Start)
            {
                Flat = Start;
                LastEntry = Start;
                return true;
            }
            Flat = flat;
            TimeSpan last = flat - _gap;
            LastEntry = last < Start ? Start : (last < _cfgLastEntry ? last : _cfgLastEntry);
            return true;
        }

        public bool IsEntryWindow(TimeSpan tod)
        {
            return tod >= Start && tod < LastEntry;
        }

        /// <summary>True when working entry orders must be cancelled and no new entry may start.</summary>
        public bool IsEntryCutoff(TimeSpan tod)
        {
            return tod >= LastEntry || tod < Start;
        }

        /// <summary>True when any strategy position must be closed.</summary>
        public bool IsFlattenDue(TimeSpan tod)
        {
            return tod >= Flat || tod < Start;
        }
    }

    /// <summary>Time-zone helpers: lookups and conversions that never assume the data is already Eastern.</summary>
    public static class TimeZones
    {
        /// <summary>"Local" means the PC time zone. Returns null for an unknown id.</summary>
        public static TimeZoneInfo Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            if (string.Equals(id.Trim(), "Local", StringComparison.OrdinalIgnoreCase)) return TimeZoneInfo.Local;
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
                // Same zone under its IANA name, for non-Windows hosts.
                if (id.Trim() == "Eastern Standard Time")
                {
                    try { return TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
                    catch (TimeZoneNotFoundException) { return null; }
                }
                return null;
            }
            catch (InvalidTimeZoneException)
            {
                return null;
            }
        }

        /// <summary>Converts a timestamp expressed in <paramref name="dataZone"/> to the trading time zone (DST aware).</summary>
        public static DateTime ToTradingTime(DateTime dataTime, TimeZoneInfo dataZone, TimeZoneInfo tradingZone)
        {
            return TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(dataTime, DateTimeKind.Unspecified), dataZone, tradingZone);
        }

        /// <summary>
        /// Realtime sanity check for the data time zone: a bar that just closed must be within
        /// <paramref name="tolerance"/> of the clock. A wrong zone setting shifts the bar by whole hours and fails this.
        /// </summary>
        public static bool IsPlausibleNow(DateTime barTime, TimeZoneInfo dataZone, DateTime utcNow, TimeSpan tolerance)
        {
            try
            {
                DateTime barUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(barTime, DateTimeKind.Unspecified), dataZone);
                TimeSpan diff = utcNow - barUtc;
                if (diff < TimeSpan.Zero) diff = diff.Negate();
                return diff <= tolerance;
            }
            catch (ArgumentException)
            {
                return false; // invalid local time (inside a DST gap)
            }
        }
    }
}
