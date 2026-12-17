# Conway fees and offline completion inputs

```csharp
var parameters = ProtocolParameters.FromKoiosJson(json);
var context = new CompletionContext(parameters, resolved, wallet, evaluator);
var minimum = tx.MinimumFee(context.Parameters.Fees, context.Resolved);
var funded = output.WithMinCoin(parameters.CoinsPerUtxoByte);
funded.ValidateOutput(parameters.CoinsPerUtxoByte, parameters.MaxValueSize, parameters.MaxTxSize);
```

For a decoded transaction, call `tx.Body.Value.Outputs[i].ValidateOutput(...)` directly. The wrapper preserves both the output and value widths. Calling through `.Value` validates the fresh encoding instead. A 39-byte map needs 857690 lovelace at 4310 per byte even when rebuilding it as a 37-byte array would only need 849070.

The last argument limits a single output. Passing the transaction limit gives an upper bound. The complete transaction still needs its own size check. Use `ValidateOutput` on an explicit amount to reject underfunding. `WithMinCoin` replaces the amount's coin, starting at zero regardless of the placeholder.

## Reproduction

Run `node regenerate.cjs <absolute-path-to-installed-@emurgo/cardano-serialization-lib-nodejs>` with version 17.0.0. The generator uses the package locally. It reads the retained inputs, writes vectors and two derived provider responses, and records SHA-256 digests, WASM identity and source commits in [execution.json](execution.json). The generator exercises the JS bindings. Rust tests were inspected at the pins. CSL and IOHK notices are in [Foundation/Notices](../Foundation/Notices/).

The #180 copies below come byte for byte from `docs/research/oracle-qualification/original-byte/driver/` in the local research checkout. See the manifest for each SHA-256. The driver executable hash is in `driver-identity.stdout`. The tests replay captured results offline.

* `cases.json` records the source digests, CBOR, piece ranges, BLAKE2b-256 body hashes, CLI estimates, prices, supplied budgets and zero reference bytes. It predates execution. `execution.stdout` records the seven results and fresh controls from the pinned ledger build.
* These are constructed Conway V1 CLI inputs and byte mutations with a dummy spend. They carry no chain inclusion, script evaluation or parent-output authority. At 44 per byte plus 155381, memory 1000 at 577/10000 and steps 500000 at 721/10000000 add 94 once. Original, indefinite body and wide fee cost 275771, 275815 and 275947. Paid fee is 1000000. CLI normalized all three to 275771.
* The ledger sizes the three-element body, witnesses and auxiliary data tuple. Absent auxiliary data costs one byte. The four-element CSL envelope includes one more byte for validity. The fresh CSL rebuild orders the body keys and writes an indefinite datum set, one byte longer than the driver's definite set. The tests compare fresh bytes and hash with CSL and retained bytes with the driver. Key 11 is carried through as a 32-byte field. Any change to the hashed containers requires recalculating it before submission. These are sizing controls only.
* `MinimumFeeWithoutReferenceScripts` is the subtotal for known zero-reference cases like #180. `MinimumFee` requires resolved outputs for every spending and reference input, including those without scripts. Wallet selection, balancing and signing happen separately.

## Source ports and differences

- Emurgo/cardano-serialization-lib `rust/src/tests/fees.rs` is retained as `fees.rs` via git show at the manifest pin. The five signed vectors tx_simple_utxo, tx_simple_byron_utxo, tx_multi_utxo, tx_register_stake and tx_withdrawal retain their exact witness attributes and CBOR. Each complete envelope begins at offset zero. CSL checks the full fee at 500 per byte plus 2. The ledger expectation removes 500. The four test_calc_ex_units_cost examples and a derived multiple-budget case exercise a single ceiling. The Icarus and Daedalus controls reuse [Transactions](../Transactions/execution.json) with an empty synthetic body. All historical controls test sizing only. Authorization and historical parameter snapshots remain open.
- CSL `rust/src/tests/general.rs` min_ref_script_fee tests cover zero, small, exact, multiple, partial, large, zero price and invalid denominator. A zero denominator fails at construction. CSL prices 1000000 bytes. Conway rejects sizes above 204800. IntersectMBO/cardano-ledger `Conway/Tx.hs` tierRefScriptFee floors once after successive 25600-byte tiers at 6/5. `Conway/UTxO.hs` txNonDistinctRefScriptsSize uses the union of spending and reference outrefs. Collateral alone contributes nothing. Native original CBOR and compiled Plutus bytes exclude the script-ref wrapper.
- CSL `rust/src/tests/builders/tx_builder.rs` ref_script_fee_from_all_builders supplies nine sizes totaling 84332 bytes. The port resolves these sizes as synthetic Plutus payloads at 1/2 for 53099. Native originals are checked separately. The 25600/25601 controls at 15 reproduce #180 arithmetic. The captures contain no authoritative script-bearing UTxO set.
- The same builder source and `rust/src/tests/fakes.rs` supply add_output_asset_and_min_required_coin (1086120), test_minimum_required_coin_for_native_asset (LAMBO), build_tx_with_change_with_datum (change address and hash) and build_tx_too_big_output (three policies, 10-byte value limit). Tests cover output construction and validation independently of selection and change. The corrected v5 datum 42 plus 100-byte V2 reference costs 1361960. The ADA output from [CHAIN-H14](../Foundation/README.md) is repriced using a synthetic Conway price. Its Shelley origin only establishes output bytes. Other forms lack chain bindings.
- The ledger uses 160 plus serialized output length. Pallas `pallas-validate/src/phase1/conway.rs` compute_min_lovelace takes only a value. CSL `rust/src/utils.rs` calculate_ada falls back to maximum coin width after three iterations. At 337 per byte this gives 67737 from zero and 66389 on a second CSL call. The datum change example gives 263 then 257. We retain both and converge to the second amount and bytes. Zero and width transitions are derived controls.

## Provider and time boundaries

Lucid Evolution `packages/provider/src/blockfrost.ts` getProtocolParameters and `koios.ts` getProtocolParameters supply the field names. The two JSON files reshape #180 parameters into those formats. They are derived examples, with no live provider or freshness claim. Supply one Blockfrost object or one Koios row (object or singleton array). The converters require per-byte units, major 9 or 10 and ordered signed arrays. Ledger `Plutus/CostModels.hs` costModelInitParamCount supplies structural lower bounds 166/175/251. Keep all extensions, including the 297-entry V3 example. Structural checks cannot establish deployed model validity. Typed execution prices and cost models reuse the parameter-update components without filling sparse updates. Decimal, exponent and fraction prices stay exact.

Slot tests derive from Lucid `packages/plutus/src/time.ts` and Mesh `packages/mesh-common/src/data/time.ts` unixTimeToEnclosingSlot and slotToBeginUnixTime. An explicit anchor at slot 100 and 50000 ms makes 49999 ms slot 99. The context takes caller-owned resolved inputs, optional wallet pool, evaluator and registration/deposit state. No network requests run.

## Remaining evidence

The pinned modern CLI (c1085dfbb0cb547622bac81bff4670d1b2a64062) was unavailable. New original-byte fee, reference-size, output-minimum and key-11 CLI comparisons are blocked. The local 8.16.0.1 compatibility probe cannot substitute. Normalization also blocks original-width comparisons for rewritten inputs. No additional binaries or chain fixtures were acquired. New witness addition, script-integrity calculation and Complete(ctx) remain separate work.
