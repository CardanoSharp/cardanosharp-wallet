# Output payload controls (GH-150, 02b2)

Run `node regenerate.cjs <absolute CSL17 nodejs package directory>` to execute
the distributed `@emurgo/cardano-serialization-lib-nodejs` 17.0.0 controls.
`execution.json` records the WASM digest, source pins, generator digest, date,
expected bytes and body hashes, and SHA-256 digests of `token_output.tx` and
the retained sources. Re-running changes only `runDate`.

Source pins: Emurgo/cardano-serialization-lib
`6b4253814f1831fee06cda2718fd47174960ace1`; txpipe/pallas
`2b111ca808d259510856d180272a7641d60e9cd2`. Retained unmodified files in
`ReferenceSources/` (notices in `../../Foundation/Notices/`):

- `csl-tests-transaction_body.rs`: `transaction_round_trip_test`.
- `csl-script_ref.rs`: script reference codec.
- `csl-serialization-tx_inputs.rs`, `csl-serialization-utils.rs`: input-set
  tag handling (`skip_set_tag`).
- `pallas-build_conway.rs`: `reconstructs_real_token_tx` and `cross_check`.
- `token_output.tx`: the Pallas vector, byte for byte.

`babbage_output_roundtrip`, `test_tx_body_roundtrip` and `tx_inputs_round_trip`
live in `../ReferenceSources/general.rs`, and the fakes in
`../ReferenceSources/fakes.rs` (both retained by 02a).

## Source ports in `OutputPayloadTests`

- `babbage_output_roundtrip`: all seven outputs, exact. The generator
  translates `fake_base_address`, `fake_value2` and `fake_data_hash(222)`
  through CSL's public API. v6 builds each output, matches CSL's bytes, decodes
  CSL's bytes to an equal value, and rebuilds a coin edit (+1000 lovelace) with
  the payloads carried through, matching CSL's bytes for the same edit.
- `test_tx_body_roundtrip`: inputs, outputs, fee and TTL. Collateral return
  (key 16) and total collateral (key 17) arrived with ticket 03; the complete
  port is `TestTxBodyRoundtripSourcePortIsComplete` in `BodyFieldTests`
  (`../../Transactions/`).
- `transaction_round_trip_test`: inputs, outputs, fee, TTL and the historical
  update (key 6). Ticket 03 extends the port to keys 5, 8, 9 and 13-18, 21
  and 22 in `TransactionRoundTripTestSourcePortAtBodyFields` (`BodyFieldTests`,
  `../../Transactions/`). Still left out: certificates (4), auxiliary data
  hash (7), script data hash (11), voting procedures (19) and proposals (20).
  Its JSON round trip is left out because v6 has no JSON codec yet.
- `tx_inputs_round_trip`: exact inputs `fake_tx_input(1..3)`. v6 has no
  standalone input-set codec at its public seam, so the set is checked inside a
  body; the JSON round trip is left out as above.
- Pallas `reconstructs_real_token_tx`: the test ports `cross_check` for this
  vector: sorted inputs, fee, TTL, per-output address/coin/assets/inline datum,
  and byte identity of the post-Alonzo output. Since ticket 04 the test
  decodes the whole four-item transaction, keeps its exact bytes, and checks
  validity start 1 (key 8, ticket 03) against CSL. The witness set is empty.
  The vector is unsigned (empty witness set, no hash file, no block or network
  manifest), so it serves as a reference port only, never as chain evidence.

## Behaviour decisions and where v6 departs from CSL

- Container form: CSL records `serialization_format` on decode but its
  serializer ignores it. It writes a map only when an inline datum or script
  reference is present, and an array otherwise. The `containers` cases show
  this for decoded, newly built and edited decoded outputs. v6 does the same;
  unedited outputs keep their original bytes through `KeepRaw`.
- Input sets: CSL accepts tag 258 or no tag, definite or indefinite, and an
  empty set; any other tag is rejected; later duplicates are dropped and first
  occurrences keep their order (`TransactionInputs::from_vec`, `add`); fresh
  encoding always writes tag 258. v6 does the same, and the decoded body keeps
  its original bytes and hash, with one exception since ticket 03: decoding
  rejects duplicate inputs, as the Conway ledger does (see
  `../../Transactions/README.md`). Constructed inputs still drop later
  duplicates like CSL's `add`.
- Payload boundary: v6 checks that an inline datum is exactly one well-formed
  CBOR item and that a script reference is `[0, item]` or `[1-3, bytes]`. It
  does not validate datum or native-script content; tickets 19 and 21 own that.
  So v6 accepts some payloads CSL rejects, such as a text-string datum.
- v6 keeps payload bytes verbatim. CSL also keeps inline datum bytes
  (`PlutusData.original_bytes`) but re-encodes script references, so a
  non-canonical native script (`nativeScriptIndefinite`) differs: CSL writes
  the canonical form and v6 writes the original.
- An inline datum with trailing bytes inside tag 24 (`datumTrailingBytes`): CSL
  decodes the first item and drops the rest. v6 rejects it, because dropping
  bytes silently would change the body on rebuild.

## Evidence limits

These are constructed controls and source ports executed against distributed
CSL17. No upstream Rust suite was run, and no reproducible build from the
pinned commit is claimed. No real-chain, ledger acceptance or signing evidence
was acquired; matching CSL's bytes is not proof of acceptance on chain.
