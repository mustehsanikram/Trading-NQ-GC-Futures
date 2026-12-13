using System;
using System.Collections.Generic;

namespace NinjaTrader.NinjaScript.NQSuite
{
    /// <summary>
    /// Session logic in America/New_York. All inputs MUST be DateTimeKind.Utc (anything else throws),
    /// so DST is handled by TimeZoneInfo and a mislabelled local time can never shift the session.
    /// Rules: start inclusive; end exclusive; the last entry time is INCLUSIVE (an entry at exactly
    /// 12:20:00 is allowed, 12:20:00.0000001 is not). Saturday and Sunday are never in session.
    /// Early closes: SetEarlyClose(date, closeEt) shifts the end and keeps the same distance
    /// (end - lastEntry) for the last entry. Holidays: SetHoliday(date). Both are caller-supplied
    /// calendars (no external service) and are safe to call while other threads read.
    /// </summary>
    public class SessionManager
    {
        private readonly object _sync = new object();
        private readonly TimeZoneInfo _tz;
        private readonly TimeSpan _start, _end, _lastEntry;
        private readonly Dictionary<DateTime, TimeSpan> _early = new Dictionary<DateTime, TimeSpan>();
        private readonly HashSet<DateTime> _holidays = new HashSet<DateTime>();

        public SessionManager(TimeSpan start, TimeSpan end, TimeSpan lastEntry)
        {
            if (end <= start) throw new ArgumentException("session end must be after start");
            if (lastEntry < start || lastEntry >= end) throw new ArgumentException("last entry must be inside session");
            _start = start; _end = end; _lastEntry = lastEntry;
            try { _tz = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
            catch (TimeZoneNotFoundException) { _tz = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
        }

        public void SetEarlyClose(DateTime etDate, TimeSpan closeEt)
        {
            if (closeEt <= _start || closeEt > _end) throw new ArgumentException("early close must be after session start and not after session end");
            lock (_sync) { _early[etDate.Date] = closeEt; }
        }

        public void SetHoliday(DateTime etDate) { lock (_sync) { _holidays.Add(etDate.Date); } }

        public DateTime ToEt(DateTime utc)
        {
            if (utc.Kind != DateTimeKind.Utc) throw new ArgumentException("time must be DateTimeKind.Utc");
            return TimeZoneInfo.ConvertTimeFromUtc(utc, _tz);
        }

        /// <summary>Trading date key used for daily resets (ET calendar date).</summary>
        public DateTime TradingDate(DateTime utc) { return ToEt(utc).Date; }

        private bool IsClosedDay(DateTime et)
        {
            if (et.DayOfWeek == DayOfWeek.Saturday || et.DayOfWeek == DayOfWeek.Sunday) return true;
            lock (_sync) { return _holidays.Contains(et.Date); }
        }

        private TimeSpan EffectiveEnd(DateTime etDate)
        {
            TimeSpan e;
            lock (_sync) { return _early.TryGetValue(etDate, out e) && e < _end ? e : _end; }
        }

        private TimeSpan EffectiveLastEntry(DateTime etDate)
        {
            TimeSpan le = EffectiveEnd(etDate) - (_end - _lastEntry);
            if (le > _lastEntry) le = _lastEntry;
            return le < _start ? _start : le;
        }

        /// <summary>Start inclusive, end exclusive.</summary>
        public bool IsInSession(DateTime utc)
        {
            DateTime et = ToEt(utc);
            if (IsClosedDay(et)) return false;
            TimeSpan t = et.TimeOfDay;
            return t >= _start && t < EffectiveEnd(et.Date);
        }

        /// <summary>New entries allowed from the start through the last entry time, inclusive.</summary>
        public bool IsEntryAllowed(DateTime utc)
        {
            DateTime et = ToEt(utc);
            if (IsClosedDay(et)) return false;
            TimeSpan t = et.TimeOfDay;
            return t >= _start && t <= EffectiveLastEntry(et.Date);
        }

        /// <summary>True from the flatten time (session end) onward on a trading day; false on closed days and before the start.</summary>
        public bool ShouldFlatten(DateTime utc)
        {
            DateTime et = ToEt(utc);
            if (IsClosedDay(et)) return false;
            return et.TimeOfDay >= EffectiveEnd(et.Date);
        }
    }
}
