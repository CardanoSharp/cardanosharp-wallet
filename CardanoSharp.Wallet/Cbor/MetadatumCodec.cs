using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Numerics;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class MetadatumCodec : ICborCodec<Metadatum>
    {
        internal const int MaxDecodeDepth = 16_384;
        public static MetadatumCodec Instance { get; } = new MetadatumCodec();

        public Metadatum Read(CborReader reader)
        {
            var stack = new Stack<List<Metadatum>>();
            while (true)
            {
                if (stack.Count >= MaxDecodeDepth && reader.PeekState() != CborReaderState.EndMap &&
                    reader.PeekState() != CborReaderState.EndArray) throw new FormatException("Metadata nesting exceeds the decode limit.");
                Metadatum node;
                switch (reader.PeekState())
                {
                    case CborReaderState.StartArray:
                        reader.ReadStartArray();
                        stack.Push(new List<Metadatum>());
                        continue;
                    case CborReaderState.StartMap:
                        reader.ReadStartMap();
                        stack.Push(new List<Metadatum>());
                        continue;
                    case CborReaderState.EndArray:
                        reader.ReadEndArray();
                        node = new MetadatumList(stack.Pop());
                        break;
                    case CborReaderState.EndMap:
                        reader.ReadEndMap();
                        node = new MetadatumMap(Pairs(stack.Pop()));
                        break;
                    case CborReaderState.UnsignedInteger:
                        node = new MetadatumInt(reader.ReadUInt64());
                        break;
                    case CborReaderState.NegativeInteger:
                        node = new MetadatumInt(-BigInteger.One - reader.ReadCborNegativeIntegerRepresentation());
                        break;
                    case CborReaderState.ByteString:
                    case CborReaderState.StartIndefiniteLengthByteString:
                        node = new MetadatumBytes(new Bytes(reader.ReadByteString()), historical: true);
                        break;
                    case CborReaderState.TextString:
                    case CborReaderState.StartIndefiniteLengthTextString:
                        var text = new CborReader(reader.ReadEncodedValue(), CborConformanceMode.Strict).ReadTextString();
                        node = new MetadatumText(text, historical: true);
                        break;
                    default: throw new FormatException("Expected a metadata integer, bytes, text, list or map.");
                }
                if (stack.Count == 0) return node;
                stack.Peek().Add(node);
            }
        }

        private static IEnumerable<KeyValuePair<Metadatum, Metadatum>> Pairs(List<Metadatum> items)
        {
            for (int i = 0; i < items.Count; i += 2)
                yield return new KeyValuePair<Metadatum, Metadatum>(items[i], items[i + 1]);
        }

        public void Write(CborWriter writer, Metadatum value)
        {
            var stack = new Stack<(Metadatum Node, int Index)>();
            stack.Push((value, 0));
            while (stack.Count > 0)
            {
                var (node, index) = stack.Pop();
                switch (node)
                {
                    case MetadatumInt n:
                        if (n.Value.Sign >= 0) writer.WriteUInt64((ulong)n.Value);
                        else writer.WriteCborNegativeIntegerRepresentation((ulong)(-n.Value - 1));
                        break;
                    case MetadatumBytes b: writer.WriteByteString(b.Value.ToArray()); break;
                    case MetadatumText t: writer.WriteTextString(t.Value); break;
                    case MetadatumList list:
                        if (index == 0) writer.WriteStartArray(list.Items.Count);
                        if (index == list.ChildCount) writer.WriteEndArray();
                        else
                        {
                            stack.Push((node, index + 1));
                            stack.Push((list.Items[index], 0));
                        }
                        break;
                    case MetadatumMap map:
                        if (index == 0) writer.WriteStartMap(map.Entries.Count);
                        if (index == map.ChildCount) writer.WriteEndMap();
                        else
                        {
                            stack.Push((node, index + 2));
                            var pair = map.Entries[index / 2];
                            stack.Push((pair.Value, 0));
                            stack.Push((pair.Key, 0));
                        }
                        break;
                    default: throw new ArgumentException("Expected a metadatum.", nameof(value));
                }
            }
        }
    }
}
