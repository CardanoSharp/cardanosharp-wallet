using System;
using System.Linq;
using CardanoSharp.Wallet.CIPs.CIP30.Models;
using CardanoSharp.Wallet.CIPs.CIP8;
using CardanoSharp.Wallet.Encoding;
using CardanoSharp.Wallet.Models.Addresses;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Utilities;
using PeterO.Cbor2;

namespace CardanoSharp.Wallet.CIPs.CIP30.Extensions.Models
{
    public static class DataSignatureExtensions
    {
        public static bool Verify(this DataSignature signature) => VerifyCore(signature, null, null, null);

        public static bool Verify(this DataSignature signature, Address address, byte[] payload, bool hashed = false) =>
            address?.GetBytes() != null && payload != null && VerifyCore(signature, address.GetBytes(), payload, hashed);

        private static bool VerifyCore(DataSignature data, byte[]? address, byte[]? payload, bool? hashed)
        {
            if (data?.Key == null || data.Signature == null) return false;
            try
            {
                var key = data.GetCoseKey();
                var message = data.GetCoseSign1();
                if (hashed.HasValue && hashed.Value != message.Hashed) return false;
                if (message.Hashed && message.Payload.Length != 28) return false;
                if (payload != null && !message.Payload.SequenceEqual(message.Hashed ? HashUtility.Blake2b224(payload) : payload))
                    return false;

                var sign1 = new CIP8.Models.CoseSign1(
                    new CIP8.Models.Headers(new CIP8.Models.ProtectedHeaderMap(message.Headers)),
                    message.Payload, message.Signature);
                return new EdDsaCoseSigner().VerifyCoseSign1(sign1, new PublicKey(key.Key, Array.Empty<byte>()), address: address!);
            }
            catch (Exception e) when (e is CBORException or FormatException or ArgumentException or InvalidOperationException
                or OverflowException or InvalidCastException or NotSupportedException)
            {
                return false;
            }
        }

        public static CoseKey GetCoseKey(this DataSignature dataSignature) =>
            CBORObject.DecodeFromBytes(StrictEncoding.ParseHex(dataSignature.Key!, "COSE key")).GetCoseKey();

        public static CoseSign1 GetCoseSign1(this DataSignature dataSignature) =>
            CBORObject.DecodeFromBytes(StrictEncoding.ParseHex(dataSignature.Signature!, "COSE signature")).GetCoseSign1();
    }
}
