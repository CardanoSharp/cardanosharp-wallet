using System;
using System.Formats.Cbor;
using System.Linq;
using System.Numerics;
using System.Text;

namespace CardanoSharp.Wallet.Models.Addresses
{
    internal static class ByronEncoding
    {
        private const string Alphabet = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";

        internal static string Encode(byte[] bytes)
        {
            var value = new BigInteger(bytes.Reverse().Concat(new byte[] { 0 }).ToArray());
            var digits = new StringBuilder();
            while (value > 0)
            {
                value = BigInteger.DivRem(value, 58, out var digit);
                digits.Append(Alphabet[(int)digit]);
            }
            return new string(digits.ToString().Reverse().ToArray());
        }

        internal static byte[] Decode(string text)
        {
            if (string.IsNullOrEmpty(text) || text[0] == '1') throw new FormatException("Invalid Byron address.");
            var value = BigInteger.Zero;
            foreach (var ch in text)
            {
                var digit = Alphabet.IndexOf(ch);
                if (digit < 0) throw new FormatException("Invalid base58 character.");
                value = value * 58 + digit;
            }
            return value.ToByteArray().Reverse().SkipWhile(b => b == 0).ToArray();
        }

        internal static (byte[] Attributes, uint Magic) Parse(byte[] bytes)
        {
            try
            {
                var outer = new CborReader(bytes);
                if (outer.ReadStartArray() != 2 || outer.ReadTag() != (CborTag)24)
                    throw new FormatException("Invalid Byron envelope.");
                var payload = outer.ReadByteString();
                if (outer.ReadUInt32() != Crc32(payload)) throw new FormatException("Invalid Byron checksum.");
                outer.ReadEndArray();
                var inner = new CborReader(payload);
                if (inner.ReadStartArray() != 3 || inner.ReadByteString().Length != 28)
                    throw new FormatException("Invalid Byron root.");
                var attributes = inner.ReadEncodedValue().ToArray();
                if (inner.ReadUInt32() > 2) throw new FormatException("Invalid Byron address type.");
                inner.ReadEndArray();
                if (outer.BytesRemaining != 0 || inner.BytesRemaining != 0) throw new FormatException("Trailing Byron bytes.");
                return (attributes, NetworkMagic(attributes));
            }
            catch (Exception e) when (e is InvalidOperationException or CborContentException or OverflowException)
            {
                throw new FormatException("Malformed Byron address.", e);
            }
        }

        private static uint NetworkMagic(byte[] attributes)
        {
            var reader = new CborReader(attributes);
            var count = reader.ReadStartMap() ?? throw new FormatException("Expected definite Byron attributes.");
            uint magic = 764824073;
            for (var i = 0; i < count; i++)
            {
                switch (reader.ReadUInt32())
                {
                    case 1: reader.ReadByteString(); break;
                    case 2:
                        var nested = new CborReader(reader.ReadByteString());
                        magic = nested.ReadUInt32();
                        if (nested.BytesRemaining != 0) throw new FormatException("Invalid Byron protocol magic.");
                        break;
                    default: throw new FormatException("Unknown Byron attribute.");
                }
            }
            reader.ReadEndMap();
            return magic;
        }

        private static uint Crc32(byte[] bytes)
        {
            var crc = uint.MaxValue;
            foreach (var b in bytes)
            {
                crc ^= b;
                for (var bit = 0; bit < 8; bit++)
                    crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
            return ~crc;
        }
    }
}
