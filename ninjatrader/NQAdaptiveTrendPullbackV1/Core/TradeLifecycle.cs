// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;
using System.Collections.Generic;

namespace NinjaTrader.NinjaScript.NQSuite
{
    public enum TradeState
    {
        Idle,
        SignalDetected,
        EntryPending,
        PartiallyFilled,
        PositionOpen,
        Target1Completed,
        ExitPending,
        DailyLocked,
        ErrorLocked
    }

    public enum Leg { T1 = 0, T2 = 1 }

    public enum ExitKind { Target, Stop, Flatten }

    public enum LifecycleAction { None, ActivateBreakEven, FlattenNow, TradeClosed, ErrorLock }

    public struct LifecycleResult
    {
        /// <summary>False when the event was a duplicate or invalid and changed nothing.</summary>
        public bool Accepted;
        public LifecycleAction Action;
        /// <summary>True on the first execution of a logical trade (count it once).</summary>
        public bool TradeStarted;
        public double NetUsd;
        public bool IsWin;
        public bool IsLoss;
    }

    /// <summary>
    /// Explicit state machine for one logical trade (T1 + T2 legs). It consumes order and execution events that may
    /// arrive late, duplicated or interleaved, and tells the adapter what to do next. It never touches NinjaTrader.
    /// A daily lock or error lock does not hide an open position: the position phase keeps being tracked, and the
    /// lock is reported through <see cref="State"/> once the strategy is flat.
    /// </summary>
    public sealed class TradeLifecycle
    {
        private readonly double _tickSize;
        private readonly double _tickValue;
        private readonly bool _breakEvenAfterTarget1;
        private readonly HashSet<string> _seen = new HashSet<string>();

        private TradeState _phase = TradeState.Idle;
        private readonly int[] _planned = new int[2];
        private readonly int[] _filled = new int[2];
        private readonly int[] _open = new int[2];
        private readonly double[] _avg = new double[2];
        private bool _t1TargetFilled;
        private bool _breakEvenSent;
        private bool _dailyLocked;
        private bool _errorLocked;

        public bool IsLong { get; private set; }
        public double RealizedUsd { get; private set; }

        public TradeLifecycle(double tickSize, double tickValueUsd, bool breakEvenAfterTarget1)
        {
            if (!(tickSize > 0) || !(tickValueUsd > 0)) throw new ArgumentException("tickSize and tickValueUsd must be > 0");
            _tickSize = tickSize;
            _tickValue = tickValueUsd;
            _breakEvenAfterTarget1 = breakEvenAfterTarget1;
        }

        public TradeState State
        {
            get
            {
                if (_phase == TradeState.Idle)
                {
                    if (_errorLocked) return TradeState.ErrorLocked;
                    if (_dailyLocked) return TradeState.DailyLocked;
                }
                return _phase;
            }
        }

        public bool IsErrorLocked { get { return _errorLocked; } }
        public int OpenQuantity { get { return _open[0] + _open[1]; } }
        public int OpenQuantityOf(Leg leg) { return _open[(int)leg]; }
        public double AverageEntry(Leg leg) { return _avg[(int)leg]; }
        public bool HasWorkingEntry { get { return _planned[0] > _filled[0] || _planned[1] > _filled[1]; } }
        /// <summary>Any position or working entry; used to stop the daily reset while unresolved.</summary>
        public bool HasExposure { get { return OpenQuantity > 0 || HasWorkingEntry || _phase != TradeState.Idle; } }

        /// <summary>Open profit/loss of the held contracts at lastPrice, in USD, before commissions.</summary>
        public double UnrealizedUsd(double lastPrice)
        {
            double total = 0;
            for (int i = 0; i < 2; i++)
            {
                if (_open[i] == 0) continue;
                double points = IsLong ? lastPrice - _avg[i] : _avg[i] - lastPrice;
                total += points / _tickSize * _tickValue * _open[i];
            }
            return total;
        }

        /// <summary>Starts a trade from Idle. Refuses while a trade is active or any lock is set.</summary>
        public bool Begin(bool isLong, int t1Quantity, int t2Quantity)
        {
            if (_phase != TradeState.Idle || _dailyLocked || _errorLocked) return false;
            if (t1Quantity < 1 || t2Quantity < 0) return false;
            ResetTrade();
            IsLong = isLong;
            _planned[0] = t1Quantity;
            _planned[1] = t2Quantity;
            _phase = TradeState.SignalDetected;
            return true;
        }

        public bool EntrySubmitted()
        {
            if (_phase != TradeState.SignalDetected) return false;
            _phase = TradeState.EntryPending;
            return true;
        }

        /// <summary>The risk gate or stop calculator rejected the signal before any order was sent.</summary>
        public void AbandonSignal()
        {
            if (_phase == TradeState.SignalDetected) ResetTrade();
        }

        public LifecycleResult OnEntryFill(string executionId, Leg leg, bool isLong, int quantity, double price)
        {
            if (!IsNewExecution(executionId) || quantity < 1 || !IsFinitePositive(price)) return Rejected();
            int i = (int)leg;
            LifecycleResult r = Ok();

            if (_phase == TradeState.Idle)
            {
                // A fill nobody is waiting for (order cancelled in a race, or a restart). Adopt it and get out.
                IsLong = isLong;
                _planned[i] = quantity;
                Add(i, quantity, price);
                r.TradeStarted = true;
                _phase = TradeState.ExitPending;
                r.Action = LifecycleAction.FlattenNow;
                return r;
            }
            if (isLong != IsLong) return ErrorLock(r);

            bool first = _filled[0] + _filled[1] == 0;
            if (_filled[i] + quantity > _planned[i]) // more than was ordered
            {
                Add(i, quantity, price);
                _planned[i] = _filled[i];
                r.TradeStarted = first;
                return ErrorLock(r);
            }
            Add(i, quantity, price);
            r.TradeStarted = first;

            if (_phase == TradeState.ExitPending) { r.Action = LifecycleAction.FlattenNow; return r; }
            if (_phase == TradeState.SignalDetected || _phase == TradeState.EntryPending || _phase == TradeState.PartiallyFilled)
                _phase = HasWorkingEntry ? TradeState.PartiallyFilled : TradeState.PositionOpen;
            return r;
        }

        /// <summary>An entry order ended without (fully) filling: expired, cancelled or rejected.</summary>
        public LifecycleResult OnEntryEnded(Leg leg)
        {
            int i = (int)leg;
            if (_phase == TradeState.Idle) return Rejected();
            _planned[i] = _filled[i];
            return AfterEntryChange();
        }

        /// <summary>Every working entry was cancelled (cutoff, daily lock, flatten).</summary>
        public LifecycleResult OnAllEntriesEnded()
        {
            if (_phase == TradeState.Idle) return Rejected();
            _planned[0] = _filled[0];
            _planned[1] = _filled[1];
            return AfterEntryChange();
        }

        public LifecycleResult OnExitFill(string executionId, Leg leg, ExitKind kind, int quantity, double price)
        {
            if (!IsNewExecution(executionId) || quantity < 1 || !IsFinitePositive(price)) return Rejected();
            int i = (int)leg;
            LifecycleResult r = Ok();
            if (quantity > _open[i]) return ErrorLock(r); // exit for contracts we do not hold

            double points = IsLong ? price - _avg[i] : _avg[i] - price;
            RealizedUsd += points / _tickSize * _tickValue * quantity;
            _open[i] -= quantity;

            if (kind == ExitKind.Target && leg == Leg.T1 && _open[i] == 0) _t1TargetFilled = true;

            if (OpenQuantity == 0 && !HasWorkingEntry) return Close(r);

            if (_t1TargetFilled && OpenQuantity > 0 && !_breakEvenSent && _phase != TradeState.ExitPending)
            {
                _phase = TradeState.Target1Completed;
                if (_breakEvenAfterTarget1)
                {
                    _breakEvenSent = true;
                    r.Action = LifecycleAction.ActivateBreakEven;
                }
            }
            return r;
        }

        /// <summary>Flatten was requested (force-flat time, daily loss). Entries must be cancelled separately.</summary>
        public bool RequestFlatten()
        {
            if (_phase == TradeState.Idle) return false;
            if (OpenQuantity == 0 && !HasWorkingEntry) { ResetTrade(); return false; }
            _phase = TradeState.ExitPending;
            return true;
        }

        /// <summary>A protective stop or target was rejected. The strategy locks and the adapter flattens.</summary>
        public LifecycleResult OnProtectiveRejected()
        {
            return LockError();
        }

        /// <summary>Stops all new trading until the strategy is restarted (bad clock, bookkeeping mismatch, rejected protection).</summary>
        public LifecycleResult LockError()
        {
            return ErrorLock(Ok());
        }

        public void LockDay() { _dailyLocked = true; }
        public void UnlockDay() { _dailyLocked = false; }

        private LifecycleResult AfterEntryChange()
        {
            LifecycleResult r = Ok();
            if (HasWorkingEntry) return r;
            if (_filled[0] + _filled[1] == 0)
            {
                ResetTrade();
                return r;
            }
            if (OpenQuantity == 0) return Close(r);
            if (_phase != TradeState.ExitPending)
                _phase = _t1TargetFilled ? TradeState.Target1Completed : TradeState.PositionOpen;
            return r;
        }

        private LifecycleResult Close(LifecycleResult r)
        {
            r.Action = LifecycleAction.TradeClosed;
            r.NetUsd = RealizedUsd;
            r.IsWin = RealizedUsd > 0;
            r.IsLoss = RealizedUsd < 0;
            ResetTrade();
            return r;
        }

        private LifecycleResult ErrorLock(LifecycleResult r)
        {
            _errorLocked = true;
            if (_phase != TradeState.Idle) _phase = TradeState.ExitPending;
            r.Action = LifecycleAction.ErrorLock;
            return r;
        }

        private void Add(int i, int quantity, double price)
        {
            double cost = _avg[i] * _filled[i] + price * quantity;
            _filled[i] += quantity;
            _open[i] += quantity;
            _avg[i] = cost / _filled[i];
        }

        private void ResetTrade()
        {
            _phase = TradeState.Idle;
            _planned[0] = _planned[1] = 0;
            _filled[0] = _filled[1] = 0;
            _open[0] = _open[1] = 0;
            _avg[0] = _avg[1] = 0;
            _t1TargetFilled = false;
            _breakEvenSent = false;
            RealizedUsd = 0;
        }

        private bool IsNewExecution(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return _seen.Add(id);
        }

        private static bool IsFinitePositive(double p)
        {
            return !double.IsNaN(p) && !double.IsInfinity(p) && p > 0;
        }

        private static LifecycleResult Ok()
        {
            LifecycleResult r = new LifecycleResult();
            r.Accepted = true;
            r.Action = LifecycleAction.None;
            return r;
        }

        private static LifecycleResult Rejected()
        {
            return new LifecycleResult();
        }
    }
}
