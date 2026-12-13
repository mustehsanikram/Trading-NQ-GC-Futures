using System;

namespace NinjaTrader.NinjaScript.NQSuite
{
    /// <summary>
    /// BAR-BASED session VWAP: sum(typical*volume)/sum(volume), typical=(H+L+C)/3.
    /// This is NOT tick-level VWAP and has not been verified as equivalent to it.
    /// Reset by calling Reset() at the ET anchor (09:30) each trading day. Identical in historical and realtime.
    /// </summary>
    public class SessionVwapCalculator
    {
        private double _pv, _v;
        public double Value { get; private set; }
        public bool IsValid { get; private set; }

        public SessionVwapCalculator() { Reset(); }

        public void Reset() { _pv = 0; _v = 0; Value = double.NaN; IsValid = false; }

        /// <summary>Returns false (and leaves state unchanged) on invalid input.</summary>
        public bool Add(double high, double low, double close, double volume)
        {
            if (!PriceMath.IsValidPrice(high) || !PriceMath.IsValidPrice(low) || !PriceMath.IsValidPrice(close)) return false;
            if (high < low || close < low || close > high) return false;
            if (double.IsNaN(volume) || double.IsInfinity(volume) || volume < 0) return false;
            double typical = (high + low + close) / 3.0;
            _pv += typical * volume;
            _v += volume;
            if (_v > 0) { Value = _pv / _v; IsValid = true; }
            return true;
        }
    }
}
