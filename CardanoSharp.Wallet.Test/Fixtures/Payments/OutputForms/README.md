# Output-form controls (GH-150, 02b1)

Run `node regenerate.cjs <absolute CSL17 nodejs package directory>` to execute
the distributed `@emurgo/cardano-serialization-lib-nodejs` 17.0.0 controls.
`execution.json` records the WASM digest, source pin, generator digest, date,
artifact digests, output goldens and original/edited body hashes. Each body
artifact is a complete body at offset zero, with no envelope extraction.
These controls are constructed test cases and establish no network/era/block
inclusion identity.

The exact pinned Rust sources and their digests are retained in the parent
Payments folder; the CSL notices are in `../../Foundation/Notices/`.
Source pin: Emurgo/cardano-serialization-lib
`6b4253814f1831fee06cda2718fd47174960ace1`.

Source adaptations in `OutputFormTests`:

- `tx_output_deser_post_alonzo_indefinite_map`: exact definite/indefinite
  inputs and address/amount equality. Fresh bytes agree with CSL; KeepRaw
  additionally preserves each original form. Rebuilding the payment-only
  map emits a legacy array as CSL does.
- Four SRC-OUTPUT-REJECT cases: exact missing-break, missing-amount,
  duplicate-address and unknown-key inputs, each rejected by CSL and v6.
- `tx_output_deser_lagacy`: exact bech32 address, 435464757 coin, repeated
  0x2f datum hash and six-output sequence. v6 imports the output collection
  inside a synthetic body because the accepted seam is the body codec.
- `legacy_output_roundtrip`: exact fake_root_key entropy, CIP-1852 derivation,
  testnet address indices 0/1, 1000000 coin and fake_data_hash(2) bytes.
  The generator translates the pinned fakes.rs helpers through CSL's public
  API. v6 verifies decoded fields, model equality and fresh/original bytes.

The hash-map case (reordered indefinite map with datum hash 0x22 repeated),
two-output body wrappers and nested coin edits are derived synthetic cases.
They prove original body bytes/BLAKE2b-256, fresh output encoding, replacement
coin 4800001, retained datum hash and unchanged sibling bytes against executed
CSL. Empty input sets serve only codec controls and assert no ledger validity.

No upstream Rust suite was executed. No new real-chain, ledger acceptance,
fee/key-11 oracle or signing evidence was acquired. The tests run on net6.0
using the netstandard2.0 library asset. Full babbage_output_roundtrip,
SRC-BODY ports, input-set semantics and Pallas token_output qualification
remain with 02b2. Inline datum and script-reference imports currently fail
explicitly; typed payload work belongs to 19/21. Full 02 acceptance remains
open, including missing feature/form/era chain bindings.
