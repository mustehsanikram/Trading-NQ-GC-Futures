using System;
using NinjaTrader.NinjaScript.NQSuite;
using Xunit;

namespace NQAdaptiveTrendPullbackV1.Tests
{
    public class SessionClockTests
    {
        private static TimeSpan T(int h, int m, int s = 0) { return new TimeSpan(h, m, s); }

        private static SessionClock Default() { return new SessionClock(new StrategyConfiguration()); }

        [Fact]
        public void EntryWindowBoundaries()
        {
            SessionClock c = Default();
            Assert.False(c.IsEntryWindow(T(9, 34, 59)));   // before the start
            Assert.True(c.IsEntryWindow(T(9, 35)));        // start is inclusive
            Assert.True(c.IsEntryWindow(T(12, 14, 59)));   // last second before the cutoff
            Assert.False(c.IsEntryWindow(T(12, 15)));      // 12:15:00 is rejected
            Assert.False(c.IsEntryWindow(T(13, 0)));
        }

        [Fact]
        public void PendingEntriesAreCancelledFromTheCutoffOn()
        {
            SessionClock c = Default();
            Assert.False(c.IsEntryCutoff(T(12, 14, 59)));
            Assert.True(c.IsEntryCutoff(T(12, 15)));
            Assert.True(c.IsEntryCutoff(T(15, 0)));
            Assert.True(c.IsEntryCutoff(T(3, 0)));         // outside the window in the morning too
            Assert.False(c.IsEntryCutoff(T(9, 35)));
        }

        [Fact]
        public void FlattenIsDueAtTheForceFlatTimeAndOutsideTheWindow()
        {
            SessionClock c = Default();
            Assert.False(c.IsFlattenDue(T(12, 59, 59)));
            Assert.True(c.IsFlattenDue(T(13, 0)));
            Assert.True(c.IsFlattenDue(T(18, 30)));        // a stray evening position is still closed
            Assert.True(c.IsFlattenDue(T(2, 0)));
            Assert.False(c.IsFlattenDue(T(9, 35)));
        }

        [Fact]
        public void ConfiguredTimesAreUsed()
        {
            StrategyConfiguration cfg = new StrategyConfiguration();
            cfg.TradingStartTime = 100000; cfg.LastEntryTime = 113000; cfg.ForceFlatTime = 120000;
            SessionClock c = new SessionClock(cfg);
            Assert.False(c.IsEntryWindow(T(9, 59, 59)));
            Assert.True(c.IsEntryWindow(T(10, 0)));
            Assert.False(c.IsEntryWindow(T(11, 30)));
            Assert.True(c.IsFlattenDue(T(12, 0)));
        }

        [Fact]
        public void EarlyCloseMovesFlatAndLastEntryKeepingTheConfiguredGap()
        {
            SessionClock c = Default();
            Assert.True(c.ApplySessionEnd(T(12, 30)));
            Assert.Equal(T(12, 29), c.Flat);
            Assert.Equal(T(11, 44), c.LastEntry);          // 45 minutes (the configured gap) before the new flat
            Assert.True(c.IsEntryWindow(T(11, 43, 59)));
            Assert.False(c.IsEntryWindow(T(11, 44)));
            Assert.False(c.IsFlattenDue(T(12, 28, 59)));
            Assert.True(c.IsFlattenDue(T(12, 29)));
        }

        [Fact]
        public void LaterSessionEndChangesNothing()
        {
            SessionClock c = Default();
            Assert.False(c.ApplySessionEnd(T(13, 15)));
            Assert.False(c.ApplySessionEnd(T(17, 0)));
            Assert.Equal(T(13, 0), c.Flat);
            Assert.Equal(T(12, 15), c.LastEntry);
        }

        [Fact]
        public void SessionThatEndsBeforeTheWindowLeavesNoEntries()
        {
            SessionClock c = Default();
            Assert.True(c.ApplySessionEnd(T(10, 0)));      // gap would put the last entry before the start
            Assert.Equal(T(9, 59), c.Flat);
            Assert.Equal(T(9, 35), c.LastEntry);
            Assert.False(c.IsEntryWindow(T(9, 40)));

            SessionClock d = Default();
            Assert.True(d.ApplySessionEnd(T(9, 0)));
            Assert.False(d.IsEntryWindow(T(9, 35)));
            Assert.True(d.IsFlattenDue(T(9, 35)));
        }

        [Fact]
        public void ResetDayRestoresTheConfiguredTimes()
        {
            SessionClock c = Default();
            c.ApplySessionEnd(T(12, 0));
            c.ResetDay();
            Assert.Equal(T(13, 0), c.Flat);
            Assert.Equal(T(12, 15), c.LastEntry);
        }

        [Fact]
        public void BadConstructionIsRejected()
        {
            Assert.Throws<ArgumentNullException>(() => new SessionClock(null));
            StrategyConfiguration bad = new StrategyConfiguration(); bad.TradingStartTime = 126000;
            Assert.Throws<ArgumentException>(() => new SessionClock(bad));
            StrategyConfiguration order = new StrategyConfiguration(); order.LastEntryTime = 130000;
            Assert.Throws<ArgumentException>(() => new SessionClock(order));
        }
    }

    public class ReconcilerTests
    {
        [Theory]
        [InlineData(true, 0, false, DriftKind.None)]
        [InlineData(false, 2, false, DriftKind.None)]          // both agree on a position
        [InlineData(false, 0, true, DriftKind.None)]           // entry still working: a partial fill may be in flight
        [InlineData(false, 0, false, DriftKind.UntrackedPosition)]
        [InlineData(true, 1, false, DriftKind.PhantomPosition)]
        [InlineData(true, 1, true, DriftKind.PhantomPosition)]
        [InlineData(true, 0, true, DriftKind.None)]
        public void Classification(bool platformFlat, int tracked, bool working, DriftKind expected)
        {
            Assert.Equal(expected, Reconciler.Classify(platformFlat, tracked, working));
        }
    }

    public class TimeZoneTests
    {
        private static readonly TimeZoneInfo Eastern = TimeZones.Find("Eastern Standard Time");

        [Fact]
        public void LookupRules()
        {
            Assert.NotNull(Eastern);
            Assert.Same(TimeZoneInfo.Local, TimeZones.Find("Local"));
            Assert.Same(TimeZoneInfo.Local, TimeZones.Find(" local "));
            Assert.Null(TimeZones.Find(null));
            Assert.Null(TimeZones.Find("  "));
            Assert.Null(TimeZones.Find("Not A Real Zone"));
        }

        [Theory]
        [InlineData("2026-03-06 14:35", "2026-03-06 09:35")] // Friday before US DST starts: UTC-5
        [InlineData("2026-03-09 13:35", "2026-03-09 09:35")] // Monday after DST starts: UTC-4
        [InlineData("2026-10-30 13:35", "2026-10-30 09:35")] // Friday before DST ends: UTC-4
        [InlineData("2026-11-02 14:35", "2026-11-02 09:35")] // Monday after DST ends: UTC-5
        public void DstWeeksConvertToTheSameEasternWallClock(string utc, string expected)
        {
            DateTime got = TimeZones.ToTradingTime(DateTime.Parse(utc), TimeZoneInfo.Utc, Eastern);
            Assert.Equal(DateTime.Parse(expected), got);
        }

        [Fact]
        public void ChartInAnotherZoneIsConvertedNotAssumedEastern()
        {
            TimeZoneInfo pacific = TimeZones.Find("Pacific Standard Time");
            Assert.NotNull(pacific);
            DateTime got = TimeZones.ToTradingTime(new DateTime(2026, 3, 6, 6, 35, 0), pacific, Eastern);
            Assert.Equal(new DateTime(2026, 3, 6, 9, 35, 0), got);
        }

        [Fact]
        public void PlausibilityCheckCatchesAWrongDataZone()
        {
            DateTime nowUtc = new DateTime(2026, 3, 9, 13, 36, 0, DateTimeKind.Utc); // 09:36 EDT
            TimeSpan tol = TimeSpan.FromMinutes(5);
            Assert.True(TimeZones.IsPlausibleNow(new DateTime(2026, 3, 9, 9, 35, 0), Eastern, nowUtc, tol));
            Assert.False(TimeZones.IsPlausibleNow(new DateTime(2026, 3, 9, 9, 35, 0), TimeZoneInfo.Utc, nowUtc, tol)); // 4 h off
            Assert.False(TimeZones.IsPlausibleNow(new DateTime(2026, 3, 9, 9, 20, 0), Eastern, nowUtc, tol));          // stale
            Assert.True(TimeZones.IsPlausibleNow(new DateTime(2026, 3, 9, 9, 37, 0), Eastern, nowUtc, tol));           // slightly ahead
        }

        [Fact]
        public void PlausibilityCheckRejectsTimesThatDoNotExist()
        {
            // 02:30 on the spring-forward date does not exist in Eastern time.
            Assert.False(TimeZones.IsPlausibleNow(new DateTime(2026, 3, 8, 2, 30, 0), Eastern,
                new DateTime(2026, 3, 8, 7, 30, 0, DateTimeKind.Utc), TimeSpan.FromMinutes(5)));
        }
    }
}
