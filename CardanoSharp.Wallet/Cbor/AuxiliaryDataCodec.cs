using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class AuxiliaryDataCodec : ICborCodec<AuxiliaryData>
    {
        public static AuxiliaryDataCodec Instance { get; } = new AuxiliaryDataCodec();

        public AuxiliaryData Read(CborReader reader)
        {
            if (reader.PeekState() == CborReaderState.StartMap)
                return new AuxiliaryData { Metadata = ReadMetadata(reader) };
            if (reader.PeekState() == CborReaderState.StartArray)
            {
                reader.ReadStartArray();
                var data = new AuxiliaryData { Metadata = ReadMetadata(reader), NativeScripts = ReadNative(reader) };
                reader.ReadEndArray();
                return data;
            }
            if (reader.ReadTag() != (CborTag)259) throw new FormatException("Expected auxiliary data tag 259.");
            reader.ReadStartMap();
            var seen = new HashSet<ulong>();
            IReadOnlyDictionary<ulong, Metadatum>? metadata = null;
            List<NativeScript>? native = null;
            List<PlutusScript>? plutus = null;
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var key = reader.ReadUInt64();
                if (!seen.Add(key)) throw new FormatException("Duplicate auxiliary data key.");
                switch (key)
                {
                    case 0: metadata = ReadMetadata(reader); break;
                    case 1: native = ReadNative(reader); break;
                    case 2:
                    case 3:
                    case 4:
                        plutus ??= new List<PlutusScript>();
                        reader.ReadStartArray();
                        while (reader.PeekState() != CborReaderState.EndArray)
                            plutus.Add(PlutusScript.FromRawBytes((Language)(key - 2), reader.ReadByteString()));
                        reader.ReadEndArray();
                        break;
                    default: throw new FormatException("Unknown auxiliary data key.");
                }
            }
            reader.ReadEndMap();
            return new AuxiliaryData { Metadata = metadata, NativeScripts = native, PlutusScripts = plutus, PreferAlonzoFormat = true };
        }

        private static List<NativeScript> ReadNative(CborReader reader)
        {
            var scripts = new List<NativeScript>();
            reader.ReadStartArray();
            while (reader.PeekState() != CborReaderState.EndArray) scripts.Add(NativeScriptCodec.Instance.Read(reader));
            reader.ReadEndArray();
            return scripts;
        }

        public void Write(CborWriter writer, AuxiliaryData value)
        {
            var native = value.NativeScripts;
            var plutus = value.PlutusScripts;
            if (!value.UsesTag)
            {
                if (native != null) writer.WriteStartArray(2);
                WriteMetadata(writer, value.Metadata!);
                if (native != null)
                {
                    WriteNative(writer, native);
                    writer.WriteEndArray();
                }
                return;
            }

            var languages = plutus?.ToLookup(x => x.Language);
            var count = (value.Metadata == null ? 0 : 1) + (native == null ? 0 : 1);
            if (languages != null) count += languages.Count + (languages.Contains(Language.PlutusV1) ? 0 : 1);
            writer.WriteTag((CborTag)259);
            writer.WriteStartMap(count);
            if (value.Metadata != null)
            {
                writer.WriteUInt64(0);
                WriteMetadata(writer, value.Metadata);
            }
            if (native != null)
            {
                writer.WriteUInt64(1);
                WriteNative(writer, native);
            }
            if (languages != null)
            {
                foreach (var language in new[] { Language.PlutusV1, Language.PlutusV2, Language.PlutusV3 })
                {
                    if (language != Language.PlutusV1 && !languages.Contains(language)) continue;
                    writer.WriteUInt64((ulong)language + 2);
                    var scripts = languages[language];
                    writer.WriteStartArray(scripts.Count());
                    foreach (var script in scripts) writer.WriteByteString(script.Bytes.ToArray());
                    writer.WriteEndArray();
                }
            }
            writer.WriteEndMap();
        }

        private static void WriteNative(CborWriter writer, IReadOnlyList<NativeScript> scripts)
        {
            writer.WriteStartArray(scripts.Count);
            foreach (var script in scripts) NativeScriptCodec.Instance.Write(writer, script);
            writer.WriteEndArray();
        }

        private static IReadOnlyDictionary<ulong, Metadatum> ReadMetadata(CborReader reader)
        {
            reader.ReadStartMap();
            var labels = new OrderedMap<ulong, Metadatum>();
            while (reader.PeekState() != CborReaderState.EndMap)
                labels.Add(reader.ReadUInt64(), MetadatumCodec.Instance.Read(reader));
            reader.ReadEndMap();
            return labels;
        }

        private static void WriteMetadata(CborWriter writer, IReadOnlyDictionary<ulong, Metadatum> labels)
        {
            writer.WriteStartMap(labels.Count);
            foreach (var pair in labels)
            {
                writer.WriteUInt64(pair.Key);
                MetadatumCodec.Instance.Write(writer, pair.Value);
            }
            writer.WriteEndMap();
        }
    }
}
