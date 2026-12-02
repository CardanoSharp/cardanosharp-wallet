using System.Formats.Cbor;

namespace TxModelShape;

// ---- VARIANT B: original bytes live inside each model type --------------------------------
// tx.Body.Fee instead of tx.Body.Value.Fee. Only the body is modelled here (fee only), enough
// to run the same real-chain vector through both variants.

public abstract record CborItem
{
    public ReadOnlyMemory<byte>? OriginalBytes { get; init; }
}

// B1: a plain record. `with` copies every field, OriginalBytes included.
public sealed record BodyB1 : CborItem
{
    public ulong Fee { get; init; }
    public Bytes Id => Hash.Blake2b256((OriginalBytes ?? throw new InvalidOperationException("needs re-encode")).Span);
}

// B2: the guard. A hand-written copy constructor clears OriginalBytes, so `with` drops it.
// Every field must be copied by hand here; a field added later and forgotten is silently lost.
public sealed record BodyB2 : CborItem
{
    public ulong Fee { get; init; }
    public BodyB2() { }
    private BodyB2(BodyB2 other) : base(other) { Fee = other.Fee; OriginalBytes = null; }
    public bool NeedsReencode => OriginalBytes is null;
}

public static class VariantB
{
    public static (BodyB1, BodyB2) DecodeBody(ReadOnlyMemory<byte> txCbor)
    {
        var r = new CborReader(txCbor, CborConformanceMode.Lax);
        r.ReadStartArray();
        var raw = r.ReadEncodedValue();
        var fee = Decoder.Body(new CborReader(raw, CborConformanceMode.Lax)).Fee;
        return (new BodyB1 { Fee = fee, OriginalBytes = raw }, new BodyB2 { Fee = fee, OriginalBytes = raw });
    }
}
