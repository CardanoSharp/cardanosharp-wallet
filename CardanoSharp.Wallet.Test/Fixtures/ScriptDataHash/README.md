# Conway script data hash

```csharp
var calculated = tx.CalculateScriptDataHash(ctx);
var completed = builder.SetScriptWitnesses(witnesses).AddReferenceInput(reference).Complete(ctx);
var body = tx.Body.Value.ToBuilder();
body.ScriptDataHash = calculated; // null removes key 11
```

Supply indexed redeemers and execution units. Completion sizes the chosen witness data and key 11 before balancing, then returns the script witnesses for signing. The transaction API reads the body and resolved outputs. The lower-level `witnesses.ScriptDataPreimage(models, languages)` and `ScriptDataHash` accept explicit language sets for callers that already resolved them. They omit empty datum sets and reject explicit empty redeemer fields. With only datum 42 encoded as `81182a`, the preimage is `a081182aa0`. The first map exists only in the preimage.

## Which scripts count

* [Ledger Conway UTxO](https://github.com/IntersectMBO/cardano-ledger/blob/eac9a8b9b21c07f33a5191bd4294648b2303fc40/eras/conway/impl/src/Cardano/Ledger/Conway/UTxO.hs) supplies spending, minting, reward, certificate, voting and proposal purposes. Conway/TxCert.hs excludes depositless stake registration and uses cold credentials for committee certificates. Parameter changes and treasury withdrawals carry proposal policies. Babbage/UTxO.hs restricts script sources to witnesses and outputs spent or referenced by this body. Missing resolutions fail. Native scripts contribute no language.
* Ledger Alonzo/TxWits.hs retains original containers. [Pallas LanguageViews](https://github.com/txpipe/pallas/blob/2b111ca808d259510856d180272a7641d60e9cd2/pallas-primitives/src/conway/script_data.rs) confirms V2, V3, V1 order and the V1 byte strings around key zero and indefinite costs. Preserve even extended costs. [Mesh serializer](https://github.com/MeshJS/mesh/blob/208f4a235f6f8e055544f43cf24f886591db3957/packages/mesh-core-cst/src/serializer/index.ts) sets the computed body hash during construction.

## Reproduce the checks

Run `node regenerate.cjs <absolute-path-to-installed-@emurgo/cardano-serialization-lib-nodejs>` with 17.0.0 and `dotnet test -c Release --filter FullyQualifiedName~ScriptDataHashTests`. [execution.json](execution.json) records the WASM digest, pins, origin paths, input SHA-256 values and expected outputs. Rust files are LF originals from `git show 6b4253814f1831fee06cda2718fd47174960ace1:<origin>`. See [notices](../Foundation/Notices/).

* The JS bindings reproduce the six named Rust hashes in plutus.rs and utils.rs. The generator checks each against its Rust assertion. The two tx_builder.rs cases test_costmodel_retaining_for_v1 and test_costmodel_retaining_fails_on_missing_costmodel use datum and redeemer 42, memory 1700, steps 368100. Completion uses a synthetic funded spend and the Vasil models with a complete Conway context. The V2-only failure runs at the witness API because ProtocolParameters already requires all three models. Rust tests were inspected separately from the JS execution.
* #180 cases.json and execution.stdout bind seven constructed CLI V1 originals and byte mutations to ledger output. Keep the stored body hash field distinct from the recomputed result. Fresh CSL writes datum set `d901029f182aff` and key 11 starting `f79e78b5`. The driver writes `d9010281182a` and `2a2de893`. The fresh test rebuilds the transaction against CSL with its chosen container.
* The integrity driver captures bind each JSON input to its stdout or rejection stderr. Imported V2 without datums, imported datum-only with absent key 5, all-empty, and constructed V2/V3 map and list operations reuse the V1 body. Explicit empty map and list controls fail decoding in the driver and fail hashing here. The positive checks compare exact body and witness slices, transaction IDs, preimages and hashes, then add a real signature. These are offline comparisons to captured outputs. The driver supplied the languages. Local synthetic purpose tests exercise resolution separately.

The installed cardano-cli 8.16.0.1 cannot run the pinned modern Conway build-raw comparison. The hash-script-data command hashes one datum. New CLI key-11 comparisons, independent ledger replay of language resolution, full fresh V2/V3 transaction oracles and chain inclusion remain unverified. These checks establish neither script authorization nor execution success.
