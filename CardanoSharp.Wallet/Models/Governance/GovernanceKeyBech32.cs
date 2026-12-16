using System;
using System.Linq;
using CardanoSharp.Wallet.Encoding;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Models.Keys;

namespace CardanoSharp.Wallet.Models.Governance
{
    public static class GovernanceKeyBech32
    {
        private static readonly (GovernanceKeyForm Form, string Suffix, int Length)[] Forms =
        {
            (GovernanceKeyForm.SigningKey, "_sk", 64),
            (GovernanceKeyForm.ExtendedSigningKey, "_xsk", 96),
            (GovernanceKeyForm.VerificationKey, "_vk", 32),
            (GovernanceKeyForm.ExtendedVerificationKey, "_xvk", 64),
            (GovernanceKeyForm.VerificationKeyHash, "_vkh", 28)
        };

        public static string SigningKey(PrivateKey key, GovernanceKeyRole role)
        {
            Require(key.Key, 64, "signing key");
            if (key.Chaincode.Length is not (0 or 32))
                throw new ArgumentException($"A signing key's chain code is absent or 32 bytes, not {key.Chaincode.Length}.");
            return Encode(key.Key, role, GovernanceKeyForm.SigningKey);
        }

        public static string ExtendedSigningKey(PrivateKey key, GovernanceKeyRole role)
        {
            Require(key.Key, 64, "extended signing key's key");
            Require(key.Chaincode, 32, "extended signing key's chain code");
            return Encode(key.ToBytes(), role, GovernanceKeyForm.ExtendedSigningKey);
        }

        public static string VerificationKey(PublicKey key, GovernanceKeyRole role) =>
            Encode(Require(key.Key, 32, "verification key"), role, GovernanceKeyForm.VerificationKey);

        public static string ExtendedVerificationKey(PublicKey key, GovernanceKeyRole role)
        {
            Require(key.Key, 32, "extended verification key's key");
            Require(key.Chaincode, 32, "extended verification key's chain code");
            return Encode(key.Key.Concat(key.Chaincode).ToArray(), role, GovernanceKeyForm.ExtendedVerificationKey);
        }

        public static string VerificationKeyHash(PublicKey key, GovernanceKeyRole role) =>
            Encode(key.GetKeyHash(), role, GovernanceKeyForm.VerificationKeyHash);

        public static DecodedGovernanceKey Decode(string bech32)
        {
            var bytes = StrictEncoding.DecodeBech32(bech32, "Governance key", out var prefix);
            foreach (var role in GovernancePrefixes.Roles)
            {
                foreach (var (form, suffix, length) in Forms)
                {
                    if (prefix != GovernancePrefixes.Of(role) + suffix) continue;
                    if (bytes.Length != length)
                        throw new FormatException($"A {prefix} value is {length} bytes, not {bytes.Length}.");
                    return new DecodedGovernanceKey(role, form, bytes);
                }
            }
            throw new FormatException($"Prefix {prefix} is not a CIP-105 governance key prefix.");
        }

        private static string Encode(byte[] bytes, GovernanceKeyRole role, GovernanceKeyForm form) =>
            Bech32.Encode(bytes, GovernancePrefixes.Of(role) + Forms.Single(f => f.Form == form).Suffix);

        private static byte[] Require(byte[] bytes, int length, string what) =>
            bytes.Length == length ? bytes : throw new ArgumentException($"A CIP-105 {what} is {length} bytes, not {bytes.Length}.");
    }

    public sealed class DecodedGovernanceKey
    {
        private readonly byte[] bytes;

        internal DecodedGovernanceKey(GovernanceKeyRole role, GovernanceKeyForm form, byte[] bytes)
        {
            Role = role;
            Form = form;
            this.bytes = bytes;
        }

        public GovernanceKeyRole Role { get; }
        public GovernanceKeyForm Form { get; }
        public byte[] Bytes => (byte[])bytes.Clone();

        public PrivateKey ToPrivateKey() => Form switch
        {
            GovernanceKeyForm.SigningKey or GovernanceKeyForm.ExtendedSigningKey => PrivateKey.FromBytes(bytes),
            _ => throw new InvalidOperationException($"A {Form} is not a private key.")
        };

        public PublicKey ToPublicKey() => Form switch
        {
            GovernanceKeyForm.VerificationKey => new PublicKey(Bytes, Array.Empty<byte>()),
            GovernanceKeyForm.ExtendedVerificationKey => new PublicKey(bytes.Take(32).ToArray(), bytes.Skip(32).ToArray()),
            _ => throw new InvalidOperationException($"A {Form} is not a public key.")
        };
    }
}
