using System.Numerics;
using Blake2Fast;

namespace TxModelShape;

// Value-equality bytes. v5 keys dictionaries on byte[] (reference equality), which breaks
// lookups for withdrawals, mint, voting procedures. Every hash/key in v6 uses this instead.
public readonly struct Bytes : IEquatable<Bytes>
{
    private readonly byte[]? _value;
    public Bytes(ReadOnlySpan<byte> value) => _value = value.ToArray();
    public static Bytes FromHex(string hex) => new(Convert.FromHexString(hex));
    public ReadOnlySpan<byte> Span => _value ?? [];
    public int Length => _value?.Length ?? 0;
    public bool Equals(Bytes other) => Span.SequenceEqual(other.Span);
    public override bool Equals(object? obj) => obj is Bytes b && Equals(b);
    public override int GetHashCode() { var h = new HashCode(); h.AddBytes(Span); return h.ToHashCode(); }
    public override string ToString() => Convert.ToHexString(Span).ToLowerInvariant();
    public static bool operator ==(Bytes a, Bytes b) => a.Equals(b);
    public static bool operator !=(Bytes a, Bytes b) => !a.Equals(b);
}

// ---- VARIANT A (KeepRaw as the property type, Pallas style) -----------------------------
// The wrapper, not the value, owns the original bytes. Editing the inner value (via `with`
// or ToBuilder) produces a new T with no wrapper, so stale bytes can't survive an edit.
public sealed class KeepRaw<T>
{
    public T Value { get; }
    public ReadOnlyMemory<byte>? OriginalBytes { get; }
    public KeepRaw(T value, ReadOnlyMemory<byte>? originalBytes = null) { Value = value; OriginalBytes = originalBytes; }
    public bool IsDecoded => OriginalBytes is not null;

    // Callers rarely need to know a value is wrapped: tx.Body.Value.Fee or ((TransactionBody)tx.Body).Fee
    public static implicit operator T(KeepRaw<T> raw) => raw.Value;
    public static implicit operator KeepRaw<T>(T value) => new(value);

    public ReadOnlyMemory<byte> GetBytes(Func<T, byte[]> encode) => OriginalBytes ?? encode(Value);
    public override string ToString() => $"{Value} [{(IsDecoded ? $"original {OriginalBytes!.Value.Length} B" : "new")}]";
}

public static class Hash
{
    public static Bytes Blake2b256(ReadOnlySpan<byte> data) => new(Blake2b.ComputeHash(32, data));
    public static Bytes Blake2b224(ReadOnlySpan<byte> data) => new(Blake2b.ComputeHash(28, data));
}

public sealed record UnitInterval(BigInteger Numerator, BigInteger Denominator)
{
    public override string ToString() => $"{Numerator}/{Denominator}";
}

public sealed record ExUnits(ulong Mem, ulong Steps);

public sealed record Anchor(string Url, Bytes DataHash);

// ---- Credentials -------------------------------------------------------------------------
// [0, addr_keyhash] / [1, script_hash]. Used by certs, withdrawals, committee, voters.
public abstract record Credential(Bytes Hash)
{
    public sealed record KeyHash(Bytes Hash) : Credential(Hash) { public override string ToString() => $"key:{Hash}"; }
    public sealed record ScriptHash(Bytes Hash) : Credential(Hash) { public override string ToString() => $"script:{Hash}"; }
}

public abstract record DRep
{
    public sealed record KeyHash(Bytes Hash) : DRep { public override string ToString() => $"drep key:{Hash}"; }
    public sealed record ScriptHash(Bytes Hash) : DRep { public override string ToString() => $"drep script:{Hash}"; }
    public sealed record AlwaysAbstain : DRep { public override string ToString() => "always abstain"; }
    public sealed record AlwaysNoConfidence : DRep { public override string ToString() => "always no confidence"; }
}

// reward_account is an address (header + credential). Kept as bytes with a typed view.
public sealed record RewardAccount(Bytes Raw)
{
    public byte Header => Raw.Span[0];
    public Credential Credential => (Header & 0x10) == 0
        ? new Credential.KeyHash(new Bytes(Raw.Span[1..])) : new Credential.ScriptHash(new Bytes(Raw.Span[1..]));
    public override string ToString() => $"reward:{Raw}";
}
