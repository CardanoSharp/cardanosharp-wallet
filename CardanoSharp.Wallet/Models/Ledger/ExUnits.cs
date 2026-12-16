using System;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record ExUnits
    {
        public ulong Memory { get; }
        public ulong Steps { get; }

        public ExUnits(ulong memory, ulong steps)
        {
            if (memory > long.MaxValue) throw new ArgumentOutOfRangeException(nameof(memory), memory, "Execution memory is at most Int64.MaxValue.");
            if (steps > long.MaxValue) throw new ArgumentOutOfRangeException(nameof(steps), steps, "Execution steps are at most Int64.MaxValue.");
            Memory = memory;
            Steps = steps;
        }
    }
}
