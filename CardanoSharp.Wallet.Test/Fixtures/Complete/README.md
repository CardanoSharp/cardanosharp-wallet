# Complete a transaction offline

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

Use the ledger namespace for this builder. The one-call C# wrapper combines CSL input, change and build steps. Supply every explicit spending and collateral outref in Resolved. Only spending inputs fund the payment. Pass an imported output directly from body.Outputs[i] to AddOutput to retain its encoding and minimum coin. Completion checks each output and returns an unsigned transaction. The same builder can complete again.

SetFee fixes the fee. SetMinFee sets a lower bound. The last fee setter wins, following CSL TxBuilderFee. Automatic fees absorb change too small to fund an output. DoNotBurnExtraChange() and exact fees require a returnable remainder or an exact balance. WithExtraSigners(n) reserves n additional full verification-key witnesses. AddRequiredSigner also writes body key 14. Network ID and both validity bounds require explicit calls.

## Reproduce

Run `node regenerate.cjs <absolute-path-to-@emurgo/cardano-serialization-lib-nodejs>` with 17.0.0. Run `dotnet test -c Release --filter FullyQualifiedName~CompletionTests` from the repository root. [execution.json](execution.json) records the WASM digest, inherited [fee reference pins](../Fees/execution.json), fixture digests and SHA-256 of pinned LF source blobs read with `git show <pin>:<path>`. [Source notices](../Foundation/Notices/). The generator executes the JS bindings. The Rust tests supplied the cases by source inspection.

## CSL ports

The four fee cases from rust/src/tests/builders/tx_builder.rs use fake_tx_input(1), fake_base_address(2), 10,000,000 lovelace and change to fake_base_address(1). The generator follows tests/fakes.rs for testnet keys, limits 8000/4000, linear prices 44 and 155381, and 4310 per output byte. The C# tests reuse the derived Blockfrost example with larger size limits and a different reference price. These payments have zero reference bytes and fit both limits.

- tx_builder_exact_fee_test and tx_builder_exact_fee_error_test keep 1,000,000 and reject 1,064 respectively.
- tx_builder_min_fee_small_automatic_fee_test holds the 1,000,000 floor. tx_builder_min_fee_big_automatic_fee_test exceeds 100.
- test_required_signers_are_added_to_the_witness_estimate uses fake_key_hash(0) and the five original signer lists. Real signatures of the same size check counts 1, 2, 3, 3 and 4 through Complete.
- test_regular_and_collateral_inputs_same_keyhash shares the genesis outref for the first key. The additional keys use distinct indexes because one resolved outref has one owner. Each input carries 2 ADA so the change clears minimum coin. The original private fake_full_tx checks with fee 42 become signed-size checks for 1 and 3 witnesses. Separate cases reuse [Signing](../Signing/README.md) Byron attributes and verify the extra signer override.

## Ledger sizing and limits

CSL builders/tx_builder.rs min_fee reserves a nine-byte fee. Here the actual fee takes five bytes. CSL also charges for the validity flag. Following the [ledger sizing checks](../Fees/README.md), Complete uses the body, full witnesses and auxiliary data tuple. The difference here is 5 x 44 lovelace. Change alone costs 165237 versus CSL's 165457. Adding a 2 ADA payment costs 168097 versus 168317 and leaves 7831903. The loop rechecks at each shorter change encoding before raising the fee further.

The ledger rows use CSL build() with the adjusted fee for serialization and FixedTransaction signing. CSL build_tx() checks its own larger minimum. Each signed envelope starts at offset 0, followed by the body at offset 1 for the length of the body hex in bytes. The id is the BLAKE2b-256 body hash. The signing key comes from CSL's public test entropy.

These are fresh constructions. Chain inclusion, historical authorization, live wallet execution and an independent CLI run remain open. The existing fee fixtures cover imported ledger measurements separately. Pallas preservation and Lucid/Mesh provider and slot conventions stay with the existing codecs and context.

## Wallet selection and change

```csharp
var ctx = new CompletionContext(parameters, resolved, wallet,
    stakeDeposits: deposits, registeredPools: registeredPoolIds);
var tx = new TransactionBuilder()
    .AddInput(requiredInput)
    .FilterWallet(u => u.Input != reserved)
    .AddOutput(payment)
    .SetChangeAddress(changeBytes)
    .PreferPureChange()
    .DeregisterStake(stakeCredential)
    .Complete(ctx);
var signed = tx.Sign(paymentKey).Sign(stakeKey);
```

Explicit inputs resolve from Resolved. Wallet supplies additional inputs. The filter applies only to Wallet. Explicit inputs, reference inputs and collateral stay out of the candidate pool. Script-data hashing uses selected wallet outputs alongside the resolved context. Completion keeps its selections local to each call. Use SetCoinSelectionStrategy to choose a CIP-2 strategy. CardanoSharp defaults to LargestFirstMultiAsset for repeatable results with the same ordered wallet. CSL requires a choice. LargestFirst and RandomImprove require ADA-only outputs. RandomImprove tries replacements closer to twice each payment and below three times its amount. CSL's RandomImproveMultiAsset draws per token and then coin with the improvement phase disabled. Both cover remaining fees with additional random draws.

The port follows CSL rust/src/builders/tx_builder.rs add_inputs_from and add_inputs_from_and_change. It prices the current signed shape after adding inputs. When change needs more ADA, it adds one unused input at a time by ascending policy count, preserving wallet order on ties. It rebuilds change from the draft on every retry. Invalid outputs, missing assets and impossible value sizes fail directly. Call SetChangeDatum or SetChangeDatumHash and SetChangeScriptRef to attach data to every change output. PreferPureChange asks for a separate ADA output when it can pay for itself. Packing uses the fee-adjusted balance as an upper bound and checks a bundle at its destination minimum before splitting it. Intermediate bundles keep CSL's base-address reserve when affordable. Completion retries with actual minima before drawing more wallet funds. Completion fills the final bundle first. When its coin encoding would exceed the value limit, earlier bundles take the excess in reverse order. Completion recalculates the fee with the resulting coin widths. If the bundles lack capacity, a separate ADA output can carry the excess when it meets its minimum.

ChangeBoundaryTests uses a synthetic 38-byte limit. A 65536 balance less a fee of one returns 65535 with the token. One more lovelace requires a separate ADA output. Two policies sharing 470 lovelace fit at a 29-byte enterprise address without a third input. A second control limits each value to 37 bytes. Two empty-name tokens under separate policies can each carry up to 255 lovelace. With 500 to return, automatic change assigns 245 and 255. The explicit 250 and 250 control has the same fee. The tests also cover three bundles, a spare wallet input, per-byte pricing and the 510/511 capacity boundary. These are local regression cases.

[selection.json](selection.json) stores complete body hex and BLAKE2b-256 IDs. The wallet rows are CSL [input, output] pairs. All bodies start at byte 0 of the body field and end at its byte length. SelectionTests rebuilds each body. Cases with automatic ADA fees also run with CSL's fee for byte comparison.

- SELECT-MULTIASSET ports tx_builder_cip2_largest_first_multiasset. Inputs 2, 3, 5 and 6 leave 555 lovelace. The first policy returns 15 and 24. The second returns 5 and 1, exhausting the third name.
- SELECT-MIN-CHANGE ports utxo_selection_accounts_for_change_min_utxo_test with both literal inputs, 969750 lovelace and the source addresses. The upstream assertion covers successful construction. The extra fee and body expectations come from the JS run.
- SELECT-RETRY derives a case from the unused-input sort. Input 3 has three names under one policy. Input 2 has two policies and comes first in the pool. Both suffice. CSL 17 takes 3. The signed C# case uses the public test key.
- CHANGE-SPLIT ports build_tx_add_change_split_nfts with three policies, 1000 in, 208 paid, fee 1 and a 100-byte limit. The two bundles return 293 and 498.
- CHANGE-DUST ports build_tx_burn_extra_coin_selection_test and build_tx_do_not_burn_extra_coin_selection_test. The first pays a fee of 1000000. The second adds the remaining input and returns change. In the minimum and protected dust cases the automatic ledger fee is 220 lovelace below CSL, as above. No reference scripts are spent in these vectors. Unused provider prices and deposit parameters have no effect.

## Certificate balances

RegisterStake and RegisterDRep take optional deposits. The stake, vote and combined registration helpers also fill missing amounts at completion. RegisterStakeLegacy and DeregisterStakeLegacy select tags 0 and 1. AddCertificate accepts an existing typed certificate. The builder rejects duplicates before the body set can discard one. It sizes the distinct signing keys, including owners and operator. Script credentials requiring a witness fail here. Script authorization belongs to the script work.

- The pinned ledger's Conway/Rules/Deleg.hs and GovCert.hs check registration coins against active parameters and refunds against paid deposits. Supply StakeDeposits and DRepDeposits for prior registrations, even with an explicit refund. A 3000000 recorded deposit returns 3000000 when KeyDeposit is 2000000. Explicit amounts must agree. Registration earlier in the same transaction supplies state for a later refund. Completion checks the supplied balances and leaves other ledger eligibility checks to the caller.
- Conway/TxCert.hs delegates stake and pool accounting to Shelley and adds DRep deposits and refunds. Pass RegisteredPools when registering a pool. An empty collection declares all proposed operators new. The first new operator registration incurs PoolDeposit. Updates and retirements give no immediate refund. CSL's builder alone lacks that history.
- Pallas pallas-primitives/src/conway/model.rs confirms explicit certificate coins. Lucid packages/lucid/src/tx-builder/internal/Governance.ts uses active parameters for registration. Mesh packages/mesh-transaction/test/tx-builder/parts/certificates.test.ts and test-util.ts supply the four helper scenarios. The port uses their padded ASCII hashes, anchor and pool parameters. It exercises stated and deferred registration, combined delegation, the DRep lifecycle and pool registration. The tiny vote deposit becomes the active deposit. The native and Plutus witness examples use key credentials for signed completion. Script witness rejection is tested separately.
- [deposits.json](deposits.json) captures CSL 17 get_deposit, get_implicit_input and full bodies for 600 ADA in and a 1 ADA exact fee. The known-key variants replace synthetic hashes with public test keys for byte-exact signing. Signed body offsets follow the envelope rule above. [Certificates](../Certificates/README.md) supplies stake, committee and pool entries individually with 100-unit parameters. [Fees](../Fees/README.md) supplies tx_register_stake, a pool certificate. Its original body hash and certificate bytes are checked, with fresh funding and state for completion.

The Rust, Mesh and ledger sources were inspected. The generator runs CSL's Node package. These constructed cases and borrowed codec controls establish neither chain inclusion nor historical deposit state. Qualified multi-asset inputs, recorded deposits and live authorization remain separate evidence requirements. No chain fixtures or executables were acquired.

## Script completion and collateral

```csharp
var tx = await new TransactionBuilder()
    .Spend(locked.Input, validator, redeemer, label: "spend 1")
    .SetChangeAddress(changeBytes)
    .CompleteAsync(new CompletionContext(parameters, new[] { locked }, wallet, evaluator));
```

Pass `units: new ExUnits(6000, 8000)` on each operation to complete offline. `Complete(ctx)` remains synchronous. `Spend`, `Mint` and `Withdraw` pair data and units with a script. A matching script in a resolved `AddReferenceInput` supplies the witness. Mint credits change, burns consume tokens and withdrawals fund payments. The builder calculates key 11 after selection unless you call `SetScriptDataHash` or `RemoveScriptDataHash`. The latter deliberately omits the field. Callers using the lower-level `SetScriptWitnesses` with preindexed redeemers retain responsibility for those indexes, budgets and collateral.

### Reproduce the cases

- COLLATERAL-FLOW and SHORT use CSL's `utxo_selection_with_collateral_return_test` and error variant in `rust/src/tests/builders/tx_builder.rs`. [scripts.json](scripts.json) uses the two UTxOs from the minimum-change case, output 969750, fees 44 and 155381, and percentages 150 and 15000. CSL spends both and also uses the second as collateral. The port requests automatic selection with the return address. Caller-specified collateral stays reserved from automatic spending. The test signs for two keys at the local minimum and rebuilds the CSL body at its recorded fee.
- EXACT checks 200000 at 150 percent gives 300001. Automatic totals use floor plus one on the final fee. Explicit totals must cover the ledger minimum. MIN checks a base-address return at 969750 and one below. ASSETS and ZERO use CSL's `test_auto_calc_collateral_return_with_assets` and `test_add_zero_collateral_return`, including fake input 0, 2000000 held, 123 tokens when present, and totals 345678 and 2000000. These setter tests use fee 123456. We add funding and change to serialize them and use a fixed fee for their local rebuild because that fee falls below the normal signed minimum.
- PICK-COLLATERAL ports Mesh `selection.test.ts` with 5 and 8 ADA, a script-locked 50 ADA and a 2 ADA payment. The test uses local deterministic addresses, IDs and explicit budgets. It checks both filter order and rejection. Automatic selection restricts Mesh's `balance.ts` picker to pure ADA payment keys without reference scripts. It tries the smallest valid single input then largest first within the count limit. Explicit inputs can return tokens. Every nonempty return must meet the minimum.
- EVAL-UNITS, OVERRIDE and OFFLINE port Mesh `builder.test.ts` with the test-util V3 script, inline unit datum, reversed f2/f1 spends, constructor data, 10 ADA amounts and labeled budgets. The two-spend case resets the payer counter to 1 and uses Mesh's ASCII base address. The other controls use local payer keys and IDs. The local fee fixture supplies protocol limits and cost models. CSL 17 independently encodes the two redeemers and hashes them with the V3 language view. We use CSL collateral arithmetic in place of Mesh's ceiling.
- Mesh `builder.ts` keeps the maximum per dimension after the first result. Our first draft uses zero for unknown units so subsequent pricing can draw additional funds. Each result maps back to its operation before rebalancing. The original two-spend example takes two calls without a funding change. A separate case adds an earlier input after evaluation and shifts the spend from 0 to 1. Alternating increases in memory and steps exercise the five-round failure. Both are derived cases.

The pinned ledger's Alonzo/TxBody.hs uses set and map positions for purposes. Babbage/Rules/Utxo.hs checks that collateral less return is ADA only and matches the declared total. Pallas's Conway model confirms the redeemer tags. Lucid's redeemer indexing guide describes the input association. The source digests in [execution.json](execution.json) cover the CSL and Mesh ports. See the [Mesh license](../Plutus/Notices/Mesh-Apache-2.0.txt) and [CSL notices](../Foundation/Notices/).

The generator executes CSL 17. We inspected upstream sources and ran C# tests with evaluator doubles. Each constructed envelope records SHA-256, body hex starting at byte 1 and its BLAKE2b-256 ID. Signing checks witness addition and body preservation. Script execution, actual spending authority, chain inclusion and full historical V2/V3 context remain unverified.