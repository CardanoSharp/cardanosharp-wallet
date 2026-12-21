using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Models.Governance;
using CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.Cbor
{
    public sealed class TransactionBodyCodec : ICborCodec<TransactionBody>
    {
        public static TransactionBodyCodec Instance { get; } = new TransactionBodyCodec();

        private readonly bool? certificateList;
        internal static readonly TransactionBodyCodec Historical = new(true);
        internal static readonly TransactionBodyCodec Conway = new(false);

        public TransactionBodyCodec() { }
        private TransactionBodyCodec(bool certificateList) => this.certificateList = certificateList;
        internal static TransactionBodyCodec ForEra(LedgerEra era) => era == LedgerEra.Conway ? Conway : Historical;

        public TransactionBody Read(CborReader reader)
        {
            reader.ReadStartMap();
            var keys = new HashSet<ulong>();
            List<KeepRaw<TransactionInput>>? inputs = null, collateral = null, referenceInputs = null;
            List<KeepRaw<TransactionOutput>>? outputs = null;
            ulong? fee = null, ttl = null, validityStart = null, totalCollateral = null, treasury = null, donation = null;
            KeepRaw<HistoricalUpdate>? update = null;
            OrderedMap<Bytes, ulong>? withdrawals = null;
            Mint? mint = null;
            List<Bytes>? requiredSigners = null;
            Bytes? auxiliaryDataHash = null;
            Bytes? scriptDataHash = null;
            byte? networkId = null;
            KeepRaw<TransactionOutput>? collateralReturn = null;
            VotingProcedures? votes = null;
            List<KeepRaw<Certificate>>? certificates = null;
            List<KeepRaw<ProposalProcedure>>? proposals = null;
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var key = reader.ReadUInt64();
                if (!keys.Add(key)) throw new FormatException("Duplicate transaction body field.");
                switch (key)
                {
                    case 0: inputs = ReadSet(reader, r => CborEncoding.Read(r, InputCodec.Instance), x => x.Value); break;
                    case 1: outputs = ReadArray(reader, OutputCodec.Instance); break;
                    case 2: fee = reader.ReadUInt64(); break;
                    case 3: ttl = reader.ReadUInt64(); break;
                    case 4:
                        ReadSetTag(reader);
                        certificates = ReadArray(reader, CertificateCodec.Instance);
                        break;
                    case 5: withdrawals = ReadWithdrawals(reader); break;
                    case 6: update = CborEncoding.Read(reader, UpdateCodec.Instance); break;
                    case 7: auxiliaryDataHash = ReadBytes(reader, 32); break;
                    case 8: validityStart = reader.ReadUInt64(); break;
                    case 9: mint = ReadMint(reader); break;
                    case 11: scriptDataHash = ReadBytes(reader, 32); break;
                    case 13: collateral = ReadSet(reader, r => CborEncoding.Read(r, InputCodec.Instance), x => x.Value); break;
                    case 14: requiredSigners = ReadSet(reader, r => ReadBytes(r, 28), x => x); break;
                    case 15:
                        var network = reader.ReadUInt64();
                        if (network > 1) throw new FormatException("Network ID must be 0 or 1.");
                        networkId = (byte)network;
                        break;
                    case 16: collateralReturn = CborEncoding.Read(reader, OutputCodec.Instance); break;
                    case 17: totalCollateral = reader.ReadUInt64(); break;
                    case 18: referenceInputs = ReadSet(reader, r => CborEncoding.Read(r, InputCodec.Instance), x => x.Value); break;
                    case 19: votes = VotingCbor.Read(reader); break;
                    case 20: proposals = ReadSet(reader, r => CborEncoding.Read(r, ProposalProcedureCodec.Instance), x => x.Value); break;
                    case 21: treasury = reader.ReadUInt64(); break;
                    case 22:
                        donation = reader.ReadUInt64();
                        if (donation == 0) throw new FormatException("Donation must be positive.");
                        break;
                    default: throw new FormatException("Unsupported transaction body field: " + key);
                }
            }
            reader.ReadEndMap();
            if (inputs == null || outputs == null || fee == null) throw new FormatException("Missing required transaction body field.");
            return new TransactionBody(inputs, outputs, fee.Value, ttl, update)
            {
                UsesCertificateList = certificateList == true,
                Certificates = certificates,
                Withdrawals = withdrawals,
                AuxiliaryDataHash = auxiliaryDataHash,
                ScriptDataHash = scriptDataHash,
                ValidityIntervalStart = validityStart,
                Mint = mint,
                Collateral = collateral,
                RequiredSigners = requiredSigners,
                NetworkId = networkId,
                CollateralReturn = collateralReturn,
                TotalCollateral = totalCollateral,
                ReferenceInputs = referenceInputs,
                CurrentTreasuryValue = treasury,
                Donation = donation,
                VotingProcedures = votes,
                ProposalProcedures = proposals
            };
        }

        public void Write(CborWriter writer, TransactionBody value)
        {
            var asList = certificateList ?? value.UsesCertificateList;
            var fields = new (bool Present, ulong Key, Action Write)[]
            {
                (value.Ttl.HasValue, 3, () => writer.WriteUInt64(value.Ttl!.Value)),
                (value.Certificates != null && (asList || value.Certificates.Count > 0), 4, () =>
                {
                    if (!asList) writer.WriteTag((CborTag)258);
                    WriteArray(writer, value.Certificates!);
                }),
                (value.Withdrawals != null, 5, () => WriteWithdrawals(writer, value.Withdrawals!)),
                (value.Update != null, 6, () => value.Update!.Write(writer)),
                (value.AuxiliaryDataHash.HasValue, 7, () => writer.WriteByteString(value.AuxiliaryDataHash!.Value.ToArray())),
                (value.ValidityIntervalStart.HasValue, 8, () => writer.WriteUInt64(value.ValidityIntervalStart!.Value)),
                (value.Mint != null, 9, () => WriteMint(writer, value.Mint!)),
                (value.ScriptDataHash.HasValue, 11, () => writer.WriteByteString(value.ScriptDataHash!.Value.ToArray())),
                (value.Collateral is { Count: > 0 }, 13, () => WriteSet(writer, value.Collateral!, x => x.Write(writer))),
                (value.RequiredSigners is { Count: > 0 }, 14, () => WriteSet(writer, value.RequiredSigners!, x => writer.WriteByteString(x.ToArray()))),
                (value.NetworkId.HasValue, 15, () => writer.WriteUInt64(value.NetworkId!.Value)),
                (value.CollateralReturn != null, 16, () => value.CollateralReturn!.Write(writer)),
                (value.TotalCollateral.HasValue, 17, () => writer.WriteUInt64(value.TotalCollateral!.Value)),
                (value.ReferenceInputs is { Count: > 0 }, 18, () => WriteSet(writer, value.ReferenceInputs!, x => x.Write(writer))),
                (value.VotingProcedures != null, 19, () => VotingCbor.Write(writer, value.VotingProcedures!)),
                (value.ProposalProcedures is { Count: > 0 }, 20, () => WriteSet(writer, value.ProposalProcedures!, x => x.Write(writer))),
                (value.CurrentTreasuryValue.HasValue, 21, () => writer.WriteUInt64(value.CurrentTreasuryValue!.Value)),
                (value.Donation.HasValue, 22, () => writer.WriteUInt64(value.Donation!.Value))
            };
            writer.WriteStartMap(3 + fields.Count(x => x.Present));
            writer.WriteUInt64(0);
            WriteSet(writer, value.Inputs, x => x.Write(writer));
            writer.WriteUInt64(1);
            WriteArray(writer, value.Outputs);
            writer.WriteUInt64(2);
            writer.WriteUInt64(value.Fee);
            foreach (var field in fields.Where(x => x.Present))
            {
                writer.WriteUInt64(field.Key);
                field.Write();
            }
            writer.WriteEndMap();
        }

        internal static void ReadSetTag(CborReader reader)
        {
            if (reader.PeekState() == CborReaderState.Tag && reader.ReadTag() != (CborTag)258)
                throw new FormatException("Expected set tag 258.");
        }

        internal static void WriteSet<T>(CborWriter writer, IReadOnlyList<T> values, Action<T> write)
        {
            writer.WriteTag((CborTag)258);
            writer.WriteStartArray(values.Count);
            foreach (var value in values) write(value);
            writer.WriteEndArray();
        }

        internal static List<T> ReadSet<T, TKey>(CborReader reader, Func<CborReader, T> read, Func<T, TKey> key)
        {
            ReadSetTag(reader);
            reader.ReadStartArray();
            var result = new List<T>();
            var seen = new HashSet<TKey>();
            while (reader.PeekState() != CborReaderState.EndArray)
            {
                var item = read(reader);
                if (seen.Add(key(item))) result.Add(item);
            }
            reader.ReadEndArray();
            return result;
        }

        private static OrderedMap<Bytes, ulong> ReadWithdrawals(CborReader reader)
        {
            reader.ReadStartMap();
            var result = new OrderedMap<Bytes, ulong>();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var account = new Bytes(reader.ReadByteString());
                if (!TransactionBody.IsRewardAccount(account)) throw new FormatException("Withdrawal key is not a reward account.");
                if (result.ContainsKey(account)) throw new FormatException("Duplicate withdrawal reward account.");
                result.Add(account, reader.ReadUInt64());
            }
            reader.ReadEndMap();
            if (result.Count == 0) throw new FormatException("Withdrawals must be non-empty when present.");
            return result;
        }

        private static void WriteWithdrawals(CborWriter writer, IReadOnlyDictionary<Bytes, ulong> withdrawals)
        {
            writer.WriteStartMap(withdrawals.Count);
            foreach (var withdrawal in withdrawals)
            {
                writer.WriteByteString(withdrawal.Key.ToArray());
                writer.WriteUInt64(withdrawal.Value);
            }
            writer.WriteEndMap();
        }

        private static Mint ReadMint(CborReader reader)
        {
            reader.ReadStartMap();
            var policies = new List<KeyValuePair<Bytes, MintAssets>>();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                var policy = ReadBytes(reader, 28);
                reader.ReadStartMap();
                var assets = new List<KeyValuePair<Bytes, long>>();
                while (reader.PeekState() != CborReaderState.EndMap)
                    assets.Add(new KeyValuePair<Bytes, long>(new Bytes(reader.ReadByteString()), reader.ReadInt64()));
                reader.ReadEndMap();
                policies.Add(new KeyValuePair<Bytes, MintAssets>(policy, new MintAssets(assets)));
            }
            reader.ReadEndMap();
            return new Mint(policies);
        }

        private static void WriteMint(CborWriter writer, Mint mint)
        {
            writer.WriteStartMap(mint.Entries.Count);
            foreach (var policy in mint.Entries)
            {
                writer.WriteByteString(policy.Key.ToArray());
                writer.WriteStartMap(policy.Value.Entries.Count);
                foreach (var asset in policy.Value.Entries)
                {
                    writer.WriteByteString(asset.Key.ToArray());
                    writer.WriteInt64(asset.Value);
                }
                writer.WriteEndMap();
            }
            writer.WriteEndMap();
        }

        private static List<KeepRaw<T>> ReadArray<T>(CborReader reader, ICborCodec<T> codec)
        {
            reader.ReadStartArray();
            var result = new List<KeepRaw<T>>();
            while (reader.PeekState() != CborReaderState.EndArray) result.Add(CborEncoding.Read(reader, codec));
            reader.ReadEndArray();
            return result;
        }

        private static void WriteArray<T>(CborWriter writer, IReadOnlyList<KeepRaw<T>> values)
        {
            writer.WriteStartArray(values.Count);
            foreach (var value in values) value.Write(writer);
            writer.WriteEndArray();
        }

        internal static Bytes ReadBytes(CborReader reader, int length)
        {
            var result = new Bytes(reader.ReadByteString());
            if (result.Length != length) throw new FormatException("Unexpected byte string length.");
            return result;
        }

        internal sealed class InputCodec : ICborCodec<TransactionInput>
        {
            internal static InputCodec Instance { get; } = new InputCodec();
            public TransactionInput Read(CborReader reader)
            {
                reader.ReadStartArray();
                var id = ReadBytes(reader, 32);
                var index = checked((uint)reader.ReadUInt64());
                reader.ReadEndArray();
                return new TransactionInput(id, index);
            }
            public void Write(CborWriter writer, TransactionInput value)
            {
                writer.WriteStartArray(2);
                writer.WriteByteString(value.TransactionId.ToArray());
                writer.WriteUInt64(value.Index);
                writer.WriteEndArray();
            }
        }

        internal sealed class OutputCodec : ICborCodec<TransactionOutput>
        {
            internal static OutputCodec Instance { get; } = new OutputCodec();
            public TransactionOutput Read(CborReader reader)
            {
                if (reader.PeekState() == CborReaderState.StartMap)
                {
                    reader.ReadStartMap();
                    var keys = new HashSet<ulong>();
                    Bytes? mapAddress = null;
                    Value? mapAmount = null;
                    Bytes? datumHash = null;
                    ScriptRef? scriptRef = null;
                    PlutusData? inlineDatum = null;
                    while (reader.PeekState() != CborReaderState.EndMap)
                    {
                        var key = reader.ReadUInt64();
                        if (!keys.Add(key)) throw new FormatException("Duplicate transaction output field.");
                        switch (key)
                        {
                            case 0: mapAddress = new Bytes(reader.ReadByteString()); break;
                            case 1: mapAmount = ValueCodec.Instance.Read(reader); break;
                            case 2:
                                reader.ReadStartArray();
                                var datumKind = reader.ReadUInt64();
                                if (datumKind == 0) datumHash = ReadBytes(reader, 32);
                                else if (datumKind == 1) inlineDatum = ReadEmbeddedDatum(reader);
                                else throw new FormatException("Unknown datum option: " + datumKind);
                                reader.ReadEndArray();
                                break;
                            case 3: scriptRef = ScriptRefCodec.Instance.Read(reader); break;
                            default: throw new FormatException("Unsupported transaction output field: " + key);
                        }
                    }
                    reader.ReadEndMap();
                    if (mapAddress == null || mapAmount == null) throw new FormatException("Missing required transaction output field.");
                    return new TransactionOutput(mapAddress.Value, mapAmount, datumHash, inlineDatum, scriptRef);
                }
                reader.ReadStartArray();
                var address = new Bytes(reader.ReadByteString());
                var amount = ValueCodec.Instance.Read(reader);
                var hash = reader.PeekState() == CborReaderState.EndArray ? (Bytes?)null : ReadBytes(reader, 32);
                reader.ReadEndArray();
                return new TransactionOutput(address, amount, hash);
            }
            public void Write(CborWriter writer, TransactionOutput value)
            {
                if (value.InlineDatum != null || value.ScriptRef != null)
                {
                    var datum = value.DatumHash.HasValue || value.InlineDatum != null;
                    writer.WriteStartMap(2 + (datum ? 1 : 0) + (value.ScriptRef != null ? 1 : 0));
                    writer.WriteUInt64(0);
                    writer.WriteByteString(value.Address.ToArray());
                    writer.WriteUInt64(1);
                    ValueCodec.Instance.Write(writer, value.Amount);
                    if (datum)
                    {
                        writer.WriteUInt64(2);
                        writer.WriteStartArray(2);
                        if (value.DatumHash.HasValue)
                        {
                            writer.WriteUInt64(0);
                            writer.WriteByteString(value.DatumHash.Value.ToArray());
                        }
                        else
                        {
                            writer.WriteUInt64(1);
                            WriteEmbedded(writer, new Bytes(value.InlineDatum!.ToBytes()));
                        }
                        writer.WriteEndArray();
                    }
                    if (value.ScriptRef != null)
                    {
                        writer.WriteUInt64(3);
                        ScriptRefCodec.Instance.Write(writer, value.ScriptRef);
                    }
                    writer.WriteEndMap();
                    return;
                }
                writer.WriteStartArray(value.DatumHash.HasValue ? 3 : 2);
                writer.WriteByteString(value.Address.ToArray());
                ValueCodec.Instance.Write(writer, value.Amount);
                if (value.DatumHash.HasValue) writer.WriteByteString(value.DatumHash.Value.ToArray());
                writer.WriteEndArray();
            }

            private static Bytes ReadEmbedded(CborReader reader)
            {
                if (reader.ReadTag() != CborTag.EncodedCborDataItem) throw new FormatException("Expected embedded CBOR tag 24.");
                return new Bytes(reader.ReadByteString());
            }

            private static PlutusData ReadEmbeddedDatum(CborReader reader) =>
                CborEncoding.FromBytes(ReadEmbedded(reader).ToArray(), PlutusDataCodec.Instance).Value;

            private static void WriteEmbedded(CborWriter writer, Bytes payload)
            {
                writer.WriteTag(CborTag.EncodedCborDataItem);
                writer.WriteByteString(payload.ToArray());
            }
        }

        internal sealed class UpdateCodec : ICborCodec<HistoricalUpdate>
        {
            internal static UpdateCodec Instance { get; } = new UpdateCodec();
            public HistoricalUpdate Read(CborReader reader)
            {
                reader.ReadStartArray();
                reader.ReadStartMap();
                var proposals = new Dictionary<Bytes, KeepRaw<HistoricalProtocolParameterUpdate>>();
                while (reader.PeekState() != CborReaderState.EndMap)
                {
                    var genesis = ReadBytes(reader, 28);
                    if (proposals.ContainsKey(genesis)) throw new FormatException("Duplicate genesis key.");
                    proposals.Add(genesis, CborEncoding.Read(reader, ParameterCodec.Instance));
                }
                reader.ReadEndMap();
                var epoch = checked((uint)reader.ReadUInt64());
                reader.ReadEndArray();
                return new HistoricalUpdate(proposals, epoch);
            }
            public void Write(CborWriter writer, HistoricalUpdate value)
            {
                writer.WriteStartArray(2);
                writer.WriteStartMap(value.Proposals.Count);
                foreach (var proposal in value.Proposals)
                {
                    writer.WriteByteString(proposal.Key.ToArray());
                    proposal.Value.Write(writer);
                }
                writer.WriteEndMap();
                writer.WriteUInt64(value.Epoch);
                writer.WriteEndArray();
            }
        }

        internal sealed class ParameterCodec : ICborCodec<HistoricalProtocolParameterUpdate>
        {
            internal static ParameterCodec Instance { get; } = new ParameterCodec();
            public HistoricalProtocolParameterUpdate Read(CborReader reader)
            {
                reader.ReadStartMap();
                var value = new HistoricalProtocolParameterUpdate();
                var seen = new HashSet<ulong>();
                while (reader.PeekState() != CborReaderState.EndMap)
                {
                    var key = reader.ReadUInt64();
                    if (!seen.Add(key)) throw new FormatException("Duplicate historical parameter.");
                    value = key switch
                    {
                        12 => value with { Decentralization = GovernanceCbor.ReadUnitInterval(reader) },
                        13 => value with { ExtraEntropy = ReadNonce(reader) },
                        14 => value with { ProtocolVersion = ReadVersion(reader) },
                        15 => value with { MinUtxoValue = reader.ReadUInt64() },
                        <= 24 => value with { Shared = ProtocolParamUpdateCodec.ReadField(reader, value.Shared, key) },
                        _ => throw new FormatException("Unknown historical parameter: " + key)
                    };
                }
                reader.ReadEndMap();
                CheckCombination(value);
                return value;
            }

            private static void CheckCombination(HistoricalProtocolParameterUpdate value)
            {
                if (value.MinUtxoValue.HasValue && value.HasExecutionFields)
                    throw new FormatException("No era combines minimum UTxO value with keys 17-24.");
            }

            private static Nonce ReadNonce(CborReader reader)
            {
                reader.ReadStartArray();
                var nonce = reader.ReadUInt64() switch
                {
                    0 => new Nonce(),
                    1 => new Nonce(ReadBytes(reader, 32)),
                    _ => throw new FormatException("Unknown nonce tag.")
                };
                reader.ReadEndArray();
                return nonce;
            }

            private static ProtocolVersion ReadVersion(CborReader reader)
            {
                reader.ReadStartArray();
                var version = new ProtocolVersion(checked((uint)reader.ReadUInt64()), checked((uint)reader.ReadUInt64()));
                reader.ReadEndArray();
                return version;
            }

            public void Write(CborWriter writer, HistoricalProtocolParameterUpdate value)
            {
                CheckCombination(value);
                var fields = ProtocolParamUpdateCodec.Fields(writer, value.Shared).Where(x => x.Present).ToList();
                if (value.Decentralization != null) fields.Add((true, 12, () => GovernanceCbor.Write(writer, value.Decentralization)));
                if (value.ExtraEntropy != null) fields.Add((true, 13, () =>
                {
                    var hash = value.ExtraEntropy.Hash;
                    writer.WriteStartArray(hash.HasValue ? 2 : 1);
                    writer.WriteUInt64(hash.HasValue ? 1UL : 0UL);
                    if (hash.HasValue) writer.WriteByteString(hash.Value.ToArray());
                    writer.WriteEndArray();
                }));
                if (value.ProtocolVersion != null) fields.Add((true, 14, () =>
                {
                    writer.WriteStartArray(2);
                    writer.WriteUInt64(value.ProtocolVersion.Major);
                    writer.WriteUInt64(value.ProtocolVersion.Minor);
                    writer.WriteEndArray();
                }));
                if (value.MinUtxoValue.HasValue) fields.Add((true, 15, () => writer.WriteUInt64(value.MinUtxoValue.Value)));
                writer.WriteStartMap(fields.Count);
                foreach (var field in fields.OrderBy(x => x.Key))
                {
                    writer.WriteUInt64(field.Key);
                    field.Write();
                }
                writer.WriteEndMap();
            }
        }
    }
}
