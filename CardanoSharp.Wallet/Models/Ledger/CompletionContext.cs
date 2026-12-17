using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public interface IEvaluator
    {
        Task<IReadOnlyDictionary<RedeemerKey, ExUnits>> EvaluateAsync(Transaction draft,
            IReadOnlyList<Utxo> resolved, CancellationToken cancellationToken);
    }

    public sealed class CompletionContext
    {
        public ProtocolParameters Parameters { get; }
        public IReadOnlyList<Utxo> Resolved { get; }
        public IReadOnlyList<Utxo>? Wallet { get; }
        public IEvaluator? Evaluator { get; }
        public IReadOnlyDictionary<Credential, ulong>? StakeDeposits { get; }
        public IReadOnlyDictionary<Credential, ulong>? DRepDeposits { get; }
        public IReadOnlyList<Bytes>? RegisteredPools { get; }

        public CompletionContext(ProtocolParameters parameters, IEnumerable<Utxo> resolved,
            IEnumerable<Utxo>? wallet = null, IEvaluator? evaluator = null,
            IReadOnlyDictionary<Credential, ulong>? stakeDeposits = null,
            IReadOnlyDictionary<Credential, ulong>? dRepDeposits = null, IEnumerable<Bytes>? registeredPools = null)
        {
            Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
            Resolved = Snapshot(resolved);
            Wallet = wallet == null ? null : Snapshot(wallet);
            if (Wallet != null) TransactionFees.Index(Resolved.Concat(Wallet));
            Evaluator = evaluator;
            StakeDeposits = Copy(stakeDeposits);
            DRepDeposits = Copy(dRepDeposits);
            RegisteredPools = registeredPools?.Distinct().ToList().AsReadOnly();
            if (RegisteredPools?.Any(pool => pool.Length != 28) == true)
                throw new ArgumentException("Pool IDs must contain 28 bytes.", nameof(registeredPools));
        }

        private static IReadOnlyList<Utxo> Snapshot(IEnumerable<Utxo> source) =>
            TransactionFees.Index(source).Select(x => new Utxo(x.Key, x.Value)).ToList().AsReadOnly();

        private static IReadOnlyDictionary<Credential, ulong>? Copy(IReadOnlyDictionary<Credential, ulong>? source) =>
            source == null ? null : new ReadOnlyDictionary<Credential, ulong>(source.ToDictionary(x => x.Key, x => x.Value));
    }
}
