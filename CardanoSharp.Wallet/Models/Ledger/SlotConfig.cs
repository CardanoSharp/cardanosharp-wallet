using System;
using System.Numerics;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record SlotConfig(ulong ZeroSlot, long ZeroTimeMilliseconds, long SlotLengthMilliseconds)
    {
        public long SlotLengthMilliseconds { get; } = SlotLengthMilliseconds > 0
            ? SlotLengthMilliseconds : throw new ArgumentOutOfRangeException(nameof(SlotLengthMilliseconds));

        public ulong UnixTimeToSlot(long unixTimeMilliseconds)
        {
            var delta = (BigInteger)unixTimeMilliseconds - ZeroTimeMilliseconds;
            var slots = BigInteger.DivRem(delta, SlotLengthMilliseconds, out var remainder);
            var slot = ZeroSlot + slots - (remainder.Sign < 0 ? 1 : 0);
            if (slot.Sign < 0 || slot > ulong.MaxValue) throw new ArgumentOutOfRangeException(nameof(unixTimeMilliseconds));
            return (ulong)slot;
        }

        public long SlotToUnixTime(ulong slot) =>
            (long)(ZeroTimeMilliseconds + ((BigInteger)slot - ZeroSlot) * SlotLengthMilliseconds);
    }
}
