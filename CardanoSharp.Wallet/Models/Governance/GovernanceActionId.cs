using System;
using CardanoSharp.Wallet.Encoding;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Models.Governance
{
    public sealed record GovernanceActionId
    {
        public const string Cip129Prefix = "gov_action";

        public GovernanceActionId(Bytes transactionId, uint index)
        {
            if (transactionId.Length != 32)
                throw new ArgumentException($"A transaction ID is 32 bytes, not {transactionId.Length}.", nameof(transactionId));
            if (index > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(index), index, "A governance action index fits in 16 bits.");
            TransactionId = transactionId;
            Index = index;
        }

        public Bytes TransactionId { get; }
        public uint Index { get; }

        public byte[] ToCip129Bytes()
        {
            var indexBytes = Index <= byte.MaxValue ? new[] { (byte)Index } : new[] { (byte)(Index >> 8), (byte)Index };
            var bytes = new byte[32 + indexBytes.Length];
            Buffer.BlockCopy(TransactionId.ToArray(), 0, bytes, 0, 32);
            Buffer.BlockCopy(indexBytes, 0, bytes, 32, indexBytes.Length);
            return bytes;
        }

        public string ToCip129Hex() => ToCip129Bytes().ToStringHex();

        public string ToCip129Bech32() => Bech32.Encode(ToCip129Bytes(), Cip129Prefix);

        public static GovernanceActionId FromCip129Bytes(byte[] bytes)
        {
            if (bytes is null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length is < 33 or > 34)
                throw new FormatException($"A CIP-129 governance action ID is a 32-byte transaction ID and a 1- or 2-byte index, not {bytes.Length} bytes.");
            var txId = new byte[32];
            Buffer.BlockCopy(bytes, 0, txId, 0, 32);
            var index = bytes.Length == 33 ? bytes[32] : (uint)((bytes[32] << 8) | bytes[33]);
            return new GovernanceActionId(new Bytes(txId), index);
        }

        public static GovernanceActionId FromCip129Hex(string hex) => FromCip129Bytes(StrictEncoding.ParseHex(hex, "Governance action ID"));

        public static GovernanceActionId FromCip129Bech32(string bech32)
        {
            var bytes = StrictEncoding.DecodeBech32(bech32, "Governance action ID", out var prefix);
            if (prefix != Cip129Prefix)
                throw new FormatException($"A CIP-129 governance action ID has prefix {Cip129Prefix}, not {prefix}.");
            return FromCip129Bytes(bytes);
        }
    }
}
