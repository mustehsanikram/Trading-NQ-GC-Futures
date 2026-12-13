using System;
using NinjaTrader.NinjaScript.NQSuite;
using Xunit;

namespace NQSuite.Tests
{
    public class PriceMathTests
    {
        [Theory]
        [InlineData(100.10, 0.25, 100.00)]
        [InlineData(100.13, 0.25, 100.25)]
        [InlineData(100.125, 0.25, 100.25)]   // midpoint rounds away from zero
        [InlineData(100.4, 1.0, 100.0)]       // YM tick
        public void RoundToTick_SnapsToGrid(double price, double tick, double expected)
        {
            Assert.Equal(expected, PriceMath.RoundToTick(price, tick), 9);
        }

        [Fact]
        public void TargetPrice_Nq40And60Ticks_LongAndShort()
        {
            Assert.Equal(20010.0, PriceMath.TargetPrice(20000.0, true, 40, 0.25), 9);
            Assert.Equal(20015.0, PriceMath.TargetPrice(20000.0, true, 60, 0.25), 9);
            Assert.Equal(19990.0, PriceMath.TargetPrice(20000.0, false, 40, 0.25), 9);
            Assert.Equal(19985.0, PriceMath.TargetPrice(20000.0, false, 60, 0.25), 9);
        }

        [Fact]
        public void TargetPrice_UsesActualFillNotSignalPrice()
        {
            Assert.Equal(20010.75, PriceMath.TargetPrice(20000.75, true, 40, 0.25), 9);
        }

        [Fact]
        public void StopPrice_LongBelowShortAbove()
        {
            Assert.Equal(19990.0, PriceMath.StopPrice(20000.0, true, 40, 0.25), 9);
            Assert.Equal(20010.0, PriceMath.StopPrice(20000.0, false, 40, 0.25), 9);
        }

        [Fact]
        public void BreakEven_OffsetTwoTicks()
        {
            Assert.Equal(20000.5, PriceMath.BreakEvenPrice(20000.0, true, 2, 0.25), 9);
            Assert.Equal(19999.5, PriceMath.BreakEvenPrice(20000.0, false, 2, 0.25), 9);
            Assert.Equal(20000.0, PriceMath.BreakEvenPrice(20000.0, true, 0, 0.25), 9);
        }

        [Fact]
        public void IsStopTighter_NeverWidens()
        {
            Assert.True(PriceMath.IsStopTighter(19990, 20000.5, true));
            Assert.True(PriceMath.IsStopTighter(19990, 19990, true));
            Assert.False(PriceMath.IsStopTighter(19990, 19985, true));
            Assert.True(PriceMath.IsStopTighter(20010, 19999.5, false));
            Assert.False(PriceMath.IsStopTighter(20010, 20015, false));
        }

        [Fact]
        public void ClampStopTicks_ClampsToRange()
        {
            Assert.Equal(20, PriceMath.ClampStopTicks(5, 20, 60));
            Assert.Equal(60, PriceMath.ClampStopTicks(99, 20, 60));
            Assert.Equal(40, PriceMath.ClampStopTicks(40, 20, 60));
            Assert.Throws<ArgumentException>(() => PriceMath.ClampStopTicks(40, 60, 20));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-0.25)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public void BadTickSize_Throws(double tick)
        {
            Assert.Throws<ArgumentException>(() => PriceMath.RoundToTick(100, tick));
        }

        [Fact]
        public void BadInputs_Throw()
        {
            Assert.Throws<ArgumentException>(() => PriceMath.RoundToTick(double.NaN, 0.25));
            Assert.Throws<ArgumentException>(() => PriceMath.TargetPrice(100, true, -1, 0.25));
            Assert.Throws<ArgumentException>(() => PriceMath.StopPrice(100, true, -1, 0.25));
            Assert.Throws<ArgumentException>(() => PriceMath.BreakEvenPrice(100, true, -1, 0.25));
        }

        [Theory]
        [InlineData(1.0, true)]
        [InlineData(0.0, false)]
        [InlineData(-1.0, false)]
        [InlineData(double.NaN, false)]
        [InlineData(double.PositiveInfinity, false)]
        public void IsValidPrice(double p, bool expected)
        {
            Assert.Equal(expected, PriceMath.IsValidPrice(p));
        }
    }

    public class SessionVwapTests
    {
        [Fact]
        public void SingleBar_EqualsTypicalPrice()
        {
            var v = new SessionVwapCalculator();
            Assert.True(v.Add(102, 98, 100, 10));
            Assert.Equal(100.0, v.Value, 9);
            Assert.True(v.IsValid);
        }

        [Fact]
        public void TwoBars_VolumeWeighted()
        {
            var v = new SessionVwapCalculator();
            v.Add(102, 98, 100, 10);   // typical 100
            v.Add(112, 108, 110, 30);  // typical 110
            Assert.Equal((100.0 * 10 + 110.0 * 30) / 40.0, v.Value, 9);
        }

        [Fact]
        public void ZeroVolume_StaysInvalid_ThenValid()
        {
            var v = new SessionVwapCalculator();
            Assert.True(v.Add(102, 98, 100, 0));
            Assert.False(v.IsValid);
            Assert.True(double.IsNaN(v.Value));
            v.Add(102, 98, 100, 5);
            Assert.True(v.IsValid);
        }

        [Fact]
        public void Reset_ClearsState()
        {
            var v = new SessionVwapCalculator();
            v.Add(102, 98, 100, 10);
            v.Reset();
            Assert.False(v.IsValid);
            v.Add(52, 48, 50, 10);
            Assert.Equal(50.0, v.Value, 9);
        }

        [Theory]
        [InlineData(double.NaN, 98, 100, 10)]
        [InlineData(102, 0, 100, 10)]
        [InlineData(98, 102, 100, 10)]                       // high < low
        [InlineData(102, 98, 103, 10)]                       // close above high
        [InlineData(102, 98, 97, 10)]                        // close below low
        [InlineData(102, 98, 100, -1)]
        [InlineData(102, 98, 100, double.NaN)]
        [InlineData(102, 98, 100, double.PositiveInfinity)]
        public void InvalidBar_RejectedAndStateUnchanged(double h, double l, double c, double vol)
        {
            var v = new SessionVwapCalculator();
            v.Add(102, 98, 100, 10);
            Assert.False(v.Add(h, l, c, vol));
            Assert.Equal(100.0, v.Value, 9);
        }
    }

    public class SessionManagerTests
    {
        private static SessionManager Make()
        {
            return new SessionManager(new TimeSpan(9, 30, 0), new TimeSpan(12, 30, 0), new TimeSpan(12, 20, 0));
        }

        // 2026-06-15 is a Monday in EDT (UTC-4): 09:30 ET = 13:30 UTC.
        private static DateTime Edt(int h, int m, int s = 0) { return new DateTime(2026, 6, 15, h + 4, m, s, DateTimeKind.Utc); }
        // 2026-01-12 is a Monday in EST (UTC-5).
        private static DateTime Est(int h, int m, int s = 0) { return new DateTime(2026, 1, 12, h + 5, m, s, DateTimeKind.Utc); }

        [Fact]
        public void StartBoundary_InclusiveAndOneSecondBeforeExcluded()
        {
            var s = Make();
            Assert.False(s.IsInSession(Edt(9, 29, 59)));
            Assert.True(s.IsInSession(Edt(9, 30, 0)));
        }

        [Fact]
        public void EndBoundary_Exclusive_FlattenFromEnd()
        {
            var s = Make();
            Assert.True(s.IsInSession(Edt(12, 29, 59)));
            Assert.False(s.IsInSession(Edt(12, 30, 0)));
            Assert.False(s.ShouldFlatten(Edt(12, 29, 59)));
            Assert.True(s.ShouldFlatten(Edt(12, 30, 0)));
            Assert.True(s.ShouldFlatten(Edt(15, 0, 0)));
            Assert.False(s.ShouldFlatten(Edt(8, 0, 0)));
        }

        [Fact]
        public void LastEntry_InclusiveAtExactTime()
        {
            var s = Make();
            Assert.True(s.IsEntryAllowed(Edt(12, 19, 59)));
            Assert.True(s.IsEntryAllowed(Edt(12, 20, 0)));
            Assert.False(s.IsEntryAllowed(Edt(12, 20, 0).AddTicks(1)));
            Assert.False(s.IsEntryAllowed(Edt(9, 29, 59)));
        }

        [Fact]
        public void Dst_SameEtSessionMapsToDifferentUtc()
        {
            var s = Make();
            // Winter (EST): 09:30 ET = 14:30 UTC. Summer (EDT): 09:30 ET = 13:30 UTC.
            Assert.True(s.IsInSession(new DateTime(2026, 1, 12, 14, 30, 0, DateTimeKind.Utc)));
            Assert.False(s.IsInSession(new DateTime(2026, 1, 12, 14, 29, 59, DateTimeKind.Utc)));
            Assert.True(s.IsInSession(new DateTime(2026, 6, 15, 13, 30, 0, DateTimeKind.Utc)));
            Assert.False(s.IsInSession(new DateTime(2026, 6, 15, 13, 29, 59, DateTimeKind.Utc)));
            Assert.True(s.IsInSession(Est(9, 30)));
        }

        [Fact]
        public void Dst_TransitionWeeks()
        {
            var s = Make();
            // US spring forward: Sun 2026-03-08. Fri 03-06 is EST, Mon 03-09 is EDT.
            Assert.True(s.IsInSession(new DateTime(2026, 3, 6, 14, 30, 0, DateTimeKind.Utc)));
            Assert.True(s.IsInSession(new DateTime(2026, 3, 9, 13, 30, 0, DateTimeKind.Utc)));
            Assert.False(s.IsInSession(new DateTime(2026, 3, 9, 14, 30, 0, DateTimeKind.Utc).AddHours(3).AddMinutes(1)));
            // US fall back: Sun 2026-11-01. Fri 10-30 is EDT, Mon 11-02 is EST.
            Assert.True(s.IsInSession(new DateTime(2026, 10, 30, 13, 30, 0, DateTimeKind.Utc)));
            Assert.True(s.IsInSession(new DateTime(2026, 11, 2, 14, 30, 0, DateTimeKind.Utc)));
        }

        [Fact]
        public void Weekend_NeverInSession()
        {
            var s = Make();
            var sat = new DateTime(2026, 6, 13, 14, 0, 0, DateTimeKind.Utc);
            Assert.False(s.IsInSession(sat));
            Assert.False(s.IsEntryAllowed(sat));
            Assert.False(s.ShouldFlatten(sat));
        }

        [Fact]
        public void Holiday_NeverInSession()
        {
            var s = Make();
            s.SetHoliday(new DateTime(2026, 12, 25));
            var xmas = new DateTime(2026, 12, 25, 15, 0, 0, DateTimeKind.Utc);
            Assert.False(s.IsInSession(xmas));
            Assert.False(s.IsEntryAllowed(xmas));
        }

        [Fact]
        public void EarlyClose_ShiftsEndAndLastEntry()
        {
            var s = Make();
            s.SetEarlyClose(new DateTime(2026, 6, 15), new TimeSpan(11, 0, 0)); // end 11:00, last entry 10:50
            Assert.True(s.IsInSession(Edt(10, 59, 59)));
            Assert.False(s.IsInSession(Edt(11, 0, 0)));
            Assert.True(s.IsEntryAllowed(Edt(10, 50, 0)));
            Assert.False(s.IsEntryAllowed(Edt(10, 50, 1)));
            Assert.True(s.ShouldFlatten(Edt(11, 0, 0)));
            // A different day is unaffected.
            Assert.True(s.IsInSession(new DateTime(2026, 6, 16, 16, 0, 0, DateTimeKind.Utc))); // 12:00 EDT
        }

        [Fact]
        public void EarlyClose_ValidatesRange()
        {
            var s = Make();
            Assert.Throws<ArgumentException>(() => s.SetEarlyClose(new DateTime(2026, 6, 15), new TimeSpan(9, 30, 0)));
            Assert.Throws<ArgumentException>(() => s.SetEarlyClose(new DateTime(2026, 6, 15), new TimeSpan(13, 0, 0)));
        }

        [Fact]
        public void DailyReset_TradingDateChangesAtEtMidnight()
        {
            var s = Make();
            // 2026-06-16 03:59:59 UTC = 2026-06-15 23:59:59 EDT; one second later is the next ET date.
            Assert.Equal(new DateTime(2026, 6, 15), s.TradingDate(new DateTime(2026, 6, 16, 3, 59, 59, DateTimeKind.Utc)));
            Assert.Equal(new DateTime(2026, 6, 16), s.TradingDate(new DateTime(2026, 6, 16, 4, 0, 0, DateTimeKind.Utc)));
        }

        [Theory]
        [InlineData(DateTimeKind.Local)]
        [InlineData(DateTimeKind.Unspecified)]
        public void NonUtcInput_Throws(DateTimeKind kind)
        {
            var s = Make();
            Assert.Throws<ArgumentException>(() => s.IsInSession(new DateTime(2026, 6, 15, 13, 30, 0, kind)));
        }

        [Fact]
        public void BadConstruction_Throws()
        {
            Assert.Throws<ArgumentException>(() => new SessionManager(new TimeSpan(12, 0, 0), new TimeSpan(9, 0, 0), new TimeSpan(10, 0, 0)));
            Assert.Throws<ArgumentException>(() => new SessionManager(new TimeSpan(9, 30, 0), new TimeSpan(12, 30, 0), new TimeSpan(12, 30, 0)));
            Assert.Throws<ArgumentException>(() => new SessionManager(new TimeSpan(9, 30, 0), new TimeSpan(12, 30, 0), new TimeSpan(9, 0, 0)));
        }
    }
}
