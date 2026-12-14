// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
namespace NinjaTrader.NinjaScript.NQSuite
{
    public enum DriftKind
    {
        None,
        /// <summary>The platform shows a strategy position that our bookkeeping does not know about.</summary>
        UntrackedPosition,
        /// <summary>Our bookkeeping shows a position that the platform says does not exist.</summary>
        PhantomPosition
    }

    /// <summary>Compares the platform's view of the strategy position with the lifecycle's bookkeeping.</summary>
    public static class Reconciler
    {
        public static DriftKind Classify(bool platformFlat, int trackedOpenQuantity, bool hasWorkingEntry)
        {
            if (!platformFlat && trackedOpenQuantity == 0 && !hasWorkingEntry) return DriftKind.UntrackedPosition;
            if (platformFlat && trackedOpenQuantity > 0) return DriftKind.PhantomPosition;
            return DriftKind.None;
        }
    }
}
