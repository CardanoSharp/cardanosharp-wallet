using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record ProtocolParameters
    {
        public ProtocolVersion Version { get; }
        public FeeParameters Fees { get; }
        public CostModels CostModels { get; }
        public ulong CoinsPerUtxoByte { get; }
        public uint MaxTxSize { get; }
        public uint MaxValueSize { get; }
        public ExUnits MaxTxExUnits { get; }
        public uint CollateralPercentage { get; }
        public uint MaxCollateralInputs { get; }
        public ulong KeyDeposit { get; }
        public ulong PoolDeposit { get; }
        public ulong DRepDeposit { get; }
        public ulong GovActionDeposit { get; }

        public ProtocolParameters(ProtocolVersion version, FeeParameters fees, CostModels costModels,
            ulong coinsPerUtxoByte, uint maxTxSize, uint maxValueSize, ExUnits maxTxExUnits,
            uint collateralPercentage, uint maxCollateralInputs, ulong keyDeposit, ulong poolDeposit,
            ulong dRepDeposit, ulong govActionDeposit)
        {
            Version = version ?? throw new ArgumentNullException(nameof(version));
            if (version.Major != 9 && version.Major != 10)
                throw new ArgumentException("Conway requires protocol major version 9 or 10.", nameof(version));
            Fees = fees ?? throw new ArgumentNullException(nameof(fees));
            CostModels = costModels ?? throw new ArgumentNullException(nameof(costModels));
            CheckModel(costModels.PlutusV1, 166, "PlutusV1");
            CheckModel(costModels.PlutusV2, 175, "PlutusV2");
            CheckModel(costModels.PlutusV3, 251, "PlutusV3");
            CoinsPerUtxoByte = coinsPerUtxoByte;
            MaxTxSize = maxTxSize > 0 ? maxTxSize : throw new ArgumentOutOfRangeException(nameof(maxTxSize));
            MaxValueSize = maxValueSize > 0 ? maxValueSize : throw new ArgumentOutOfRangeException(nameof(maxValueSize));
            MaxTxExUnits = maxTxExUnits ?? throw new ArgumentNullException(nameof(maxTxExUnits));
            CollateralPercentage = collateralPercentage;
            MaxCollateralInputs = maxCollateralInputs;
            KeyDeposit = keyDeposit;
            PoolDeposit = poolDeposit;
            DRepDeposit = dRepDeposit;
            GovActionDeposit = govActionDeposit;
        }

        private static void CheckModel(IReadOnlyList<long>? model, int minimum, string name)
        {
            if (model == null || model.Count < minimum)
                throw new ArgumentException($"{name} requires at least {minimum} cost parameters.");
        }

        public static ProtocolParameters FromKoiosJson(string json) => Parse(json, true);
        public static ProtocolParameters FromBlockfrostJson(string json) => Parse(json, false);

        private static ProtocolParameters Parse(string json, bool koios)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (koios && root.ValueKind == JsonValueKind.Array)
            {
                if (root.GetArrayLength() != 1) throw new FormatException("Supply exactly one Koios epoch.");
                root = root[0];
            }
            var fields = Fields(root, "parameters");
            string Read(string field) => Required(fields, field).ToString();
            ulong Number(string field) => ulong.TryParse(Read(field), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? n : throw new FormatException($"Expected an unsigned integer for {field}.");
            uint Small(string field) => uint.TryParse(Read(field), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                ? n : throw new FormatException($"Expected an unsigned 32-bit integer for {field}.");
            NonnegativeInterval Price(string field) => ParsePrice(Read(field), field);

            var modelsKey = koios ? "cost_models" : "cost_models_raw";
            var models = Fields(Required(fields, modelsKey), modelsKey);
            var costs = new Dictionary<byte, long[]>();
            foreach (var entry in models)
            {
                byte id = entry.Key switch
                {
                    "PlutusV1" => 0, "PlutusV2" => 1, "PlutusV3" => 2,
                    _ => throw new FormatException($"Unknown cost model {entry.Key}.")
                };
                if (entry.Value.ValueKind != JsonValueKind.Array) throw new FormatException($"Expected an array for {entry.Key}.");
                costs[id] = entry.Value.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out var n)
                    ? n : throw new FormatException($"Expected signed Int64 costs for {entry.Key}.")).ToArray();
            }

            return new ProtocolParameters(
                new ProtocolVersion(Small(koios ? "protocol_major" : "protocol_major_ver"), Small(koios ? "protocol_minor" : "protocol_minor_ver")),
                new FeeParameters(Number("min_fee_a"), Number("min_fee_b"), new ExUnitPrices(Price("price_mem"), Price("price_step")),
                    Price("min_fee_ref_script_cost_per_byte")),
                new CostModels(costs), Number("coins_per_utxo_size"), Small("max_tx_size"), Small("max_val_size"),
                new ExUnits(Number("max_tx_ex_mem"), Number("max_tx_ex_steps")), Small("collateral_percent"),
                Small("max_collateral_inputs"), Number("key_deposit"), Number("pool_deposit"), Number("drep_deposit"), Number("gov_action_deposit"));
        }

        private static Dictionary<string, JsonElement> Fields(JsonElement value, string name)
        {
            if (value.ValueKind != JsonValueKind.Object) throw new FormatException($"Expected a JSON object for {name}.");
            var fields = new Dictionary<string, JsonElement>();
            foreach (var field in value.EnumerateObject())
            {
                if (fields.ContainsKey(field.Name)) throw new FormatException($"Duplicate {field.Name}.");
                fields.Add(field.Name, field.Value);
            }
            return fields;
        }

        private static JsonElement Required(Dictionary<string, JsonElement> fields, string key) =>
            fields.TryGetValue(key, out var value) ? value : throw new FormatException($"Missing {key}.");

        private static NonnegativeInterval ParsePrice(string text, string field)
        {
            if (text.Length > 128) throw new FormatException($"Excessive precision for {field}.");
            var match = Regex.Match(text, @"\A([0-9]+)(?:/([0-9]+)|(?:\.([0-9]+))?(?:[eE]([+-]?[0-9]{1,3}))?)\z");
            if (!match.Success) throw new FormatException($"Invalid nonnegative price for {field}.");
            var fraction = match.Groups[3].Value;
            var scale = fraction.Length - (match.Groups[4].Success ? int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture) : 0);
            var numerator = BigInteger.Parse(match.Groups[1].Value + fraction, CultureInfo.InvariantCulture);
            var denominator = match.Groups[2].Success ? BigInteger.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture)
                : BigInteger.Pow(10, Math.Max(0, scale));
            if (denominator.IsZero) throw new FormatException($"Zero denominator for {field}.");
            if (scale < 0) numerator *= BigInteger.Pow(10, -scale);
            var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
            if (numerator / divisor > ulong.MaxValue || denominator / divisor > ulong.MaxValue)
                throw new FormatException($"{field} exceeds UInt64 rational precision.");
            return new NonnegativeInterval((ulong)(numerator / divisor), (ulong)(denominator / divisor));
        }
    }
}
