# Plutus data, scripts and redeemers (GH-150, tickets 19, 21 and 23)

Run `node regenerate.cjs <absolute CSL17 nodejs package directory>` to execute
the distributed `@emurgo/cardano-serialization-lib-nodejs` 17.0.0 controls.
`execution.json` records the WASM digest, source pins, generator digest, date,
expected bytes and hashes, CSL's outcome for every wire variant, and SHA-256
digests of the retained sources and notices. Re-running changes only
`runDate`. `PlutusDataCodecTests.PlutusArtifactsAndGeneratorMatchManifestDigests`
checks the digests.

Source pins: Emurgo/cardano-serialization-lib
`6b4253814f1831fee06cda2718fd47174960ace1`; txpipe/pallas
`2b111ca808d259510856d180272a7641d60e9cd2`; MeshJS/mesh
`208f4a235f6f8e055544f43cf24f886591db3957`; IntersectMBO/cardano-ledger
`eac9a8b9b21c07f33a5191bd4294648b2303fc40`. Retained unmodified files in
`ReferenceSources/`, taken with `git show <pin>:<path>` (CSL files keep their
upstream CRLF line endings):

- `csl-*`: CSL Plutus data, big integers, Plutus and native scripts, script
  references, redeemers, execution units, the witness set and the tests ported
  below (`tests-plutus.rs`, `tests-serialization-general.rs`,
  `tests-utils.rs`). `csl-utils.rs` holds `hash_plutus_data`.
- `pallas-primitives-plutus_data.rs`, `pallas-primitives-conway-model.rs`:
  Pallas Plutus data, the Conway witness set (`KeepRaw` native scripts and
  datums, list or map redeemers with a `u32` index).
- `pallas-primitives-alonzo-model.rs`: Pallas native scripts, with an `i64`
  `n of k` threshold (line 339).
- `pallas-traverse-hashes.rs`: `OriginalHash` for `KeepRaw<NativeScript>`
  hashes the raw bytes (line 76).
- `ledger-conway.cddl`: Conway grammar for `plutus_data`, `native_script`,
  `script_ref`, `redeemers` and `ex_units`, and the script data hash comment.
- `ledger-core-Core.hs`: `hashScript` hashes `scriptPrefixTag <> originalBytes`
  (line 612).
- `mesh-data-mesh-primitives.ts`, `mesh-data-mesh-aliases.ts`: Mesh `mBool`,
  `mSome` and `mNone`.

Notices: Mesh in `Notices/`; CSL and Pallas in `../Foundation/Notices/`;
cardano-ledger in `../Transactions/Notices/`.

## Source ports

Each port reruns the CSL test's inputs through distributed CSL17 and asserts
v6 against the executed bytes.

- `tests-plutus.rs`: `plutus_constr_data`,
  `plutus_list_serialization_cli_compatibility` (including both witness
  sets), the literals in `bigint_serialization` and `int_full_range`,
  `test_plutus_script_hash` and `test_plutus_script_version`.
  The long `test_plutus_script_hash` literal is read from the retained file
  by `literal()`, not copied. Its V1 hash equals the script hash of
  `addr1w896t6qnpsjs32xhw8jl3kw34pqz69kgd72l8hqw83w0k3qahx2sv`, which the
  generator checks.
- `tests-serialization-general.rs`: `native_scripts_roundtrip`,
  `test_script_ref_roundtrip`,
  `tx_output_deser_post_alonzo_with_plutus_script_and_datum`,
  `tx_output_deser_post_alonzo_with_native_script_and_data_hash`,
  `utxo_json_round_trip_keeps_a_v3_reference_script`,
  `redeemers_default_array_round_trip`, `redeemers_array_round_trip`,
  `redeemers_map_round_trip`, `redeemers_map_array_round_trip` (covered by
  the array and map ports together) and `redeemers_map_deserialization`.

Adaptations: CSL's JSON round trips are replaced by byte round trips, because
v6 has no JSON form. `TransactionOutputs` lists are checked one output at a
time inside a body. The UTxO port asserts the output's V3 language and hash;
`TransactionUnspentOutput` has no v6 counterpart yet.

## Decisions

- **Original bytes per Plutus data node.** Each decoded `PlutusData` node keeps
  its own bytes, as CSL's `PlutusData.original_bytes`
  (`csl-protocol_types-plutus-plutus_data.rs` line 303) does, and the datum
  hash is BLAKE2b-256 of those bytes (`hash_plutus_data`, `csl-utils.rs` line
  662). A rebuilt node uses CSL's fresh encoding. Equality ignores the
  original bytes, so two equal values can hash differently
  (`EquivalentDatumFormsKeepDistinctHashes`). ADR 0009 says originals are kept
  "through KeepRaw"; v6 keeps them inside the node instead, so
  `PlutusData.FromBytes` returns the value and every child keeps its bytes
  after a parent is rebuilt.
- **Map grouping order corrects ADR 0009.** Executed CSL17 regroups a decoded
  map with repeated keys by moving the key to the back on each repeat:
  `(A,1),(B,2),(A,3)` rebuilds as `(B,2),(A,1),(A,3)`. ADR 0009 inferred
  first-occurrence order; the `maps` controls in `execution.json` show the
  executed order, and v6 follows it. The group keeps its first key, so the
  rebuild writes the first key's bytes once per value
  (`a301010202180103` rebuilds as `a3020201010103`).
- **Map keys group the way CSL's `LinkedHashMap` does.** CSL's `PlutusData`
  equality ignores encoding, but `PlutusList` hashes its `definite_encoding`
  flag (`csl-protocol_types-plutus-plutus_data.rs` lines 890-895), so a
  definite and an indefinite list are different keys, including lists nested
  in a key and a constructor's field list. Integer forms, byte-string
  chunking, constructor tag forms and map encodings group by value. v6 uses
  the same identity when grouping and when checking `PlutusMap` keys; a freshly
  built list matches neither decoded form, as CSL's `None` flag does
  (`MapKeysGroupByValueAndListEncodingLikeCsl`, `maps.keyIdentity`).
- **Native scripts hash their original bytes,** as the ledger (`hashScript`)
  and Pallas (`OriginalHash`) do. CSL hashes its re-encoding, so an
  indefinite or non-minimal native script gets a different hash in CSL
  (`NativeScriptsKeepTheirBytesAndHashThemLikeTheLedger`).
- **Script references are kept verbatim; trailing bytes inside tag 24 are
  rejected.** These are the two 02b2 departures settled on 2026-12-16
  (ticket-drafts index, item 5). CSL re-encodes an indefinite script
  reference and drops trailing bytes inside tag 24 (`scriptRefs` controls).
- **Witness-set fields 0-7 decode tolerantly** (decision 2026-12-16, item 1):
  optional tag 258, other tags rejected, empty accepted, later duplicates
  dropped from the model, the original bytes kept. Native scripts are
  deduplicated by script hash, Plutus scripts by language and bytes, datums
  by datum hash (so `01` and `1801` are both kept). Fresh output writes no
  empty field and orders Plutus scripts V1, V2, V3 under keys 3, 6, 7.
- **Witness datums (key 4) keep their field bytes** until the list is
  replaced. CSL re-encodes the list with tag 258; Pallas keeps the field as
  `KeepRaw` and the ledger hashes "exactly the data present in the transaction
  witness set" (`ledger-conway.cddl` script data hash comment).
- **Redeemers (key 5)** keep their list or map container bytes until a new
  `Redeemers` value is built; fresh output is a definite CSL map in entry
  order. Empty containers are accepted (decision item 1). Tag 258 is rejected,
  because key 5 is not a set in CSL, Pallas or the CDDL and none of them
  accepts a tag. A repeated key takes the last data and execution units, in
  the position of its first entry, as the ledger does before protocol version
  12: both containers go through `Map.fromList`
  (`../Transactions/ReferenceSources/ledger-Alonzo-TxWits.hs` lines 566-612,
  "a duplicate key overwrites the earlier entry"). Pallas's map form also
  keeps the last; CSL keeps every entry. From protocol version 12 the ledger
  rejects duplicates, the list form and empty redeemers; that is validation,
  not decoding.
- **Bool and option helpers** follow Mesh: `Bool(false)` is constructor 0,
  `Bool(true)` constructor 1, `Some(x)` constructor 0 with one field, `None()`
  constructor 1 with none.

## Where v6 follows the ledger rather than CSL

CSL17 accepts these on decode; v6 rejects them because the Conway grammar does.
Each case records CSL's outcome in `execution.json`, and the tests assert it.

- Plutus data: tag 102 with three items (CSL truncates), a tag-258 list as
  datum, tag 258 on constructor fields.
- Native scripts: a tag-258 list in `all`/`any`/`n of k`, a pubkey entry with
  a third item.
- Redeemers: an index above `uint .size 4` (Pallas also uses `u32`; CSL uses
  u64), a list entry with five items or a map value with three (CSL
  truncates), execution units above Int64.
- Script references: trailing bytes inside tag 24 (see Decisions).

The other way round, CSL17 rejects `n of k` thresholds outside u32, including
negative ones, while the CDDL (`n : int64`) and Pallas (`i64`) accept the
whole Int64 range. v6 reads and writes the threshold as a `long`
(`ThresholdsCoverTheLedgerInt64RangeThatCslRejects`).

## Evidence limits

"Matches CSL" and "proven on chain" are kept apart.

- Matches CSL: every control and source port above, executed against
  distributed CSL17. No upstream Rust suite was run, and no reproducible
  build from the pinned commit is claimed. Pallas, Mesh and ledger sources
  were inspected, not executed.
- Not proven on chain: no Plutus data, script, script reference or redeemer
  chain fixture is imported. Each redeemer purpose and container form, V3
  references, and native-script hashes of non-canonical encodings still need
  chain bindings. Acquiring chain fixtures is outside this work order.
- No script evaluation, script data hash (ticket 30) or signing check ran.

## Ticket 20

PlutusData.FromJson and ToJson default to DetailedSchema. The generator extracts the three plutus_datum_from_json_{basic,detailed_duplicated_keys,detailed} inputs from csl-tests-plutus.rs and runs CSL 17 on them. Tests compare complete CBOR and JSON and repeat the conversion. Detailed map entries keep repeated values. Both modes accept arbitrary precision integers. JSON describes the data, so decoding it builds fresh CBOR and can change the datum hash. Keep the original bytes for ledger use. The ticket 19 output rebuild is a constructed transaction.

BasicConversions uses UTF-8 or 0x hex and sorted object names. CSL accepts signed decimal keys with underscores after the first digit. For example, 1_2 gives integer 12 and a trailing NUL makes a key bytes. When integer and byte keys produce the same JSON name, each value must be valid before the last one wins. UTF-8 keys can collide with integer names, repeated object names resolve to the last value, and a constructor reads back as a map. Use DetailedSchema for complex or repeated keys. FromText requires an encoding.

The eight address controls use CSL from_address and as_address with constructed mainnet addresses. Supply the network id on read. Reward and Byron addresses lack a payment credential. Constructor and field counts are strict. Bool false/true (0/1), Some (0 with a field) and None (1 empty) assertions derive from the pinned Mesh primitives and aliases. These checks establish library behavior only.
