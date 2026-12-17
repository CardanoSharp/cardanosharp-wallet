using System;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    internal static class OutputPayload
    {
        internal static bool IsSingleItem(Bytes payload) => Check(payload, reader => reader.SkipValue());

        private static bool Check(Bytes payload, Action<CborReader> read)
        {
            if (payload.Length == 0) return false;
            try
            {
                var reader = new CborReader(payload.ToArray(), CborConformanceMode.Lax);
                read(reader);
                return reader.BytesRemaining == 0;
            }
            catch (Exception error) when (error is CborContentException || error is InvalidOperationException || error is FormatException)
            {
                return false;
            }
        }
    }
}
