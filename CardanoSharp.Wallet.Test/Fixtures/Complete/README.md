# Complete an explicit ADA payment offline

```csharp
using CardanoSharp.Wallet.Models.Ledger;

var ctx = new CompletionContext(parameters, new[] { new Utxo(input, previousOutput) });
var tx = new TransactionBuilder()
    .AddInput(input)
    .AddOutput(new TransactionOutput(recipientBytes, 2_000_000))
    .SetChangeAddress(changeBytes)
    .Complete(ctx);
var signed = tx.Sign(key);
```

Use the ledger namespace for this builder. The one-call C# wrapper combines CSL input, change and build steps. Supply every spending and collateral outref in Resolved. Only spending inputs fund the payment. Pass an imported output directly from body.Outputs[i] to AddOutput to retain its encoding and minimum coin. Completion checks each output and returns an unsigned transaction. The same builder can complete again.

SetFee fixes the fee. SetMinFee sets a lower bound. The last fee setter wins, following CSL TxBuilderFee. Automatic fees absorb change too small to fund an output. DoNotBurnExtraChange() rejects that remainder. An exact fee always rejects unreturnable excess. WithExtraSigners(n) reserves n additional full verification-key witnesses. AddRequiredSigner also writes body key 14. Network ID and both validity bounds require explicit calls.

## Reproduce

Run `node regenerate.cjs <absolute-path-to-@emurgo/cardano-serialization-lib-nodejs>` with 17.0.0. Run `dotnet test -c Release --filter FullyQualifiedName~CompletionTests` from the repository root. [execution.json](execution.json) records the WASM digest, inherited [fee reference pins](../Fees/execution.json), fixture digests and SHA-256 of three LF source blobs read with `git show <csl-pin>:<path>`. [Source notices](../Foundation/Notices/). The generator executes the JS bindings. The Rust tests supplied the cases by source inspection.

## CSL ports

The four fee cases from rust/src/tests/builders/tx_builder.rs use fake_tx_input(1), fake_base_address(2), 10,000,000 lovelace and change to fake_base_address(1). The generator follows tests/fakes.rs for testnet keys, limits 8000/4000, linear prices 44 and 155381, and 4310 per output byte. The C# tests reuse the derived Blockfrost example with larger size limits and a different reference price. These payments have zero reference bytes and fit both limits.

- tx_builder_exact_fee_test and tx_builder_exact_fee_error_test keep 1,000,000 and reject 1,064 respectively.
- tx_builder_min_fee_small_automatic_fee_test holds the 1,000,000 floor. tx_builder_min_fee_big_automatic_fee_test exceeds 100.
- test_required_signers_are_added_to_the_witness_estimate uses fake_key_hash(0) and the five original signer lists. Real signatures of the same size check counts 1, 2, 3, 3 and 4 through Complete.
- test_regular_and_collateral_inputs_same_keyhash shares the genesis outref for the first key. The additional keys use distinct indexes because one resolved outref has one owner. Each input carries 2 ADA so the change clears minimum coin. The original private fake_full_tx checks with fee 42 become signed-size checks for 1 and 3 witnesses. Separate cases reuse [Signing](../Signing/README.md) Byron attributes and verify the extra signer override.

## Ledger sizing and limits

CSL builders/tx_builder.rs min_fee reserves a nine-byte fee. Here the actual fee takes five bytes. CSL also charges for the validity flag. Following the [ledger sizing checks](../Fees/README.md), Complete uses the body, full witnesses and auxiliary data tuple. The difference here is 5 x 44 lovelace. Change alone costs 165237 versus CSL's 165457. Adding a 2 ADA payment costs 168097 versus 168317 and leaves 7831903. The loop rechecks at each shorter change encoding before raising the fee further.

The ledger rows use CSL build() with the adjusted fee for serialization and FixedTransaction signing. CSL build_tx() checks its own larger minimum. Each signed envelope starts at offset 0, followed by the body at offset 1 for the length of the body hex in bytes. The id is the BLAKE2b-256 body hash. The signing key comes from CSL's public test entropy.

These are fresh constructions. Chain inclusion, historical authorization, live wallet execution and an independent CLI run remain open. The existing fee fixtures cover imported ledger measurements separately. Pallas preservation and Lucid/Mesh provider and slot conventions stay with the existing codecs and context. This slice uses explicit inputs only. Selection, multi-asset balancing, execution, collateral selection and return, certificates and governance balances belong to later tickets.
