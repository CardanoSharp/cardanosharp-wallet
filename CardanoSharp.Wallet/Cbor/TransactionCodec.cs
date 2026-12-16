using System;
using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class TransactionCodec : ICborCodec<Transaction>
    {
        public static TransactionCodec Instance { get; } = new TransactionCodec();

        public Transaction Read(CborReader reader)
        {
            reader.ReadStartArray();
            var body = CborEncoding.Read(reader, TransactionBodyCodec.Instance);
            var witnessSet = CborEncoding.Read(reader, TransactionWitnessSetCodec.Instance);
            var isValid = reader.PeekState() == CborReaderState.Boolean ? reader.ReadBoolean() : true;
            Bytes? auxiliaryData = null;
            if (reader.PeekState() == CborReaderState.Null) reader.ReadNull();
            else
            {
                auxiliaryData = new Bytes(reader.ReadEncodedValue().ToArray());
                if (!IsAuxiliaryDataShape(auxiliaryData.Value)) throw new FormatException("Auxiliary data must be a map, an array or tag 259.");
            }
            reader.ReadEndArray();
            return new Transaction(body, witnessSet, isValid, auxiliaryData);
        }

        public void Write(CborWriter writer, Transaction value)
        {
            writer.WriteStartArray(4);
            value.Body.Write(writer);
            value.WitnessSet.Write(writer);
            writer.WriteBoolean(value.IsValid);
            if (value.AuxiliaryData.HasValue) writer.WriteEncodedValue(value.AuxiliaryData.Value.ToArray());
            else writer.WriteNull();
            writer.WriteEndArray();
        }

        internal static bool IsAuxiliaryDataShape(Bytes value)
        {
            if (!OutputPayload.IsSingleItem(value)) return false;
            var reader = new CborReader(value.ToArray(), CborConformanceMode.Lax);
            var state = reader.PeekState();
            return state == CborReaderState.StartMap || state == CborReaderState.StartArray ||
                state == CborReaderState.Tag && reader.ReadTag() == (CborTag)259;
        }
    }
}
