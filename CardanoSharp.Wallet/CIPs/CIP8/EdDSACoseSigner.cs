using CardanoSharp.Wallet.CIPs.CIP8.Models;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Models.Keys;
using System;
using System.Linq;
using CardanoSharp.Wallet.Models.Addresses;
using CardanoSharp.Wallet.Utilities;
using PeterO.Cbor2;
using System.Collections.Generic;

namespace CardanoSharp.Wallet.CIPs.CIP8
{
    public class EdDsaCoseSigner : ICoseSigner
    {
        public CoseSign1 BuildCoseSign1(
            byte[] payload, PrivateKey signingKey, byte[] externalAad = null, byte[] address = null, bool hashed = false)
        {
            if (hashed) payload = HashUtility.Blake2b224(payload);
            var protectedHeaderMap = new ProtectedHeaderMap(
                new HeaderMap(AlgorithmId.EdDsa, address: address));

            // following cardano-signer example. 
            // https://github.com/gitmachtl/cardano-signer/blob/e792768944c8f8d5244a418472cc14028e95aa27/src/cardano-signer.js#L608
            var unprotected = new HeaderMap(otherHeaders: new Dictionary<object, object>
            {
                {"hashed", hashed}
            });

            var headers = new Headers(@protected: protectedHeaderMap, unprotected);

            // Signing the CBOR bytes representation of the SigStructure wrapping around the payload
            var sigStructure = new SigStructure(
                sigContext: SigContext.Signature1,
                bodyProtected: protectedHeaderMap.Bytes,
                externalAad: externalAad ?? Array.Empty<byte>(),
                payload: payload);
            var sigStructureCborBytes = sigStructure.GetCbor().EncodeToBytes();
            var signedSigStructure = signingKey.Sign(sigStructureCborBytes);

            return new CoseSign1(headers: headers, payload: payload, signature: signedSigStructure);
        }

        internal static bool Owns(byte[] publicKey, byte[] address)
        {
            Address.FromBytes(address);
            return address[0] >> 4 is 0 or 2 or 4 or 6 or 14 &&
                HashUtility.Blake2b224(publicKey).SequenceEqual(address.Skip(1).Take(28));
        }

        public bool VerifyCoseSign1(
            CoseSign1 coseSign1, PublicKey verificationKey, byte[] externalAad = null, byte[] address = null)
        {
            if (verificationKey?.Key?.Length != 32 || coseSign1?.Signature.Length != 64) return false;
            try
            {
                var headers = CBORObject.DecodeFromBytes(coseSign1.Headers.Protected.Bytes);
                if (headers.Type != CBORType.Map || !CBORObject.FromObject(-8).Equals(headers[1])) return false;
                var claim = headers["address"]?.GetByteString();
                if (address != null && (address.Length == 0 || claim == null || !address.SequenceEqual(claim))) return false;
                if (claim?.Length > 0 && !Owns(verificationKey.Key, claim)) return false;
            }
            catch (Exception e) when (e is CBORException or InvalidOperationException or FormatException or ArgumentException)
            {
                return false;
            }

            var sigStructure = new SigStructure(
                sigContext: SigContext.Signature1,
                bodyProtected: coseSign1.Headers.Protected.Bytes,
                payload: coseSign1.Payload,
                externalAad: externalAad);
            var sigStructureCborBytes = sigStructure.GetCbor().EncodeToBytes();

            return verificationKey.Verify(sigStructureCborBytes, coseSign1.Signature);
        }

    }
}
