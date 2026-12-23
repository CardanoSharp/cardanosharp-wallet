using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Extensions.Models;
using CardanoSharp.Wallet.Encoding;
using CardanoSharp.Wallet.Models.Ledger;
using Old = CardanoSharp.Wallet.Models.Transactions;
using Scripts = CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;
using Newtonsoft.Json;

namespace CardanoSharp.Wallet.TransactionBuilding
{
    internal static class TransactionAssembly
    {
        public static Transaction Assemble(Old.Transaction source)
        {
            var b = source.TransactionBody ?? throw new InvalidOperationException("Supply a transaction body.");
            if (b.Update != null) throw new NotSupportedException("Import historical updates from original CBOR.");
            var aux = source.AuxiliaryData == null ? null : Metadata(source.AuxiliaryData).ToRaw();
            Bytes? hash = b.MetadataHash == null ? null : new Bytes(StrictEncoding.ParseHex(b.MetadataHash, "Metadata hash"));
            if (aux != null && hash.HasValue && hash.Value != aux.GetHash())
                throw new ArgumentException("The supplied metadata hash conflicts with auxiliary data.");

            var body = new TransactionBody(b.TransactionInputs.Select(Input), b.TransactionOutputs.Select(Output), b.Fee, b.Ttl)
            {
                AuxiliaryDataHash = hash ?? aux?.GetHash(),
                Certificates = b.Certificate == null ? null : Certificates(b.Certificate).Select(x => x.ToKeepRaw()).ToArray(),
                Withdrawals = b.Withdrawls?.ToDictionary(x => new Bytes(x.Key), x => (ulong)x.Value),
                ValidityIntervalStart = b.TransactionStartInterval,
                Mint = b.Mint?.Count > 0 ? new Mint(b.Mint.ToDictionary(x => new Bytes(x.Key),
                    x => new MintAssets(x.Value.Token.ToDictionary(a => new Bytes(a.Key), a => a.Value)))) : null,
                ScriptDataHash = b.ScriptDataHash == null ? null : new Bytes(b.ScriptDataHash),
                Collateral = b.Collateral?.Select(Input).ToArray(),
                RequiredSigners = b.RequiredSigners?.Select(x => new Bytes(x)).ToArray(),
                NetworkId = checked((byte?)b.NetworkId),
                CollateralReturn = b.CollateralReturn == null ? null : Output(b.CollateralReturn),
                TotalCollateral = b.TotalCollateral,
                ReferenceInputs = b.ReferenceInputs?.Select(Input).ToArray()
            };
            var witnesses = source.TransactionWitnessSet;
            var scripts = witnesses == null ? new TransactionWitnessSet() : Witnesses(witnesses);
            var tx = new Transaction(body.ToRaw(), scripts.ToRaw(), source.IsValid, aux);
            if (witnesses?.VKeyWitnesses == null) return tx;
            foreach (var w in witnesses.VKeyWitnesses)
            {
                if (w.IsMock) throw new InvalidOperationException("Clear mock witnesses before assembly.");
                if (w.SKey != null)
                {
                    if (!w.SKey.GetPublicKey(false).Key.SequenceEqual(w.VKey.Key))
                        throw new ArgumentException("The signing key does not match the supplied verification key.");
                    tx = tx.Sign(w.SKey);
                }
                else
                {
                    var witness = new VKeyWitness(new Bytes(w.VKey.Key), new Bytes(w.Signature));
                    if (!w.VKey.Verify(tx.Id.ToArray(), w.Signature))
                        throw new ArgumentException("Signature does not match the assembled body. Sign the original bytes or sign again.");
                    tx = tx.AddWitness(witness);
                }
            }
            return tx;
        }

        public static AuxiliaryData Metadata(Old.AuxiliaryData data)
        {
            if (data.List?.Count > 0) throw new NotSupportedException("Use typed auxiliary scripts.");
            return new AuxiliaryData
            {
                Metadata = data.Metadata.ToDictionary(x => checked((ulong)x.Key),
                    x => x.Value as Metadatum ?? Metadatum.FromJson(JsonConvert.SerializeObject(x.Value), MetadataJsonSchema.BasicConversions))
            };
        }

        private static KeepRaw<TransactionInput> Input(Old.TransactionInput x) =>
            new TransactionInput(new Bytes(x.TransactionId), x.TransactionIndex).ToRaw();

        private static KeepRaw<TransactionOutput> Output(Old.TransactionOutput x)
        {
            var tokens = x.Value.MultiAsset;
            var assets = tokens?.Count > 0 ? new MultiAsset(tokens.ToDictionary(p => new Bytes(p.Key),
                p => new Assets(p.Value.Token.ToDictionary(a => new Bytes(a.Key), a => checked((ulong)a.Value))))) : null;
            var datum = x.DatumOption;
            if (datum != null && datum.Hash == null && datum.Data == null)
                throw new ArgumentException("Supply a datum hash or inline data.");
            return new TransactionOutput(new Bytes(x.Address), new Value(x.Value.Coin, assets),
                datum?.Hash == null ? null : new Bytes(datum.Hash),
                datum?.Data == null ? null : Data(datum.Data),
                x.ScriptReference == null ? null : Reference(x.ScriptReference)).ToRaw();
        }

        private static IEnumerable<Certificate> Certificates(Old.Certificate cert)
        {
            if (cert.GenesisKeyDelegation != null || cert.MoveInstantaneousRewardsCert != null ||
                cert.PoolRegistration != null || cert.PoolRetirement != null)
                throw new NotSupportedException("Use typed ledger certificates or import the historical body.");
            if (cert.StakeRegistration != null)
                yield return new Certificate.StakeRegistration(new Credential.KeyHash(new Bytes(cert.StakeRegistration)));
            if (cert.StakeDeregistration != null)
                yield return new Certificate.StakeDeregistration(new Credential.KeyHash(new Bytes(cert.StakeDeregistration)));
            if (cert.StakeDelegation is Old.StakeDelegation d)
                yield return new Certificate.StakeDelegation(new Credential.KeyHash(new Bytes(d.StakeCredential)), new Bytes(d.PoolHash));
        }

        private static ScriptRef Reference(Scripts.ScriptReference x)
        {
            if (new object?[] { x.NativeScript, x.PlutusV1Script, x.PlutusV2Script }.Count(s => s != null) != 1)
                throw new ArgumentException("Specify exactly one reference script and language.");
            if (x.NativeScript != null) return new ScriptRef(Native(x.NativeScript));
            return new ScriptRef(x.PlutusV1Script != null
                ? PlutusScript.FromRawBytes(Language.PlutusV1, x.PlutusV1Script.script)
                : PlutusScript.FromRawBytes(Language.PlutusV2, x.PlutusV2Script!.script));
        }

        internal static NativeScript Native(Old.TransactionWitness.NativeScript x)
        {
            if (new object[] { x.ScriptPubKey, x.ScriptAll, x.ScriptAny, x.ScriptNofK, x.InvalidBefore, x.InvalidAfter }
                .Count(s => s != null) != 1) throw new ArgumentException("Specify exactly one native script kind.");
            if (x.ScriptPubKey != null) return new ScriptPubkey(new Bytes(x.ScriptPubKey.KeyHash));
            if (x.ScriptAll != null) return new ScriptAll(x.ScriptAll.NativeScripts.Select(Native));
            if (x.ScriptAny != null) return new ScriptAny(x.ScriptAny.NativeScripts.Select(Native));
            if (x.ScriptNofK != null) return new ScriptNOfK(x.ScriptNofK.N, x.ScriptNofK.NativeScripts.Select(Native));
            if (x.InvalidBefore != null) return new TimelockStart(x.InvalidBefore.Before);
            return new TimelockExpiry(x.InvalidAfter.After);
        }

        internal static PlutusData Data(Scripts.IPlutusData x) => x switch
        {
            Scripts.PlutusDataInt i => PlutusData.Integer(i.Value),
            Scripts.PlutusDataUInt i => PlutusData.Integer(i.Value),
            Scripts.PlutusDataNInt i => PlutusData.Integer(i.Value),
            Scripts.PlutusDataBytes b => PlutusData.Bytes(b.Value),
            Scripts.PlutusDataArray a => PlutusData.List(a.Value.Select(Data).ToArray()),
            Scripts.PlutusDataConstr c => PlutusData.Constr(checked((ulong)c.Alternative), c.Value.Value.Select(Data).ToArray()),
            Scripts.PlutusDataMap m => PlutusData.Map(m.Value.Select(p =>
                new KeyValuePair<PlutusData, PlutusData>(Data(p.Key), Data(p.Value))).ToArray()),
            _ => throw new NotSupportedException("Use explicit ledger PlutusData constructors.")
        };

        private static TransactionWitnessSet Witnesses(Old.TransactionWitness.TransactionWitnessSet w)
        {
            if (w.BootStrapWitnesses?.Count > 0)
                throw new NotSupportedException("Use SignBootstrap with a Byron address and extended key.");
            var scripts = new List<PlutusScript>();
            if (w.PlutusV1Scripts != null)
                scripts.AddRange(w.PlutusV1Scripts.Select(x => PlutusScript.FromRawBytes(Language.PlutusV1, x.script)));
            if (w.PlutusV2Scripts != null)
                scripts.AddRange(w.PlutusV2Scripts.Select(x => PlutusScript.FromRawBytes(Language.PlutusV2, x.script)));
            return new TransactionWitnessSet
            {
                NativeScripts = w.NativeScripts?.Count > 0 ? w.NativeScripts.Select(Native).ToArray() : null,
                PlutusScripts = scripts.Count > 0 ? scripts : null,
                PlutusData = w.PlutusDatas?.Count > 0 ? w.PlutusDatas.Select(Data).ToArray() : null,
                Redeemers = w.Redeemers?.Count > 0 ? new Redeemers(w.Redeemers.Select(r =>
                    new KeyValuePair<RedeemerKey, Redeemer>(new RedeemerKey((RedeemerTag)r.Tag, r.Index),
                        new Redeemer(Data(r.PlutusData), new ExUnits(r.ExUnits.Mem, r.ExUnits.Steps))))) : null
            };
        }
    }
}
