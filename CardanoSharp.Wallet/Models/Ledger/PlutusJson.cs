using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CardanoSharp.Wallet.Encoding;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public enum PlutusJsonSchema { DetailedSchema, BasicConversions }

    public abstract partial record PlutusData
    {
        public static PlutusData FromJson(string json, PlutusJsonSchema schema = PlutusJsonSchema.DetailedSchema)
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 128 });
            return PlutusJson.Read(doc.RootElement, PlutusJson.Basic(schema));
        }

        public string ToJson(PlutusJsonSchema schema = PlutusJsonSchema.DetailedSchema) =>
            PlutusJson.Write(this, PlutusJson.Basic(schema)).ToJsonString(PlutusJson.Options);
    }

    internal static class PlutusJson
    {
        internal static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 128
        };

        internal static bool Basic(PlutusJsonSchema schema) => schema switch
        {
            PlutusJsonSchema.BasicConversions => true,
            PlutusJsonSchema.DetailedSchema => false,
            _ => throw new ArgumentOutOfRangeException(nameof(schema))
        };

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly IComparer<string> KeyOrder = Comparer<string>.Create((x, y) =>
            LedgerOrder.Compare(new Bytes(Utf8.GetBytes(x)), new Bytes(Utf8.GetBytes(y))));

        private static PlutusData BasicString(string text, bool key)
        {
            if (text.StartsWith("0x", StringComparison.Ordinal)) return Hex(text.Substring(2));
            if (key && TryIntegerKey(text, out var n))
                return PlutusData.Integer(n);
            return PlutusData.Bytes(Utf8.GetBytes(text));
        }

        private static bool TryIntegerKey(string text, out BigInteger number)
        {
            number = default;
            var start = text.Length > 0 && text[0] is '+' or '-' ? 1 : 0;
            if (start == text.Length || text[start] == '_') return false;
            for (var i = start; i < text.Length; i++)
                if (text[i] != '_' && (text[i] < '0' || text[i] > '9')) return false;
            return BigInteger.TryParse(text.Replace("_", ""), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);
        }

        private static PlutusBytes Hex(string text)
        {
            try { return PlutusData.Bytes(StrictEncoding.ParseHex(text, "Plutus bytes")); }
            catch (FormatException e) { throw new JsonException("Invalid Plutus hex.", e); }
        }

        private static string BasicBytes(PlutusBytes bytes, bool key)
        {
            try
            {
                var text = Utf8.GetString(bytes.Value.ToArray());
                if (key || !text.Any(char.IsControl)) return text;
            }
            catch (DecoderFallbackException) { }
            return "0x" + bytes.Value;
        }

        internal static PlutusData Read(JsonElement node, bool basic)
        {
            PlutusData Parse(JsonElement item) => Read(item, basic);
            if (node.ValueKind == JsonValueKind.Object)
            {
                var obj = new SortedDictionary<string, JsonElement>(KeyOrder);
                foreach (var p in node.EnumerateObject()) obj[p.Name] = p.Value;
                if (basic)
                    return PlutusMap.FromPairs(obj.Select(p => new KeyValuePair<PlutusData, PlutusData>(
                        BasicString(p.Key, true), Parse(p.Value))));
                if (obj.Count == 2 && obj.TryGetValue("constructor", out var alt) && alt.ValueKind == JsonValueKind.Number &&
                    alt.TryGetUInt64(out var index) && obj.TryGetValue("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
                    return new PlutusConstr(index, fields.EnumerateArray().Select(Parse));
                if (obj.Count != 1) throw new JsonException("Expected a single type tag.");
                if (obj.TryGetValue("bytes", out var bytes) && bytes.ValueKind == JsonValueKind.String) return Hex(bytes.GetString()!);
                if (obj.TryGetValue("list", out var list) && list.ValueKind == JsonValueKind.Array)
                    return new PlutusList(list.EnumerateArray().Select(Parse));
                if (obj.TryGetValue("map", out var map) && map.ValueKind == JsonValueKind.Array)
                    return PlutusMap.FromPairs(map.EnumerateArray().Select(pair =>
                        pair.ValueKind == JsonValueKind.Object && pair.TryGetProperty("k", out var k) && pair.TryGetProperty("v", out var v)
                            ? new KeyValuePair<PlutusData, PlutusData>(Parse(k), Parse(v))
                            : throw new JsonException("Expected a map entry with k and v.")));
                if (obj.TryGetValue("int", out var number)) node = number;
                else throw new JsonException("Invalid Detailed Plutus data.");
            }
            else if (!basic) throw new JsonException("Expected tagged Plutus data.");

            if (node.ValueKind == JsonValueKind.Number && BigInteger.TryParse(node.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n))
                return PlutusData.Integer(n);
            if (basic && node.ValueKind == JsonValueKind.String) return BasicString(node.GetString()!, false);
            if (basic && node.ValueKind == JsonValueKind.Array) return new PlutusList(node.EnumerateArray().Select(Parse));
            throw new JsonException("Invalid Plutus data.");
        }

        internal static JsonNode Write(PlutusData data, bool basic)
        {
            JsonArray Items(IEnumerable<PlutusData> items) => new JsonArray(items.Select(i => Write(i, basic)).ToArray());
            if (data is PlutusConstr c) return new JsonObject { ["constructor"] = c.Alternative, ["fields"] = Items(c.Fields) };
            if (data is PlutusInteger i)
            {
                var number = JsonNode.Parse(i.Value.ToString(CultureInfo.InvariantCulture))!;
                return basic ? number : new JsonObject { ["int"] = number };
            }
            if (data is PlutusBytes b)
                return basic ? JsonValue.Create(BasicBytes(b, false))! : new JsonObject { ["bytes"] = b.Value.ToString() };
            if (data is PlutusList list) return basic ? Items(list.Items) : new JsonObject { ["list"] = Items(list.Items) };
            var entries = ((PlutusMap)data).Entries;
            if (!basic)
            {
                var pairs = new JsonArray();
                foreach (var entry in entries)
                    foreach (var value in entry.Value)
                        pairs.Add(new JsonObject { ["k"] = Write(entry.Key, false), ["v"] = Write(value, false) });
                return new JsonObject { ["map"] = pairs };
            }

            var keys = new SortedDictionary<string, JsonNode>(KeyOrder);
            foreach (var entry in entries)
            {
                if (entry.Value.Count != 1) throw new JsonException("Repeated map keys require DetailedSchema.");
                var key = entry.Key switch
                {
                    PlutusInteger n => n.Value.ToString(CultureInfo.InvariantCulture),
                    PlutusBytes bytes => BasicBytes(bytes, true),
                    _ => throw new JsonException("Complex map keys require DetailedSchema.")
                };
                keys[key] = Write(entry.Value[0], true);
            }
            var result = new JsonObject();
            foreach (var pair in keys) result.Add(pair.Key, pair.Value);
            return result;
        }
    }
}
