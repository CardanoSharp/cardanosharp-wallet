using System;
using System.Linq;
using Ledger = CardanoSharp.Wallet.Models.Ledger;
using CardanoSharp.Wallet.Models.Transactions;

namespace CardanoSharp.Wallet.TransactionBuilding
{
    [System.Obsolete("Use Models.Ledger.TransactionBuilder.Complete(ctx) or assemble a Transaction.")]
    public interface ITransactionBuilder
    {
        [Obsolete("Build assembles supplied fields only. Use Complete(ctx) for balancing.")]
        Ledger.Transaction Build();
        ITransactionBuilder SetCoinSelectionStrategy(Ledger.CoinSelectionStrategyCIP2 strategy);
        ITransactionBuilder SetChangeAddress(byte[] address);
        [Obsolete("Use Models.Ledger.TransactionBuilder.Complete(ctx).")]
        Ledger.Transaction Complete(Ledger.CompletionContext context);
        ITransactionBuilder SetBody(ITransactionBodyBuilder bodyBuilder);
        ITransactionBuilder SetWitnesses(ITransactionWitnessSetBuilder witnessBuilder);
        ITransactionBuilder SetAuxData(IAuxiliaryDataBuilder auxDataBuilder);
    }

    [System.Obsolete("Use Models.Ledger.TransactionBuilder.Complete(ctx) or assemble a Transaction.")]
    public partial class TransactionBuilder : ITransactionBuilder
    {
        private readonly Transaction _model;
        private Ledger.Bytes change;
        private Ledger.CoinSelectionStrategyCIP2? strategy;

        [Obsolete("Build assembles supplied fields only. Use Complete(ctx) for balancing.")]
        public Ledger.Transaction Build() => TransactionAssembly.Assemble(_model);

        public ITransactionBuilder SetCoinSelectionStrategy(Ledger.CoinSelectionStrategyCIP2 strategy)
        {
            this.strategy = strategy;
            return this;
        }

        public ITransactionBuilder SetChangeAddress(byte[] address)
        {
            change = new Ledger.Bytes(address);
            return this;
        }

        [Obsolete("Use Models.Ledger.TransactionBuilder.Complete(ctx).")]
        public Ledger.Transaction Complete(Ledger.CompletionContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var source = _model.TransactionBody ?? throw new InvalidOperationException("Supply a transaction body.");
            if (_model.TransactionWitnessSet?.VKeyWitnesses?.Count > 0)
                throw new InvalidOperationException("Sign after completion.");
            if (!_model.IsValid || _model.AuxiliaryData != null || source.MetadataHash != null ||
                source.Mint?.Count > 0 || source.Update != null || source.Withdrawls?.Count > 0 ||
                source.TotalCollateral != null || source.CollateralReturn != null || source.ScriptDataHash != null)
                throw new NotSupportedException("Completion cannot preserve these fields. Use Build() for explicit assembly.");

            if (source.TransactionOutputs.Any(x => x.OutputPurpose == Enums.OutputPurpose.Change))
                throw new InvalidOperationException("Supply payment outputs only. Complete(ctx) creates change.");
            var tx = Build();
            var body = tx.Body.Value;
            var builder = new Ledger.TransactionBuilder().SetChangeAddress(change).SetScriptWitnesses(tx.WitnessSet.Value);
            if (strategy.HasValue) builder.SetCoinSelectionStrategy(strategy.Value);
            foreach (var input in body.Inputs) builder.AddInput(input.Value);
            foreach (var output in body.Outputs) builder.AddOutput(output);
            if (source.HasFee) builder.SetFee(body.Fee);
            if (body.Ttl is ulong ttl) builder.SetTtl(ttl);
            if (body.ValidityIntervalStart is ulong start) builder.SetValidityIntervalStart(start);
            if (body.NetworkId is byte network) builder.SetNetworkId(network);
            if (body.RequiredSigners != null)
                foreach (var signer in body.RequiredSigners) builder.AddRequiredSigner(signer);
            if (body.Collateral != null)
                foreach (var input in body.Collateral) builder.AddCollateral(input.Value);
            if (body.ReferenceInputs != null)
                foreach (var input in body.ReferenceInputs) builder.AddReferenceInput(input.Value);
            if (body.Certificates != null)
                foreach (var certificate in body.Certificates) builder.AddCertificate(certificate.Value);
            return builder.Complete(context);
        }

        private TransactionBuilder(Transaction model) => _model = model;

        public static ITransactionBuilder GetBuilder(Transaction? model) => new TransactionBuilder(model ?? new Transaction());

        public static ITransactionBuilder Create => new TransactionBuilder(new Transaction());

        public ITransactionBuilder SetAuxData(IAuxiliaryDataBuilder auxDataBuilder)
        {
            _model.AuxiliaryData = auxDataBuilder.Build();
            return this;
        }

        public ITransactionBuilder SetBody(ITransactionBodyBuilder bodyBuilder)
        {
            _model.TransactionBody = bodyBuilder.Build();
            return this;
        }

        public ITransactionBuilder SetWitnesses(ITransactionWitnessSetBuilder witnessBuilder)
        {
            _model.TransactionWitnessSet = witnessBuilder.Build();
            return this;
        }
    }
}
