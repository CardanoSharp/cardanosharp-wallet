using System;
using CardanoSharp.Wallet.TransactionBuilding;
using Ledger = CardanoSharp.Wallet.Models.Ledger;

namespace CardanoSharp.Wallet.CIPs.CIP2
{
    public static class CoinSelectionUtility
    {
        [Obsolete("Use SetCoinSelectionStrategy(LargestFirstMultiAsset) and Complete(ctx).")]
        public static Ledger.Transaction UseLargestFirst(this ITransactionBodyBuilder body,
            Ledger.CompletionContext context, byte[] changeAddress) =>
            TransactionBuilder.Create.SetBody(body).SetChangeAddress(changeAddress)
                .SetCoinSelectionStrategy(Ledger.CoinSelectionStrategyCIP2.LargestFirstMultiAsset).Complete(context);

        [Obsolete("Use SetCoinSelectionStrategy(RandomImproveMultiAsset) and Complete(ctx).")]
        public static Ledger.Transaction UseRandomImprove(this ITransactionBodyBuilder body,
            Ledger.CompletionContext context, byte[] changeAddress) =>
            TransactionBuilder.Create.SetBody(body).SetChangeAddress(changeAddress)
                .SetCoinSelectionStrategy(Ledger.CoinSelectionStrategyCIP2.RandomImproveMultiAsset).Complete(context);
    }
}
