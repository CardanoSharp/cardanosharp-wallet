using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class NativeScriptCodec : ICborCodec<NativeScript>
    {
        public static NativeScriptCodec Instance { get; } = new NativeScriptCodec();

        public NativeScript Read(CborReader reader)
        {
            var bytes = reader.ReadEncodedValue().ToArray();
            var inner = new CborReader(bytes, CborConformanceMode.Lax);
            var value = ReadNode(inner, bytes);
            if (inner.BytesRemaining != 0) throw new FormatException("Native script is not one complete CBOR item.");
            return value;
        }

        public void Write(CborWriter writer, NativeScript value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (value.Original.HasValue)
            {
                writer.WriteEncodedValue(value.Original.Value.ToArray());
                return;
            }
            switch (value)
            {
                case ScriptPubkey x:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(0);
                    writer.WriteByteString(x.KeyHash.ToArray());
                    break;
                case ScriptAll x:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(1);
                    WriteScripts(writer, x.Scripts);
                    break;
                case ScriptAny x:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(2);
                    WriteScripts(writer, x.Scripts);
                    break;
                case ScriptNOfK x:
                    writer.WriteStartArray(3);
                    writer.WriteUInt64(3);
                    writer.WriteUInt64(x.N);
                    WriteScripts(writer, x.Scripts);
                    break;
                case TimelockStart x:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(4);
                    writer.WriteUInt64(x.Slot);
                    break;
                case TimelockExpiry x:
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(5);
                    writer.WriteUInt64(x.Slot);
                    break;
                default: throw new ArgumentException("Unknown native script variant.", nameof(value));
            }
            writer.WriteEndArray();
        }

        private static NativeScript ReadNode(CborReader reader, byte[] source)
        {
            var start = source.Length - reader.BytesRemaining;
            reader.ReadStartArray();
            NativeScript result;
            switch (reader.ReadUInt64())
            {
                case 0: result = new ScriptPubkey(TransactionBodyCodec.ReadBytes(reader, 28)); break;
                case 1: result = new ScriptAll(ReadScripts(reader, source)); break;
                case 2: result = new ScriptAny(ReadScripts(reader, source)); break;
                case 3:
                    var n = checked((uint)reader.ReadUInt64());
                    result = new ScriptNOfK(n, ReadScripts(reader, source));
                    break;
                case 4: result = new TimelockStart(reader.ReadUInt64()); break;
                case 5: result = new TimelockExpiry(reader.ReadUInt64()); break;
                default: throw new FormatException("Unknown native script type.");
            }
            reader.ReadEndArray();
            var end = source.Length - reader.BytesRemaining;
            result.Original = new Bytes(source.Skip(start).Take(end - start).ToArray());
            return result;
        }

        private static List<NativeScript> ReadScripts(CborReader reader, byte[] source)
        {
            reader.ReadStartArray();
            var scripts = new List<NativeScript>();
            while (reader.PeekState() != CborReaderState.EndArray) scripts.Add(ReadNode(reader, source));
            reader.ReadEndArray();
            return scripts;
        }

        private static void WriteScripts(CborWriter writer, IReadOnlyList<NativeScript> scripts)
        {
            writer.WriteStartArray(scripts.Count);
            foreach (var script in scripts) Instance.Write(writer, script);
            writer.WriteEndArray();
        }
    }

    public sealed class ScriptRefCodec : ICborCodec<ScriptRef>
    {
        public static ScriptRefCodec Instance { get; } = new ScriptRefCodec();

        public ScriptRef Read(CborReader reader)
        {
            var original = new Bytes(reader.ReadEncodedValue().ToArray());
            var outer = new CborReader(original.ToArray(), CborConformanceMode.Lax);
            if (outer.ReadTag() != CborTag.EncodedCborDataItem) throw new FormatException("Expected embedded CBOR tag 24.");
            var inner = new CborReader(outer.ReadByteString(), CborConformanceMode.Lax);
            var length = inner.ReadStartArray();
            if (length.HasValue && length.Value != 2) throw new FormatException("Script reference is [type, script].");
            var type = inner.ReadUInt64();
            Script script = type switch
            {
                0 => NativeScriptCodec.Instance.Read(inner),
                1 => PlutusScript.FromRawBytes(Language.PlutusV1, inner.ReadByteString()),
                2 => PlutusScript.FromRawBytes(Language.PlutusV2, inner.ReadByteString()),
                3 => PlutusScript.FromRawBytes(Language.PlutusV3, inner.ReadByteString()),
                _ => throw new FormatException("Unknown script reference type: " + type)
            };
            inner.ReadEndArray();
            if (inner.BytesRemaining != 0) throw new FormatException("Script reference is not one complete CBOR item.");
            return new ScriptRef(script) { Original = original };
        }

        public void Write(CborWriter writer, ScriptRef value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (value.Original.HasValue)
            {
                writer.WriteEncodedValue(value.Original.Value.ToArray());
                return;
            }
            var payload = new CborWriter(CborConformanceMode.Lax);
            WritePayload(payload, value.Script);
            writer.WriteTag(CborTag.EncodedCborDataItem);
            writer.WriteByteString(payload.Encode());
        }

        private static void WritePayload(CborWriter writer, Script script)
        {
            writer.WriteStartArray(2);
            switch (script)
            {
                case NativeScript native:
                    writer.WriteUInt64(0);
                    NativeScriptCodec.Instance.Write(writer, native);
                    break;
                case PlutusScript plutus:
                    writer.WriteUInt64((ulong)plutus.Language + 1);
                    writer.WriteByteString(plutus.Bytes.ToArray());
                    break;
                default: throw new ArgumentException("Unknown script variant.", nameof(script));
            }
            writer.WriteEndArray();
        }
    }
}
