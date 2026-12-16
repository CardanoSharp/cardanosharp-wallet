using System;
using System.Linq;
using CardanoSharp.Wallet.Encoding;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Models.Governance
{
    public sealed record GovernanceCredentialId
    {
        public GovernanceCredentialId(GovernanceKeyRole role, Bytes hash, bool isScript)
        {
            if (!GovernancePrefixes.Roles.Contains(role))
                throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown governance key role.");
            if (hash.Length != 28)
                throw new ArgumentException($"A credential hash is 28 bytes, not {hash.Length}.", nameof(hash));
            Role = role;
            Hash = hash;
            IsScript = isScript;
        }

        public GovernanceKeyRole Role { get; }
        public Bytes Hash { get; }
        public bool IsScript { get; }

        public byte Cip129Header => (byte)(((int)Role << 4) | (IsScript ? 0x03 : 0x02));

        public byte[] ToCip129Bytes() => new[] { Cip129Header }.Concat(Hash.ToArray()).ToArray();

        public string ToCip129Hex() => ToCip129Bytes().ToStringHex();

        public string ToCip129Bech32() => Bech32.Encode(ToCip129Bytes(), GovernancePrefixes.Of(Role));

        public static GovernanceCredentialId FromCip129Bytes(byte[] bytes)
        {
            if (bytes is null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length != 29)
                throw new FormatException($"A CIP-129 credential ID is a header byte and a 28-byte hash, not {bytes.Length} bytes.");
            var keyType = bytes[0] >> 4;
            var credentialType = bytes[0] & 0x0F;
            if (keyType > (int)GovernanceKeyRole.DRep || credentialType is not (0x02 or 0x03))
                throw new FormatException($"Header 0x{bytes[0]:x2} is not a CIP-129 committee hot, committee cold or DRep header.");
            return new GovernanceCredentialId((GovernanceKeyRole)keyType, new Bytes(bytes.Skip(1).ToArray()), credentialType == 0x03);
        }

        public static GovernanceCredentialId FromCip129Hex(string hex) => FromCip129Bytes(StrictEncoding.ParseHex(hex, "Governance credential ID"));

        public static GovernanceCredentialId FromCip129Bech32(string bech32)
        {
            var bytes = StrictEncoding.DecodeBech32(bech32, "Governance credential ID", out var prefix);
            return FromCip129(bytes, prefix);
        }

        public static GovernanceCredentialId FromLegacyBech32(string bech32)
        {
            var bytes = StrictEncoding.DecodeBech32(bech32, "Governance credential ID", out var prefix);
            return FromLegacy(bytes, prefix);
        }

        public static GovernanceCredentialId FromBech32(string bech32)
        {
            var bytes = StrictEncoding.DecodeBech32(bech32, "Governance credential ID", out var prefix);
            return bytes.Length switch
            {
                29 => FromCip129(bytes, prefix),
                28 => FromLegacy(bytes, prefix),
                _ => throw new FormatException($"A governance credential ID is 29 bytes (CIP-129) or 28 bytes (legacy CIP-105), not {bytes.Length}.")
            };
        }

        private static GovernanceCredentialId FromCip129(byte[] bytes, string prefix)
        {
            var id = FromCip129Bytes(bytes);
            if (GovernancePrefixes.Of(id.Role) != prefix)
                throw new FormatException($"Header 0x{bytes[0]:x2} is a {GovernancePrefixes.Of(id.Role)} ID, but the prefix is {prefix}.");
            return id;
        }

        private static GovernanceCredentialId FromLegacy(byte[] bytes, string prefix)
        {
            if (bytes.Length != 28)
                throw new FormatException($"A legacy CIP-105 governance ID is a 28-byte hash, not {bytes.Length} bytes.");
            foreach (var role in GovernancePrefixes.Roles)
            {
                var rolePrefix = GovernancePrefixes.Of(role);
                if (prefix == rolePrefix) return new GovernanceCredentialId(role, new Bytes(bytes), false);
                if (prefix == rolePrefix + "_script") return new GovernanceCredentialId(role, new Bytes(bytes), true);
            }
            throw new FormatException($"Prefix {prefix} is not a legacy CIP-105 governance ID prefix.");
        }
    }
}
