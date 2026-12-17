using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Numerics;
using System.Text.Json;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public enum MetadataJsonSchema { BasicConversions, DetailedSchema }

    internal static class MetadataJson
    {
        private static readonly IComparer<string> KeyOrder = Comparer<string>.Create((left, right) =>
        {
            for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
            {
                var difference = char.ConvertToUtf32(left, i) - char.ConvertToUtf32(right, i);
                if (difference != 0) return difference;
                if (char.IsHighSurrogate(left[i])) i++;
            }
            return left.Length.CompareTo(right.Length);
        });

        internal static Metadatum Parse(string json, MetadataJsonSchema schema)
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 128 });
            return schema switch
            {
                MetadataJsonSchema.BasicConversions => Basic(document.RootElement),
                MetadataJsonSchema.DetailedSchema => Detailed(document.RootElement),
                _ => throw new ArgumentOutOfRangeException(nameof(schema))
            };
        }

        private static Metadatum Detailed(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object || element.EnumerateObject().Count() != 1)
                throw new FormatException("Expected one tagged metadata value.");
            var tag = element.EnumerateObject().Single();
            var value = tag.Value;
            return (tag.Name, value.ValueKind) switch
            {
                ("int", JsonValueKind.Number) => Integer(value),
                ("bytes", JsonValueKind.String) => BytesFromHex(value.GetString()!),
                ("string", JsonValueKind.String) => new MetadatumText(value.GetString()!),
                ("list", JsonValueKind.Array) => new MetadatumList(value.EnumerateArray().Select(Detailed)),
                ("map", JsonValueKind.Array) => new MetadatumMap(value.EnumerateArray().Select(Pair)),
                _ => throw new FormatException("Invalid metadata tag or value.")
            };
        }

        private static KeyValuePair<Metadatum, Metadatum> Pair(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("k", out var key) ||
                !element.TryGetProperty("v", out var value)) throw new FormatException("Expected a k/v pair.");
            return new KeyValuePair<Metadatum, Metadatum>(Detailed(key), Detailed(value));
        }

        internal static string Format(Metadatum value, MetadataJsonSchema schema)
        {
            if (!Enum.IsDefined(typeof(MetadataJsonSchema), schema)) throw new ArgumentOutOfRangeException(nameof(schema));
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { MaxDepth = 128 }))
                Write(writer, value, schema == MetadataJsonSchema.DetailedSchema);
            return System.Text.Encoding.UTF8.GetString(stream.ToArray());
        }

        private static void Write(Utf8JsonWriter writer, Metadatum value, bool detailed)
        {
            if (detailed)
            {
                writer.WriteStartObject();
                writer.WritePropertyName(value switch
                {
                    MetadatumInt => "int", MetadatumText => "string", MetadatumBytes => "bytes",
                    MetadatumList => "list", MetadatumMap => "map", _ => throw new FormatException()
                });
            }
            switch (value)
            {
                case MetadatumInt n: writer.WriteRawValue(n.Value.ToString(CultureInfo.InvariantCulture)); break;
                case MetadatumText text: writer.WriteStringValue(text.Value); break;
                case MetadatumBytes bytes: writer.WriteStringValue((detailed ? "" : "0x") + bytes.Value); break;
                case MetadatumList list:
                    writer.WriteStartArray();
                    foreach (var item in list.Items) Write(writer, item, detailed);
                    writer.WriteEndArray();
                    break;
                case MetadatumMap map when detailed:
                    writer.WriteStartArray();
                    foreach (var pair in map.Entries)
                    {
                        writer.WriteStartObject();
                        writer.WritePropertyName("k");
                        Write(writer, pair.Key, true);
                        writer.WritePropertyName("v");
                        Write(writer, pair.Value, true);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    break;
                case MetadatumMap map:
                    var fields = new SortedDictionary<string, Metadatum>(KeyOrder);
                    foreach (var pair in map.Entries)
                    {
                        var name = pair.Key switch
                        {
                            MetadatumInt i => i.Value.ToString(CultureInfo.InvariantCulture),
                            MetadatumText t => t.Value,
                            MetadatumBytes b => "0x" + b.Value,
                            _ => throw new FormatException("Complex keys require DetailedSchema.")
                        };
                        fields[name] = pair.Value;
                    }
                    writer.WriteStartObject();
                    foreach (var field in fields)
                    {
                        writer.WritePropertyName(field.Key);
                        Write(writer, field.Value, false);
                    }
                    writer.WriteEndObject();
                    break;
                default: throw new FormatException("Unsupported metadata variant.");
            }
            if (detailed) writer.WriteEndObject();
        }

        private static Metadatum Basic(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Number => Integer(value),
            JsonValueKind.String => Scalar(value.GetString()!),
            JsonValueKind.Array => new MetadatumList(value.EnumerateArray().Select(Basic)),
            JsonValueKind.Object => BasicMap(value),
            _ => throw new FormatException("Metadata cannot contain null or boolean values.")
        };

        private static Metadatum BasicMap(JsonElement value)
        {
            var entries = new OrderedMap<Metadatum, Metadatum>();
            foreach (var property in value.EnumerateObject().OrderBy(x => x.Name, KeyOrder))
            {
                var key = IsDecimalKey(property.Name)
                    && BigInteger.TryParse(property.Name, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                    && number >= -BigInteger.One - ulong.MaxValue && number <= ulong.MaxValue
                    ? new MetadatumInt(number) : Scalar(property.Name);
                entries[key] = Basic(property.Value);
            }
            return new MetadatumMap(entries);
        }

        private static bool IsDecimalKey(string key)
        {
            if (key.Length == 0) return false;
            var start = key[0] == '+' || key[0] == '-' ? 1 : 0;
            if (start == key.Length) return false;
            for (var i = start; i < key.Length; i++)
                if (key[i] < '0' || key[i] > '9') return false;
            return true;
        }

        private static MetadatumInt Integer(JsonElement value) =>
            new MetadatumInt(BigInteger.Parse(value.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));

        private static Metadatum Scalar(string text) =>
            text.StartsWith("0x", StringComparison.Ordinal) && IsHex(text.Substring(2))
                ? BytesFromHex(text.Substring(2)) : new MetadatumText(text);

        private static bool IsHex(string text) => text.Length % 2 == 0 && text.All(Uri.IsHexDigit);

        private static MetadatumBytes BytesFromHex(string hex)
        {
            if (!IsHex(hex)) throw new FormatException("Expected hexadecimal bytes.");
            if (hex.Length > 2 * Metadatum.MaxScalarBytes) throw new ArgumentOutOfRangeException(nameof(hex));
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return new MetadatumBytes(new Bytes(bytes));
        }
    }
}
