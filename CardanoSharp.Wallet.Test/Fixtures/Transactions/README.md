# Body fields, envelopes and key/bootstrap witnesses (GH-150, tickets 03 and 04)

Run `node regenerate.cjs <absolute CSL17 nodejs package directory>` to execute
the distributed `@emurgo/cardano-serialization-lib-nodejs` 17.0.0 controls.
`execution.json` records the WASM digest, source pins, generator digest, date,
expected bytes and body hashes, CSL's outcome for every wire variant, and
SHA-256 digests of the retained sources, notices and the CHAIN-H14 envelope it
reads from `../Foundation/`. Re-running changes only `runDate`.
`BodyFieldTests.TransactionArtifactsAndGeneratorMatchManifestDigests` checks
the digests.

Source pins: Emurgo/cardano-serialization-lib
`6b4253814f1831fee06cda2718fd47174960ace1`; IntersectMBO/cardano-ledger
`eac9a8b9b21c07f33a5191bd4294648b2303fc40`. Retained unmodified files in
`ReferenceSources/`, taken with `git show <pin>:<path>`:

- `csl-serialization-transaction_body.rs`: body key order, omission of empty
  collections, duplicate-key rejection.
- `csl-serialization-ed25519_key_hashes.rs`: required-signer set tag handling.
- `csl-serialization-witnesses-*.rs`, `csl-protocol_types-witnesses-*.rs`:
  witness codecs, witness-set key order (0, 1, 2, 3, 6, 7, 4, 5), duplicate
  dropping, raw parts kept by `FixedTransaction`.
- `csl-serialization-fixed_tx.rs`: envelope decoding (three or four items) and
  the four-item re-encoding.
- `ledger-Conway-TxBody.hs`: Conway body keys, present-empty rejection for 5,
  9, 13, 14 and 18, positive donation.
- `ledger-Binary-Decoder.hs`: set tag 258 allowed but not required, duplicate
  rejection from protocol version 9 for sets and maps.
- `ledger-Mary-Value.hs`: mint is nonzero Int64 in non-empty maps without
  duplicates from protocol version 9.
- `ledger-core-Address.hs`: reward-account header check
  (`headerIsAccountAddress`).
- `ledger-Alonzo-TxWits.hs`: witness fields 0 and 2 non-empty when present,
  duplicates tolerated before protocol version 12.

CSL's `general.rs` tests and `fakes.rs` are retained in
`../Payments/ReferenceSources/`, the body serializer helpers for inputs in
`../Payments/OutputPayloads/ReferenceSources/`, and the CSL notices in
`../Foundation/Notices/`. The ledger's Apache-2.0 licence and NOTICE are in
`Notices/`.

## Source ports

In `BodyFieldTests` (ticket 03):

- `transaction_round_trip_test` (SRC-BODY): every field v6 now owns, with the
  source's fake values: inputs, outputs, fee, TTL, update, withdrawals,
  validity start, mint, collateral, required signers, network ID, collateral
  return, total collateral, reference inputs, current treasury value and
  donation. v6 builds the body, matches CSL's bytes and hash, decodes CSL's
  bytes to an equal value, and rebuilds a fee edit to CSL's bytes with every
  populated field intact. Left out: certificates (4, ticket 07), auxiliary
  data hash (7, ticket 22), script data hash (11, ticket 30), voting procedures
  (19, ticket 10) and proposals (20, ticket 11). The JSON round trip is left out
  because v6 has no JSON codec.
- `test_tx_body_roundtrip` (SRC-BODY): complete, including collateral return
  and total collateral.
- `transaction_inputs_set_always_should_be_with_tag`,
  `ed25519keyhashes_set_always_should_be_with_tag` (SRC-SET-FORMS): fresh sets
  at keys 0, 13, 14 and 18 equal CSL's tagged set bytes; an untagged original
  keeps its bytes and rebuilds tagged. CSL's `get_set_type` is not exported to
  JavaScript, so the controls record the observable bytes instead.

In `EnvelopeWitnessTests` (ticket 04):

- `vkey_witnesses_round_trip`, `boostrap_witnesses_round_trip` (SRC-WITNESS):
  `fake_vkey_witness(1..3)` and `fake_bootsrap_witness(1..3)` inside a witness
  set, exact bytes both ways. JSON is left out as above.
- `vkeywitnesses_set_always_should_be_with_tag`,
  `bootstrap_witnesses_set_always_should_be_with_tag` (SRC-SET-FORMS).
- `test_witness_set_roundtrip` (SRC-WITNESS): all six Plutus-script variants.
  Adaptation: the source draws a random `fake_vkey()`; the generator uses
  `fake_vkey_numbered(9)` so the controls are reproducible. v6 types the key
  witness and carries redeemers, Plutus data and Plutus scripts as their
  original encoded items.

Derived controls (no upstream test of that name): the withdrawal above
`UInt32` through a fee edit; insertion order of withdrawals, mint policies and
sets with CSL's asset-name order inside a policy; Int64 mint bounds; validity
start and treasury at `UInt64` maximum; zero treasury and total collateral;
mainnet network ID; a map-form collateral return with an inline datum; Byron
bootstrap attributes (Icarus `a0`, Daedalus derivation-path payload); era
envelopes and every rejection case below.

## Carried untouched until later tickets

Witness-set keys 1 (native scripts), 3, 6 and 7 (Plutus scripts), 4 (Plutus
data) and 5 (redeemers), and the envelope's auxiliary data, are kept as their
exact encoded CBOR items. v6 checks only that each is one complete item, and
that auxiliary data is a map, an array or tag 259. Their content belongs to
tickets 17, 19, 21, 22 and 23.

## Where v6 follows the ledger rather than CSL

CSL17 accepts these on decode; v6 rejects them because the Conway ledger
(protocol versions 9-11) does. Each case records CSL's outcome in
`execution.json`, and the tests assert it.

- Present-empty withdrawals and mint. CSL drops them on re-encode, which
  changes the body hash.
- Withdrawal keys whose header has reserved network bits set (`e2`, `ff`).
  CSL checks only the address type; the ledger's `headerIsAccountAddress`
  (`ledger-core-Address.hs`) allows only `e0`, `e1`, `f0` and `f1`.
- Mint with a zero quantity, an empty asset map, a repeated policy, or an
  amount outside Int64.
- Donation of zero.
- A bootstrap chain code that is not 32 bytes.
- A four-item envelope whose third item is not a boolean, and a five-item
  envelope.

Body sets follow CSL on decode (decision 2026-12-16, item 1 in the GH-150
draft index): inputs, collateral, required signers, reference inputs and
proposal procedures (keys 0, 13, 14, 18 and 20) accept an optional tag 258,
reject any other tag, accept an empty set and drop later duplicates from the
model. The original bytes and body hash are kept. Conway's empty and duplicate
prohibitions are ledger validation, not decoding. A rebuilt body writes tag 258
and omits empty keys 13, 14, 18 and 20, as CSL does. This replaces the ticket 03
rule that rejected those forms; the `setForms` empty and duplicate cases now
assert CSL's decoded fields and re-encoding.

Constructed values follow CSL's construction: later duplicates in inputs,
collateral, reference inputs, required signers, proposal procedures and witness
sets are dropped, as CSL's `add` does. Empty optional sets are accepted and
omitted on write, as CSL's setters and serializer do. Withdrawal and mint maps
still refuse an empty collection, because an absent field is `null`.

Witness-set fields 0-7 decode tolerantly, following the 2026-12-16 decision
recorded in `../Plutus/README.md`: an optional tag 258, an empty field
accepted, later duplicates dropped from the model and the original bytes kept.
A present-empty field 0 or 2 is therefore accepted; CSL re-encodes an empty
vkey field as the map header `a1` with no entry, which is not valid CBOR, and
v6 writes no field instead.

## Envelopes

`Transaction.FromBytes` reads the Shelley-to-Mary three-item envelope and the
Alonzo-onward four-item envelope, definite or indefinite. The body, witness
set and auxiliary data keep separate original bytes. A fresh or edited
envelope is written with four items, like CSL; for CHAIN-H14 that normalized
form equals CSL's `FixedTransaction` output and differs from the historical
original, whose bytes stay available through `KeepRaw<Transaction>`.

## Evidence limits

"Matches CSL" and "proven on chain" are kept apart.

- Matches CSL: every constructed control and source port above, executed
  against distributed CSL17. No upstream Rust suite was run, and no
  reproducible build from the pinned commit is claimed. Ledger sources were
  inspected, not executed.
- On chain: CHAIN-H14 (mainnet, Shelley era, tx
  `1fbd16c1d1b1933f2f97a313db8c749bdcf65a39d996515b0f5e5535baad68e8`, manifest
  in `../Foundation/`) is a real three-item envelope with eight untagged vkey
  witnesses and null auxiliary data. It proves the historical envelope and
  key-witness decode only. Its body has none of the fields ticket 03 adds.
- Not proven on chain: every ticket 03 body field, four-item envelopes,
  `isValid = false`, tagged witness sets, and bootstrap witnesses. No
  bootstrap-witness chain fixture is imported; the Byron attribute values here
  are constructed, not evidence of bootstrap authorization. Acquiring chain
  fixtures is outside this work order. No signing check ran; real witness
  insertion belongs to ticket 37.
