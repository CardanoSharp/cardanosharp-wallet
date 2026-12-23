using System;
using System.Linq;
using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.Models;
using CardanoSharp.Wallet.Models.Transactions;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;

namespace CardanoSharp.Wallet.TransactionBuilding
{
    [System.Obsolete("Use Models.Ledger.Redeemer.")]
    public interface IRedeemerBuilder
    {
        IRedeemerBuilder SetTag(RedeemerTag redeemerTag);
        IRedeemerBuilder SetIndex(uint index);
        IRedeemerBuilder SetIndex(Transaction transaction, TransactionInput scriptTransactionInput);
        IRedeemerBuilder SetIndex(Transaction transaction, Utxo utxo);
        IRedeemerBuilder SetPlutusData(IPlutusData plutusData);
        IRedeemerBuilder SetExUnits(ExUnits exUnits);
    }

    [System.Obsolete("Use Models.Ledger.Redeemer.")]
    public class RedeemerBuilder : ABuilder<Redeemer>, IRedeemerBuilder
    {
        private RedeemerBuilder()
        {
            _model = new Redeemer();
        }

        private RedeemerBuilder(Redeemer model)
        {
            _model = model;
        }

        public static RedeemerBuilder Create
        {
            get => new RedeemerBuilder();
        }

        public IRedeemerBuilder SetTag(RedeemerTag redeemerTag)
        {
            _model.Tag = redeemerTag;
            return this;
        }

        public IRedeemerBuilder SetIndex(uint index)
        {
            _model.Index = index;
            return this;
        }


        public IRedeemerBuilder SetIndex(Transaction transaction, TransactionInput scriptTransactionInput)
        {
            var inputs = transaction.TransactionBody.TransactionInputs
                .Select(x => new Models.Ledger.TransactionInput(new Models.Ledger.Bytes(x.TransactionId), x.TransactionIndex))
                .Distinct().OrderBy(x => x.TransactionId.ToString(), StringComparer.Ordinal).ThenBy(x => x.Index).ToList();
            var target = new Models.Ledger.TransactionInput(
                new Models.Ledger.Bytes(scriptTransactionInput.TransactionId), scriptTransactionInput.TransactionIndex);
            var index = inputs.IndexOf(target);
            if (index < 0) throw new ArgumentException("The spending input is missing.", nameof(scriptTransactionInput));
            return SetIndex((uint)index);
        }

        public IRedeemerBuilder SetIndex(Transaction transaction, Utxo utxo) =>
            SetIndex(transaction, new TransactionInput
            {
                TransactionId = Encoding.StrictEncoding.ParseHex(utxo.TxHash!, "Transaction ID"),
                TransactionIndex = utxo.TxIndex
            });

        public IRedeemerBuilder SetPlutusData(IPlutusData plutusData)
        {
            _model.PlutusData = plutusData;
            return this;
        }

        public IRedeemerBuilder SetExUnits(ExUnits exUnits)
        {
            _model.ExUnits = exUnits;
            return this;
        }
    }
}
