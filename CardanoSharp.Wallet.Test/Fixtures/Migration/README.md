# Migration controls

Run `node regenerate.cjs /absolute/path/to/node_modules/@emurgo/cardano-serialization-lib-nodejs` with version 17.0.0. The generator overwrites execution.json. MigrationTests pins the SHA-256 of the resulting file.

This is a constructed serialization example. The script bytes, hash override, small outputs and execution units are illustrative. The generator gives CSL a hand-authored body, supplies a fresh Plutus list (fresh lists use indefinite encoding), and asks CSL to emit the envelope, ID, script hashes, metadata hash and datum hash. No balance, script execution or inclusion claim follows.

* [Exact fee](../Complete/README.md) reuses the adaptation of tx_builder_exact_fee_test, its rejected fee, ledger-sized controls, addresses and public test key. Never fund test keys.
* [Signing](../Signing/README.md) supplies fixed_tx_add_signature from [CSL](../Foundation/ReferenceSources/fixed_tx.rs), the witness bytes and body ID. The test imports the original and adds both signatures.
* [CHAIN-H14](../Foundation/chain-h14.manifest.json) is the unchanged Shelley mainnet envelope. The manifest records provenance, body boundaries and hashes. Only the original carries inclusion evidence.
* The input with a two-byte encoding of index zero is a hand-written CBOR width check.

The upstream source pin is [CSL 6b42538](https://github.com/Emurgo/cardano-serialization-lib/tree/6b4253814f1831fee06cda2718fd47174960ace1). Execution here uses the distributed Node package. The linked fixtures retain their original source notices.
