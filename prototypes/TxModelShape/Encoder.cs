using System.Formats.Cbor;

namespace TxModelShape;

// Only what the prototype needs to show ADR 0001's claim: a decoded tx re-serializes from its
// original bytes, and adding a witness re-encodes the witness set alone. Encoding newly built
// bodies the CSL way is implementation work, not a model-shape question.
public static class Encoder
{
    public static byte[] EncodeBody(TransactionBody body) =>
        throw new NotImplementedException("PROTOTYPE: encoding a new body (CSL style) is out of scope for the shape question.");

    public static byte[] EncodeTransaction(Transaction tx)
    {
        var w = new CborWriter(CborConformanceMode.Lax, convertIndefiniteLengthEncodings: false);
        w.WriteStartArray(4);
        w.WriteEncodedValue(tx.Body.GetBytes(EncodeBody).Span);
        w.WriteEncodedValue(tx.WitnessSet.GetBytes(EncodeWitnessSet).Span);
        w.WriteBoolean(tx.IsValid);
        if (tx.AuxiliaryData is null) w.WriteNull();
        else w.WriteEncodedValue(tx.AuxiliaryData.GetBytes(_ => throw new NotImplementedException()).Span);
        w.WriteEndArray();
        return w.Encode();
    }

    // CSL style: definite-length map, ascending keys, tag 258 on every set.
    public static byte[] EncodeWitnessSet(TransactionWitnessSet ws)
    {
        var w = new CborWriter(CborConformanceMode.Lax, convertIndefiniteLengthEncodings: false);
        var fields = new List<Action>();
        void Set<T>(int key, IReadOnlyList<T>? items, Action<T> write)
        {
            if (items is null) return;
            fields.Add(() =>
            {
                w.WriteUInt64((ulong)key);
                w.WriteTag((CborTag)258);
                w.WriteStartArray(items.Count);
                foreach (var i in items) write(i);
                w.WriteEndArray();
            });
        }
        void Raw<T>(KeepRaw<T> k) => w.WriteEncodedValue(k.GetBytes(_ => throw new NotImplementedException("PROTOTYPE: new item encoder")).Span);

        Set(0, ws.VKeyWitnesses, v => { w.WriteStartArray(2); w.WriteByteString(v.VKey.Span); w.WriteByteString(v.Signature.Span); w.WriteEndArray(); });
        Set(1, ws.NativeScripts, Raw);
        Set(2, ws.BootstrapWitnesses, b => { w.WriteStartArray(4); w.WriteByteString(b.PublicKey.Span); w.WriteByteString(b.Signature.Span); w.WriteByteString(b.ChainCode.Span); w.WriteByteString(b.Attributes.Span); w.WriteEndArray(); });
        Set(3, ws.PlutusV1Scripts, s => w.WriteByteString(s.Span));
        Set(4, ws.PlutusData, Raw);
        if (ws.Redeemers is not null) fields.Add(() => { w.WriteUInt64(5); Raw(ws.Redeemers); });
        Set(6, ws.PlutusV2Scripts, s => w.WriteByteString(s.Span));
        Set(7, ws.PlutusV3Scripts, s => w.WriteByteString(s.Span));

        w.WriteStartMap(fields.Count);
        foreach (var f in fields) f();
        w.WriteEndMap();
        return w.Encode();
    }
}
