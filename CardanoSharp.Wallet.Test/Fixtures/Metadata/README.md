# Transaction metadata and auxiliary data

Run `node regenerate.cjs <absolute CSL nodejs package directory>` with
`@emurgo/cardano-serialization-lib-nodejs@17.0.0`. The generator reads the
retained inputs and writes `execution.json`. It records the package and WASM
digest, source pins, SHA-256 for the generator, sources and notices, and CSL
outputs. Only the UTC run date should vary. `MetadataArtifactsAndGeneratorMatchManifestDigests`
checks the retained files offline.

## What the tests cover

- CSL [metadata tests](https://github.com/Emurgo/cardano-serialization-lib/blob/6b4253814f1831fee06cda2718fd47174960ace1/rust/src/tests/metadata.rs).
  `binary_encoding` uses 1,000 bytes, wrapping at 256. `ChunkedBytes` splits
  them into 64-byte strings and `DecodeChunkedBytes` joins them.
  The generator reads the literal inputs of `json_encoding_basic`,
  `json_encoding_detailed` and `json_encoding_detailed_complex_key`, removes
  formatting whitespace and runs CSL in both directions. Tests check typed
  keys, nested fields, CBOR and JSON. `metadatum_map_duplicate_keys` uses the
  original bytes. CSL accepts them and drops later matches. Following Pallas,
  v6 keeps every nested pair in order and looks up the first match. Duplicate
  top-level labels fail. DetailedSchema preserves repeated pairs too.
- `metadata_serialize`, `alonzo_metadata_round_trip` and
  `test_auxiliary_data_roundtrip` cover empty data, label 100, slot 20,
  forced tag 259 and label 42 with slot 1234556 and five Plutus combinations.
  The two [general.rs](https://github.com/Emurgo/cardano-serialization-lib/blob/6b4253814f1831fee06cda2718fd47174960ace1/rust/src/tests/general.rs)
  `*_no_dedup_on_auxdata` ports use the 1,2,1 sequences from CSL's fakes
  in `../Governance/ReferenceSources/csl-fakes.rs`. v6 uses the existing
  language-bearing PlutusScript list. Order within a language survives.
  CSL emits key 2 even if only V2 or V3 is present. A native list with
  metadata uses the two-item array. Absent metadata, a Plutus list (even
  empty), or PreferAlonzoFormat selects tag 259. Decoding that tag retains
  the preference. An empty metadata dictionary alone produces a bare map.
- [Pallas metadatum.rs](https://github.com/txpipe/pallas/blob/2b111ca808d259510856d180272a7641d60e9cd2/pallas-primitives/src/metadatum.rs)
  supplies the leaves, definite and indefinite strings, malformed cases,
  and deep list and map shapes. Historical long strings decode. Constructors
  enforce 64 bytes, including UTF-8 text. Rebuilt values use definite lengths.
  The whole auxiliary wrapper keeps original bytes. Deep tests exercise
  equal and unequal trees, malformed input, 16,382 levels in envelopes,
  the [16,384-node decode bound](https://github.com/txpipe/pallas/blob/2b111ca808d259510856d180272a7641d60e9cd2/pallas-codec/src/tree.rs)
  and 20,000 constructed levels on write. C# uses iterative CBOR traversal
  for comparison and hashing, without Rust's clone and drop operations.
  System.Formats.Cbor 11 gives metadata and its envelopes scoped depth
  options. Other readers retain their runtime default.
- Mesh [metadata.ts](https://github.com/MeshJS/mesh/blob/208f4a235f6f8e055544f43cf24f886591db3957/packages/mesh-core-cst/src/utils/metadata.ts)
  corroborates typed integers, strings, bytes, arrays and maps. Rust and Mesh
  sources were inspected. The executable reference is the distributed CSL WASM.
  Files in ReferenceSources come from `git show <pin>:<path>` with path
  separators flattened to hyphens. CSL and Pallas notices are in
  `../Foundation/Notices`, Mesh in `../Plutus/Notices`.

## Authoring and edits

```csharp
var edited = tx.AddMetadata(42, new { test = 148 });
var imported = tx.WithAuxiliaryData(AuxiliaryData.FromBytes(original));
var cleared = tx.WithAuxiliaryData(null);
```

The implicit int, long, ulong, string and byte[] conversions and object
serialization are CardanoSharp conveniences. Objects pass through Newtonsoft.Json
and then BasicConversions. Explicit typed text stays text. In BasicConversions,
integer-like keys become integers and valid 0x hex becomes bytes. Basic JSON
can lose key distinctions and rejects complex keys. Use DetailedSchema for
ordered pairs. JSON parsing and writing use System.Text.Json with a 128-level
limit. Integer tokens retain the full CBOR range, including negative values
below CSL JSON's signed 64-bit floor. NoConversions, text splitting and
CIP-specific helpers are outside these tickets.

WithAuxiliaryData and AddMetadata update body key 7. The low-level transaction
constructor preserves the supplied body even when the hash is missing or
inconsistent. Witness replacement preserves original auxiliary bytes.
The nonminimal bare map hash is independently reproducible with Python
`hashlib.blake2b(bytes.fromhex('bf18011802ff'), digest_size=32).hexdigest()`.
Body edits require fresh signatures.

## Evidence limits

Pallas identifies `test_data/shelley3.tx` as mainnet Shelley in
`successful_mainnet_shelley_tx_with_metadata`. The source is a four-item
representation. The manifest records the original hex file digest, body
slice (start inclusive, end exclusive), CSL FixedTransaction BLAKE2b-256
ID and auxiliary hash. The edit replaces label 1 and clears witnesses for
comparison to a fresh CSL envelope. Block inclusion and the original network
envelope remain unverified. The other authoring controls use an empty body
with zero fee for serialization only.

The 16,053-level singleton-list input derives from Pallas's Preview depth
test. Preview transaction `ede279c9cf7f9d4bb909f03ae06af5afedada6aaa9ca305c2cd6df3a4fd179e5`
was not retrieved. Allegra, tagged script lists, multiplicity and V3 still
need chain evidence. Witness replacement checks byte preservation. Real
signing awaits ticket 37.
