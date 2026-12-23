using System;
using CardanoSharp.Wallet.Cbor;
using Ledger = CardanoSharp.Wallet.Models.Ledger;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Common;
using CardanoSharp.Wallet.Extensions.Models.Transactions.TransactionWitnesses;
using CardanoSharp.Wallet.Models.Transactions;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;
using PeterO.Cbor2;

namespace CardanoSharp.Wallet.Extensions.Models.Transactions
{
    public static class TransactionExtensions
    {
        public static CBORObject GetCBOR(this Transaction transaction)
        {
            //create Transaction CBOR Object
            var cborTransaction = CBORObject.NewArray();

            //if we have a transaction body, lets build Body CBOR and add to Transaction Array
            if (transaction.TransactionBody != null)
            {
                cborTransaction.Add(transaction.TransactionBody.GetCBOR(transaction.AuxiliaryData));
            }

            //if we have a transaction witness set, lets build Witness Set CBOR and add to Transaction Array
            if (transaction.TransactionWitnessSet != null)
            {
                cborTransaction.Add(
                    transaction.TransactionWitnessSet.GetCBOR(
                        transaction.TransactionBody,
                        transaction.AuxiliaryData
                    )
                );
            }
            else
            {
                cborTransaction.Add(CBORObject.NewMap());
            }

            //add isValid
            cborTransaction.Add(transaction.IsValid.GetCBOR());

            //add metadata
            cborTransaction.Add(
                transaction.AuxiliaryData != null ? transaction.AuxiliaryData.GetCBOR() : null
            );

            //return serialized cbor
            return cborTransaction;
        }

        public static Transaction GetTransaction(this CBORObject transactionCbor)
        {
            //validation
            if (transactionCbor == null)
            {
                throw new ArgumentNullException(nameof(transactionCbor));
            }
            if (transactionCbor.Type != CBORType.Array)
            {
                throw new ArgumentException("transactionCbor is not expected type CBORType.Array");
            }
            if (transactionCbor.Count < 2)
            {
                throw new ArgumentException(
                    "transactionCbor does not contain at least 2 elements (body & witness set)"
                );
            }

            //get data
            var transactionBodyCbor = transactionCbor[0];
            var transactionWitnessSetCbor = transactionCbor[1];
            var isValidCbor = transactionCbor.Count > 2 ? transactionCbor[2] : null;
            var auxiliaryDataCbor = transactionCbor.Count > 3 ? transactionCbor[3] : null;

            //populate
            var transaction = new Transaction();
            transaction.TransactionBody = transactionBodyCbor.GetTransactionBody();
            if (transactionWitnessSetCbor != null && transactionWitnessSetCbor.Count > 0)
            {
                transaction.TransactionWitnessSet =
                    transactionWitnessSetCbor.GetTransactionWitnessSet();
            }
            if (isValidCbor != null && !isValidCbor.IsNull)
            {
                transaction.IsValid = isValidCbor.GetIsValid();
            }
            if (auxiliaryDataCbor != null && !auxiliaryDataCbor.IsNull)
            {
                transaction.AuxiliaryData = auxiliaryDataCbor.GetAuxiliaryData();
            }

            //return
            return transaction;
        }

        [Obsolete("Use Complete(ctx) on the unsigned builder.")]
        public static Ledger.Transaction CalculateAndSetFee(this TransactionBuilding.ITransactionBuilder builder,
            Ledger.CompletionContext context) => builder.Complete(context);

        [Obsolete("Use Transaction.MinimumFee with the fee parameters and resolved inputs.")]
        public static ulong CalculateFee(this Ledger.Transaction transaction, Ledger.CompletionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var resolved = context.Wallet == null ? context.Resolved : context.Resolved.Concat(context.Wallet);
            return Ledger.TransactionFees.MinimumFee(transaction, context.Parameters.Fees, resolved);
        }

        [Obsolete("Legacy mutable estimate only. Use Complete(ctx) or Transaction.MinimumFee.")]
        public static uint CalculateFee(
            this Transaction transaction,
            uint? a = null,
            uint? b = null,
            double? priceMem = null,
            double? priceStep = null
        )
        {
            uint baseFee = transaction.CalculateBaseFee(a, b);
            uint scriptFee = transaction.CalculateScriptFee(priceMem, priceStep);
            return baseFee + scriptFee;
        }

        [Obsolete("Legacy mutable estimate only. Use Complete(ctx) or Transaction.MinimumFee.")]
        public static uint CalculateBaseFee(
            this Transaction transaction,
            uint? a = null,
            uint? b = null
        )
        {
            if (!a.HasValue)
                a = FeeStructure.Coefficient;
            if (!b.HasValue)
                b = FeeStructure.Constant;
            // Required because zero value => smaller CBOR payload => fee lower than minimum
            transaction.TransactionBody.Fee = b.Value;
            return ((uint)transaction.Serialize().Length * a.Value) + b.Value;
        }

        [Obsolete("Legacy mutable estimate only. Use Complete(ctx) or Transaction.MinimumFee.")]
        public static uint CalculateScriptFee(
            this Transaction transaction,
            double? priceMem = null,
            double? priceStep = null
        )
        {
            if (!priceMem.HasValue)
                priceMem = FeeStructure.PriceMem;
            if (!priceStep.HasValue)
                priceStep = FeeStructure.PriceStep;

            List<ExUnits> exUnits = new List<ExUnits>();
            foreach (Redeemer redeemer in transaction.TransactionWitnessSet.Redeemers)
            {
                exUnits.Add(redeemer.ExUnits);
            }

            double scriptFee = 0;
            if (exUnits != null)
            {
                foreach (ExUnits exUnit in exUnits)
                {
                    scriptFee += exUnit.Mem * (double)priceMem;
                    scriptFee += exUnit.Steps * (double)priceStep;
                }
            }

            if (scriptFee <= 0)
                return 0;

            return (uint)Math.Ceiling(scriptFee);
        }

        [Obsolete("Use Complete(ctx) on an unsigned builder.")]
        public static Ledger.Transaction CalculateAndSetFee(this Transaction transaction,
            Ledger.CompletionContext context, byte[] changeAddress)
        {
            if (transaction == null) throw new ArgumentNullException(nameof(transaction));
            return TransactionBuilding.TransactionBuilder.GetBuilder(transaction).SetChangeAddress(changeAddress).Complete(context);
        }

        [Obsolete("Supply a CompletionContext and change address. Use the returned transaction.")]
        public static uint CalculateAndSetFee(
            this Transaction transaction,
            uint? a = null,
            uint? b = null,
            int numberOfVKeyWitnessesToMock = 0,
            double? priceMem = null,
            double? priceStep = null
        ) => throw new InvalidOperationException("Fee and change require a CompletionContext and change address.");

        // This function sets ExUnits from the Ogmios / Blockfrost evaluation functions
        public static void SetExUnits(
            this Transaction transaction,
            Dictionary<string, ExUnits>? exUnits
        )
        {
            if (transaction.TransactionWitnessSet.Redeemers == null)
                return;

            
            foreach (Redeemer redeemer in transaction.TransactionWitnessSet.Redeemers)
            {
                string tag = redeemer.Tag.ToString().ToLower();
                uint index = redeemer.Index;
                string combined = $"{tag}:{index.ToString()}";

                if (exUnits != null && exUnits.TryGetValue(combined, out ExUnits exUnit))
                {
                    redeemer.ExUnits.Mem = (ulong)Math.Ceiling(exUnit.Mem * 1.1); // Increase Mem by 10% buffer as per Ogmios suggestion. https://ogmios.dev/mini-protocols/local-tx-submission/
                    redeemer.ExUnits.Steps = (ulong)Math.Ceiling(exUnit.Steps * 1.1); // Increase Steps by 10% buffer as per Ogmios suggestion. https://ogmios.dev/mini-protocols/local-tx-submission/
                }
                else
                {
                    ulong redeemerCount = (ulong)transaction.TransactionWitnessSet.Redeemers.Count;
                    redeemer.ExUnits.Mem = FeeStructure.MaxTxExMem / redeemerCount;
                    redeemer.ExUnits.Steps = FeeStructure.MaxTxExSteps / redeemerCount;
                }
            }
        }

        public static byte[] Serialize(this Transaction transaction)
        {
            return transaction.GetCBOR().EncodeToBytes();
        }

        [Obsolete("Use Models.Ledger.Transaction.FromBytes(bytes). Keep the wrapper for original bytes.")]
        public static KeepRaw<Ledger.Transaction> DeserializeTransaction(this byte[] bytes) =>
            Ledger.Transaction.FromBytes(bytes);

        [Obsolete("Use ToBytes() on the imported envelope.")]
        public static byte[] Serialize(this KeepRaw<Ledger.Transaction> transaction) => transaction.ToBytes();

        [Obsolete("Use Transaction.ToBytes().")]
        public static byte[] Serialize(this Ledger.Transaction transaction) => transaction.ToBytes();
    }
}
