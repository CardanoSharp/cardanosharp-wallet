using System;

namespace CardanoSharp.Wallet.Encoding
{
    internal static class StrictEncoding
    {
        public static byte[] ParseHex(string hex, string what)
        {
            if (hex is null) throw new ArgumentNullException(nameof(hex));
            if (hex.Length % 2 != 0) throw new FormatException($"{what} hex must have an even number of digits.");
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = (byte)((Digit(hex[2 * i], what) << 4) | Digit(hex[2 * i + 1], what));
            return bytes;
        }

        private static int Digit(char c, string what) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => throw new FormatException($"{what} hex contains '{c}', which is not a hexadecimal digit.")
        };

        public static byte[] DecodeBech32(string bech32, string what, out string prefix)
        {
            if (bech32 is null) throw new ArgumentNullException(nameof(bech32));
            try
            {
                if (!Bech32.HasValidChars(bech32)) throw new FormatException("Invalid bech32 characters.");
                return Bech32.Decode(bech32, out _, out prefix);
            }
            catch (Exception e) { throw new FormatException($"{what} is not valid bech32.", e); }
        }
    }
}
