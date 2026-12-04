using System;
using System.Linq;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public readonly struct Bytes : IEquatable<Bytes>
    {
        private readonly byte[]? bytes;
        public Bytes(byte[] bytes) => this.bytes = (byte[])(bytes ?? throw new ArgumentNullException(nameof(bytes))).Clone();
        public int Length => bytes?.Length ?? 0;
        public byte[] ToArray() => bytes == null ? Array.Empty<byte>() : (byte[])bytes.Clone();
        public bool Equals(Bytes other) => (bytes ?? Array.Empty<byte>()).SequenceEqual(other.bytes ?? Array.Empty<byte>());
        public override bool Equals(object? obj) => obj is Bytes other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                foreach (var value in bytes ?? Array.Empty<byte>()) hash = hash * 31 + value;
                return hash;
            }
        }
        public override string ToString() => BitConverter.ToString(bytes ?? Array.Empty<byte>()).Replace("-", "").ToLowerInvariant();
        public static bool operator ==(Bytes left, Bytes right) => left.Equals(right);
        public static bool operator !=(Bytes left, Bytes right) => !left.Equals(right);
    }
}
