using System;
using CardanoSharp.Wallet.Encoding;
using Chaos.NaCl;

namespace CardanoSharp.Wallet.Models.Keys
{
    public class PrivateKey
    {
        private const string NormalPrefix = "ed25519_sk";
        private const string ExtendedPrefix = "ed25519e_sk";
        private const string Bip32Prefix = "xprv";

        public byte[] Key { get; }
        public byte[] Chaincode { get; }

        public PrivateKey(byte[] key, byte[] chaincode)
        {
            Key = key;
            Chaincode = chaincode;
        }

        public byte[] ToBytes()
        {
            var bytes = new byte[Key.Length + Chaincode.Length];
            Buffer.BlockCopy(Key, 0, bytes, 0, Key.Length);
            Buffer.BlockCopy(Chaincode, 0, bytes, Key.Length, Chaincode.Length);
            return bytes;
        }

        public static PrivateKey FromBytes(byte[] bytes)
        {
            if (bytes is null) throw new ArgumentNullException(nameof(bytes));
            return bytes.Length switch
            {
                32 or 64 => new PrivateKey((byte[])bytes.Clone(), Array.Empty<byte>()),
                96 => new PrivateKey(Slice(bytes, 0, 64), Slice(bytes, 64, 32)),
                _ => throw new FormatException($"A private key is 32, 64 or 96 bytes, not {bytes.Length}.")
            };
        }

        public static PrivateKey FromHex(string hex) => FromBytes(StrictEncoding.ParseHex(hex, "Private key"));

        public string ToBech32() => (Key.Length, Chaincode.Length) switch
        {
            (32, 0) => Bech32.Encode(Key, NormalPrefix),
            (64, 0) => Bech32.Encode(Key, ExtendedPrefix),
            (64, 32) => Bech32.Encode(ToBytes(), Bip32Prefix),
            _ => throw new InvalidOperationException("Only 32-byte, 64-byte and 64-byte-plus-chain-code keys have a bech32 form.")
        };

        public static PrivateKey FromBech32(string bech32)
        {
            var bytes = StrictEncoding.DecodeBech32(bech32, "Private key", out var prefix);
            var expected = prefix switch
            {
                NormalPrefix => 32,
                ExtendedPrefix => 64,
                Bip32Prefix => 96,
                _ => throw new FormatException($"Private key prefix '{prefix}' is not {NormalPrefix}, {ExtendedPrefix} or {Bip32Prefix}.")
            };
            if (bytes.Length != expected) throw new FormatException($"A {prefix} key is {expected} bytes, not {bytes.Length}.");
            return FromBytes(bytes);
        }

        public byte[] To128Xprv()
        {
            if (Key.Length != 64 || Chaincode.Length != 32)
                throw new InvalidOperationException("Only a 64-byte key with a 32-byte chain code has a 128-byte xprv form.");
            var bytes = new byte[128];
            Buffer.BlockCopy(Key, 0, bytes, 0, 64);
            Buffer.BlockCopy(Ed25519.GetPublicKey((byte[])Key.Clone()), 0, bytes, 64, 32);
            Buffer.BlockCopy(Chaincode, 0, bytes, 96, 32);
            return bytes;
        }

        public static PrivateKey From128Xprv(byte[] bytes)
        {
            if (bytes is null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length != 128) throw new FormatException($"A 128-byte xprv is 128 bytes, not {bytes.Length}.");
            return new PrivateKey(Slice(bytes, 0, 64), Slice(bytes, 96, 32));
        }

        private static byte[] Slice(byte[] bytes, int offset, int length)
        {
            var slice = new byte[length];
            Buffer.BlockCopy(bytes, offset, slice, 0, length);
            return slice;
        }
    }
}
