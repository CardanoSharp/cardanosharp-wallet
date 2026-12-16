using System;
using System.Linq;
using CardanoSharp.Wallet.Encoding;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Models.Keys;

namespace CardanoSharp.Wallet.Models.Governance
{
    public static class GovernanceKeyBech32
    {
        public static string SigningKey(PrivateKey key, GovernanceKeyRole role) =>
            Encode(Require(key.Key, 64, "signing key"), role, GovernanceKeyForm.SigningKey);

        public static string ExtendedSigningKey(PrivateKey key, GovernanceKeyRole role) =>
            Encode(Require(key.ToBytes(), 96, "extended signing key"), role, GovernanceKeyForm.ExtendedSigningKey);

        public static string VerificationKey(PublicKey key, GovernanceKeyRole role) =>
            Encode(Require(key.Key, 32, "verification key"), role, GovernanceKeyForm.VerificationKey);

        public static string ExtendedVerificationKey(PublicKey key, GovernanceKeyRole role) =>
            Encode(Require(Concat(key.Key, key.Chaincode), 64, "extended verification key"), role, GovernanceKeyForm.ExtendedVerificationKey);

        public static string VerificationKeyHash(PublicKey key, GovernanceKeyRole role) =>
            Encode(key.GetKeyHash(), role, GovernanceKeyForm.VerificationKeyHash);

        public static DecodedGovernanceKey Decode(string bech32)
        {
            var bytes = StrictEncoding.DecodeBech32(bech32, "Governance key", out var prefix);
            foreach (var role in GovernancePrefixes.Roles)
            {
                foreach (GovernanceKeyForm form in Enum.GetValues(typeof(GovernanceKeyForm)))
                {
                    if (prefix != GovernancePrefixes.Of(role) + Suffix(form)) continue;
                    if (bytes.Length != Length(form))
                        throw new FormatException($"A {prefix} value is {Length(form)} bytes, not {bytes.Length}.");
                    return new DecodedGovernanceKey(role, form, bytes);
                }
            }
            throw new FormatException($"Prefix {prefix} is not a CIP-105 governance key prefix.");
        }

        internal static int Length(GovernanceKeyForm form) => form switch
        {
            GovernanceKeyForm.SigningKey => 64,
            GovernanceKeyForm.ExtendedSigningKey => 96,
            GovernanceKeyForm.VerificationKey => 32,
            GovernanceKeyForm.ExtendedVerificationKey => 64,
            _ => 28
        };

        private static string Suffix(GovernanceKeyForm form) => form switch
        {
            GovernanceKeyForm.SigningKey => "_sk",
            GovernanceKeyForm.ExtendedSigningKey => "_xsk",
            GovernanceKeyForm.VerificationKey => "_vk",
            GovernanceKeyForm.ExtendedVerificationKey => "_xvk",
            _ => "_vkh"
        };

        private static string Encode(byte[] bytes, GovernanceKeyRole role, GovernanceKeyForm form) =>
            Bech32.Encode(bytes, GovernancePrefixes.Of(role) + Suffix(form));

        private static byte[] Require(byte[] bytes, int length, string what) =>
            bytes.Length == length ? bytes : throw new ArgumentException($"A CIP-105 {what} is {length} bytes, not {bytes.Length}.");

        private static byte[] Concat(byte[] a, byte[] b)
        {
            var bytes = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, bytes, 0, a.Length);
            Buffer.BlockCopy(b, 0, bytes, a.Length, b.Length);
            return bytes;
        }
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
