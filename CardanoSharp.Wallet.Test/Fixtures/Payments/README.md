# Payment value controls (GH-150, ticket 02a)

These are derived synthetic payment controls executed with distributed CSL
17.0.0. They establish reference behavior for full payment values, fresh legacy
outputs, absent TTL and a coin edit. They are not public-chain transactions.

`regenerate-csl.cjs <absolute CSL17 nodejs package directory>` writes the three
CBOR files and `csl-execution.json`. The manifest records the package version,
WASM SHA-256, source commit, execution date, artifact/source digests and both
original-body hashes. Each `.body.cbor` contains exactly one complete body at
offset zero. There is no witness envelope or body extraction transformation.
The script constructs all payment fields through CSL's public API. Re-running
changes the execution timestamp; tests verify retained artifact/source digests.

The payment uses input transaction ID `00` repeated 32 times, index 0, fee
170000 and no TTL. Both outputs use the CHAIN-H14 address bytes. Output 0 has
2000000 lovelace (2000001 after editing), policies `11` and `22` repeated 28
times, and four asset names per policy: empty (7), `41` (42), `ff` (0),
`0000` (18446744073709551615). Output 1 has 3000000 lovelace. Caller insertion
order deliberately differs from CSL's sorted policy/asset-name order.

Source pin: Emurgo/cardano-serialization-lib
`6b4253814f1831fee06cda2718fd47174960ace1`. Retained unmodified files:

- `ReferenceSources/utils.rs`: Value equality, empty-map reduction and codec.
- `ReferenceSources/serialization-general.rs`: output and asset-map codecs.
- `ReferenceSources/general.rs`: named output test selectors reserved for 02b.
- `ReferenceSources/fakes.rs`: helpers for those deferred exact ports.
- `../Foundation/ReferenceSources/csl-lib.rs`: AssetName ordering, Assets and
  MultiAsset definitions.

The CSL notices are retained at `../Foundation/Notices/CSL-MIT.txt` and
`../Foundation/Notices/CSL-IOHK.txt` and apply to these source copies too.

Evidence states remain separate:

- Source inspection: the pinned files above, with digests in the manifest.
- Reference execution: the distributed CSL17 controls were executed locally.
  This does not establish a reproducible build from the pinned Rust commit.
- Upstream suites: no Rust suite or exact SRC-BODY/SRC-OUTPUT port was run here.
- Local v6 verification: `PaymentValueTests` exercises public seam A, including
  byte/hash goldens, structural equality, defensive copies and malformed values.
- Chain provenance: no new chain binding. Existing CHAIN-H14 remains an ADA
  legacy-output case; it proves no multiasset or map-output facet.
- Oracles/signing: no fee, key-11, ledger acceptance or witness-addition check
  was performed for these controls. They demonstrate codec behavior only.
- Acceptance: full ticket 02, map/datum-bearing outputs, exact named source
  ports, required chain bindings and applicable independent gates remain open
  with 02b and their owning later tickets.
