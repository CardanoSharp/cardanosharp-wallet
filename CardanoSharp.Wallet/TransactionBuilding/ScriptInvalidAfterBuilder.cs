using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.NativeScripts;

namespace CardanoSharp.Wallet.TransactionBuilding
{
    [System.Obsolete("Use Models.Ledger.TimelockExpiry.")]
    public interface IScriptInvalidAfterBuilder: IABuilder<ScriptInvalidAfter>
    {
        IScriptInvalidAfterBuilder WithAfter(uint after);
    }

    [System.Obsolete("Use Models.Ledger.TimelockExpiry.")]
    public class ScriptInvalidAfterBuilder: ABuilder<ScriptInvalidAfter>, IScriptInvalidAfterBuilder
    {
        public ScriptInvalidAfterBuilder()
        {
            _model = new ScriptInvalidAfter();
        }

        private ScriptInvalidAfterBuilder(ScriptInvalidAfter model)
        {
            _model = model;
        }

        public static IScriptInvalidAfterBuilder GetBuilder(ScriptInvalidAfter model)
        {
            if (model == null)
            {
                return new ScriptInvalidAfterBuilder();
            }
            return new ScriptInvalidAfterBuilder(model);
        }

        public IScriptInvalidAfterBuilder WithAfter(uint after)
        {
            _model.After = after;
            return this;
        }
    }
}
