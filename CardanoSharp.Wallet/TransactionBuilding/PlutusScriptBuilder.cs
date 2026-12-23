using CardanoSharp.Wallet.Encoding;
using CardanoSharp.Wallet.Models.Ledger;
using CardanoSharp.Wallet.Models.Transactions.TransactionWitness.PlutusScripts;

namespace CardanoSharp.Wallet.TransactionBuilding
{
    [System.Obsolete("Use Models.Ledger.PlutusScript with Language.PlutusV1.")]
    public interface IPlutusV1ScriptBuilder : IABuilder<PlutusV1Script>
    {
        IPlutusV1ScriptBuilder SetScript(byte[] script);
        IPlutusV1ScriptBuilder SetScript(string scriptCBOR);
    }

    [System.Obsolete("Use Models.Ledger.PlutusScript with Language.PlutusV1.")]
    public class PlutusV1ScriptBuilder : ABuilder<PlutusV1Script>, IPlutusV1ScriptBuilder
    {
        private PlutusV1ScriptBuilder()
        {
            _model = new PlutusV1Script();
        }

        private PlutusV1ScriptBuilder(PlutusV1Script model)
        {
            _model = model;
        }

        public static PlutusV1ScriptBuilder Create
        {
            get => new PlutusV1ScriptBuilder();
        }

        public IPlutusV1ScriptBuilder SetScript(byte[] script) 
        {
            _model.script = PlutusScript.FromRawBytes(Language.PlutusV1, script).Bytes.ToArray();
            return this;
        }

        public IPlutusV1ScriptBuilder SetScript(string scriptCBOR)
        {
            _model.script = PlutusScript.FromCborBytes(Language.PlutusV1,
                StrictEncoding.ParseHex(scriptCBOR, "Plutus script")).Bytes.ToArray();
            return this;
        }
    }

    [System.Obsolete("Use Models.Ledger.PlutusScript with Language.PlutusV2.")]
    public interface IPlutusV2ScriptBuilder : IABuilder<PlutusV2Script>
    {
        IPlutusV2ScriptBuilder SetScript(byte[] script);
        IPlutusV2ScriptBuilder SetScript(string scriptCBOR);
    }

    [System.Obsolete("Use Models.Ledger.PlutusScript with Language.PlutusV2.")]
    public class PlutusV2ScriptBuilder : ABuilder<PlutusV2Script>, IPlutusV2ScriptBuilder
    {
         private PlutusV2ScriptBuilder()
        {
            _model = new PlutusV2Script();
        }

        private PlutusV2ScriptBuilder(PlutusV2Script model)
        {
            _model = model;
        }

        public static PlutusV2ScriptBuilder Create
        {
            get => new PlutusV2ScriptBuilder();
        }

        public IPlutusV2ScriptBuilder SetScript(byte[] script) 
        {
            _model.script = PlutusScript.FromRawBytes(Language.PlutusV2, script).Bytes.ToArray();
            return this;
        }

        public IPlutusV2ScriptBuilder SetScript(string scriptCBOR)
        {
            _model.script = PlutusScript.FromCborBytes(Language.PlutusV2,
                StrictEncoding.ParseHex(scriptCBOR, "Plutus script")).Bytes.ToArray();
            return this;
        }
    }
}
