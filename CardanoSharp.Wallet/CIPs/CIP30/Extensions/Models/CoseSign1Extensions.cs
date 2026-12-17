using CardanoSharp.Wallet.CIPs.CIP30.Models;
using PeterO.Cbor2;
using System;

namespace CardanoSharp.Wallet.CIPs.CIP30.Extensions.Models
{
    public static class CoseSign1Extensions
    {
        public static CoseSign1 GetCoseSign1(this CBORObject coseSign1Cbor)
        {
            //validation
            if (coseSign1Cbor == null)
            {
                throw new ArgumentNullException(nameof(coseSign1Cbor));
            }
            if (coseSign1Cbor.Type != CBORType.Array)
            {
                throw new ArgumentException($"{nameof(coseSign1Cbor)} is not expected type CBORType.Array");
            }
            if (coseSign1Cbor.Count != 4)
            {
                throw new ArgumentException($"{nameof(coseSign1Cbor)} does not contain expected 4 keys");
            }
            if (coseSign1Cbor[1].Type != CBORType.Map)
            {
                throw new ArgumentException($"{nameof(coseSign1Cbor)}[1] 'headers' is not expected type CBORType.Map");
            }
            if (!coseSign1Cbor[1].ContainsKey("hashed"))
            {
                throw new ArgumentException($"{nameof(coseSign1Cbor)}[1] 'headers' does not contain mandatory header 'hashed'");
            }

            var payload = coseSign1Cbor[2].GetByteString();
            var sig = coseSign1Cbor[3].GetByteString();
            var flag = coseSign1Cbor[1]["hashed"];
            if (flag.Type != CBORType.Boolean) throw new ArgumentException("Expected a boolean hashed header.");
            
            var headers = coseSign1Cbor[0].GetByteString();

            return new CoseSign1()
            {
                Signature = sig,
                Payload = payload,
                Hashed = flag.AsBoolean(),
                Headers = headers
            };
        }

        public static byte[] GetSigStructure(this CoseSign1 coseSign1)
        {
            return CBORObject.NewArray()
                .Add("Signature1")
                .Add(coseSign1.Headers)
                .Add(Array.Empty<byte>())
                .Add(coseSign1.GetPayload())
                .EncodeToBytes();
        }
    }
}