using System.Formats.Cbor;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class TransactionCodec : ICborCodec<Transaction>
    {
        public static TransactionCodec Instance { get; } = new TransactionCodec();

        private readonly TransactionBodyCodec? bodyCodec;
        private static readonly TransactionCodec Historical = new(TransactionBodyCodec.Historical);
        private static readonly TransactionCodec Conway = new(TransactionBodyCodec.Conway);

        public TransactionCodec() { }
        private TransactionCodec(TransactionBodyCodec bodyCodec) => this.bodyCodec = bodyCodec;
        internal static TransactionCodec ForEra(LedgerEra era) => era == LedgerEra.Conway ? Conway : Historical;

        public Transaction Read(CborReader reader)
        {
            reader.ReadStartArray();
            var body = CborEncoding.Read(reader, bodyCodec ?? TransactionBodyCodec.Instance);
            var witnessSet = CborEncoding.Read(reader, TransactionWitnessSetCodec.Instance);
            var isValid = reader.PeekState() == CborReaderState.Boolean ? reader.ReadBoolean() : true;
            KeepRaw<AuxiliaryData>? auxiliaryData = null;
            if (reader.PeekState() == CborReaderState.Null) reader.ReadNull();
            else auxiliaryData = CborEncoding.Read(reader, AuxiliaryDataCodec.Instance);
            reader.ReadEndArray();
            return new Transaction(body, witnessSet, isValid, auxiliaryData);
        }

        public void Write(CborWriter writer, Transaction value)
        {
            writer.WriteStartArray(4);
            value.Body.Write(writer, bodyCodec);
            value.WitnessSet.Write(writer);
            writer.WriteBoolean(value.IsValid);
            if (value.AuxiliaryData != null) value.AuxiliaryData.Write(writer);
            else writer.WriteNull();
            writer.WriteEndArray();
        }
    }
}
