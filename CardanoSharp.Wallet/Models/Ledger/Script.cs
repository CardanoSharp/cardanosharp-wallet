using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Utilities;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public enum Language
    {
        PlutusV1 = 0,
        PlutusV2 = 1,
        PlutusV3 = 2
    }

    public abstract record Script
    {
        private protected Script() { }

        internal abstract byte Namespace { get; }
        internal abstract byte[] HashedBytes();

        public Bytes Hash() => new Bytes(HashUtility.Blake2b224(new[] { Namespace }.Concat(HashedBytes()).ToArray()));

        public virtual bool Equals(Script? other) => ReferenceEquals(this, other) || other != null && EqualityContract == other.EqualityContract;
        public override int GetHashCode() => EqualityContract.GetHashCode();
    }

    public sealed record PlutusScript : Script
    {
        public Language Language { get; }
        public Bytes Bytes { get; }

        private PlutusScript(Language language, Bytes bytes)
        {
            if (!Enum.IsDefined(typeof(Language), language)) throw new ArgumentException("Unknown Plutus language: " + (int)language, nameof(language));
            Language = language;
            Bytes = bytes;
        }

        public static PlutusScript FromRawBytes(Language language, byte[] compiledScript) =>
            new PlutusScript(language, new Bytes(compiledScript ?? throw new ArgumentNullException(nameof(compiledScript))));

        public static PlutusScript FromCborBytes(Language language, byte[] cbor)
        {
            if (cbor == null) throw new ArgumentNullException(nameof(cbor));
            try
            {
                var reader = new CborReader(cbor, CborConformanceMode.Lax);
                var bytes = reader.ReadByteString();
                if (reader.BytesRemaining != 0) throw new FormatException("Trailing bytes after the Plutus script.");
                return new PlutusScript(language, new Bytes(bytes));
            }
            catch (Exception error) when (error is CborContentException || error is InvalidOperationException)
            {
                throw new FormatException("A CBOR-wrapped Plutus script is one byte string.", error);
            }
        }

        public byte[] ToCborBytes()
        {
            var writer = new CborWriter(CborConformanceMode.Lax);
            writer.WriteByteString(Bytes.ToArray());
            return writer.Encode();
        }

        internal override byte Namespace => (byte)((int)Language + 1);
        internal override byte[] HashedBytes() => Bytes.ToArray();

        public bool Equals(PlutusScript? other) => other != null && Language == other.Language && Bytes == other.Bytes;
        public override int GetHashCode() => (int)Language * 397 ^ Bytes.GetHashCode();
    }

    public abstract record NativeScript : Script
    {
        internal Bytes? Original { get; set; }

        private protected NativeScript() { }

        public static NativeScript FromBytes(byte[] bytes) => CborEncoding.FromBytes(bytes, NativeScriptCodec.Instance).Value;

        public byte[] ToBytes() => new KeepRaw<NativeScript>(this, NativeScriptCodec.Instance).ToBytes();

        internal override byte Namespace => 0;
        internal override byte[] HashedBytes() => ToBytes();

        public virtual bool Equals(NativeScript? other) => ReferenceEquals(this, other) || other != null && EqualityContract == other.EqualityContract;
        public override int GetHashCode() => EqualityContract.GetHashCode();

        internal static IReadOnlyList<NativeScript> ReadOnly(IEnumerable<NativeScript> scripts, string name)
        {
            if (scripts == null) throw new ArgumentNullException(name);
            var array = scripts.ToArray();
            if (array.Any(x => x == null)) throw new ArgumentException(name + " must contain non-null values.", name);
            return new ReadOnlyCollection<NativeScript>(array);
        }

        internal static int SequenceHash(IEnumerable<NativeScript> scripts)
        {
            unchecked
            {
                var hash = 17;
                foreach (var script in scripts) hash = hash * 397 ^ script.GetHashCode();
                return hash;
            }
        }
    }

    public sealed record ScriptPubkey : NativeScript
    {
        public Bytes KeyHash { get; }
        public ScriptPubkey(Bytes keyHash)
        {
            if (keyHash.Length != 28) throw new ArgumentException("Key hash must contain 28 bytes.", nameof(keyHash));
            KeyHash = keyHash;
        }
        public bool Equals(ScriptPubkey? other) => other != null && KeyHash == other.KeyHash;
        public override int GetHashCode() => KeyHash.GetHashCode();
    }

    public sealed record ScriptAll : NativeScript
    {
        public IReadOnlyList<NativeScript> Scripts { get; }
        public ScriptAll(IEnumerable<NativeScript> scripts) => Scripts = ReadOnly(scripts, nameof(scripts));
        public bool Equals(ScriptAll? other) => other != null && Scripts.SequenceEqual(other.Scripts);
        public override int GetHashCode() => SequenceHash(Scripts) * 3;
    }

    public sealed record ScriptAny : NativeScript
    {
        public IReadOnlyList<NativeScript> Scripts { get; }
        public ScriptAny(IEnumerable<NativeScript> scripts) => Scripts = ReadOnly(scripts, nameof(scripts));
        public bool Equals(ScriptAny? other) => other != null && Scripts.SequenceEqual(other.Scripts);
        public override int GetHashCode() => SequenceHash(Scripts) * 5;
    }

    public sealed record ScriptNOfK : NativeScript
    {
        public long N { get; }
        public IReadOnlyList<NativeScript> Scripts { get; }
        public ScriptNOfK(long n, IEnumerable<NativeScript> scripts)
        {
            N = n;
            Scripts = ReadOnly(scripts, nameof(scripts));
        }
        public bool Equals(ScriptNOfK? other) => other != null && N == other.N && Scripts.SequenceEqual(other.Scripts);
        public override int GetHashCode() => N.GetHashCode() * 397 ^ SequenceHash(Scripts);
    }

    public sealed record TimelockStart : NativeScript
    {
        public ulong Slot { get; }
        public TimelockStart(ulong slot) => Slot = slot;
        public bool Equals(TimelockStart? other) => other != null && Slot == other.Slot;
        public override int GetHashCode() => Slot.GetHashCode() * 7;
    }

    public sealed record TimelockExpiry : NativeScript
    {
        public ulong Slot { get; }
        public TimelockExpiry(ulong slot) => Slot = slot;
        public bool Equals(TimelockExpiry? other) => other != null && Slot == other.Slot;
        public override int GetHashCode() => Slot.GetHashCode() * 11;
    }

    public sealed record ScriptRef
    {
        internal Bytes? Original { get; set; }
        public Script Script { get; }

        public ScriptRef(Script script) => Script = script ?? throw new ArgumentNullException(nameof(script));

        public static ScriptRef FromBytes(byte[] payload) => CborEncoding.FromBytes(payload, ScriptRefCodec.Instance).Value;

        public byte[] ToBytes() => new KeepRaw<ScriptRef>(this, ScriptRefCodec.Instance).ToBytes();

        public Bytes Hash() => Script.Hash();

        public bool Equals(ScriptRef? other) => other != null && Script.Equals(other.Script);
        public override int GetHashCode() => Script.GetHashCode();
    }
}
