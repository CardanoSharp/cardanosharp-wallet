using CardanoSharp.Wallet.Models.Transactions.TransactionWitness;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.NativeScripts;
using System.Collections.Generic;

namespace CardanoSharp.Wallet.TransactionBuilding
{
    [System.Obsolete("Use Models.Ledger.ScriptAny.")]
    public interface IScriptAnyBuilder: IABuilder<ScriptAny>
    {
        IScriptAnyBuilder SetScript(INativeScriptBuilder nativeScriptBuilder);
        IScriptAnyBuilder WithNativeScripts(List<NativeScript> nativeScripts);
    }

    [System.Obsolete("Use Models.Ledger.ScriptAny.")]
    public class ScriptAnyBuilder: ABuilder<ScriptAny>, IScriptAnyBuilder
    {
        public ScriptAnyBuilder()
        {
            _model = new ScriptAny();
        }

        private ScriptAnyBuilder(ScriptAny model)
        {
            _model = model;
        }

        public static IScriptAnyBuilder GetBuilder(ScriptAny model)
        {
            if (model == null)
            {
                return new ScriptAnyBuilder();
            }
            return new ScriptAnyBuilder(model);
        }

        public static IScriptAnyBuilder Create
        {
            get => new ScriptAnyBuilder();
        }

        public IScriptAnyBuilder SetScript(INativeScriptBuilder nativeScriptBuilder)
        {
            _model.NativeScripts.Add(nativeScriptBuilder.Build());
            return this;
        }

        public IScriptAnyBuilder WithNativeScripts(List<NativeScript> nativeScripts)
        {
            _model.NativeScripts = nativeScripts;
            return this;
        }
    }
}
