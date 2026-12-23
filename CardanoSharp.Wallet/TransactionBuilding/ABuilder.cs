namespace CardanoSharp.Wallet.TransactionBuilding
{
    [System.Obsolete("Use ledger types.")]
    public interface IABuilder<T>
    {
        T Build();
    }

    [System.Obsolete("Use ledger types.")]
    public abstract class ABuilder<T>: IABuilder<T>
    {
        protected T _model;

        public T Build()
        {
            return _model;
        }
    }
}
