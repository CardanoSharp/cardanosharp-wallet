# GH-150 certificates and votes (07–10)

Run `dotnet test -c Release --filter FullyQualifiedName~CertificateVoteTests` offline.
To refresh the controls, install `@emurgo/cardano-serialization-lib-nodejs@17.0.0`
in a scratch directory and run `node regenerate.cjs <absolute-package-directory>`.
The generator records the distributed WASM digest, pins, artifact digests, original
body boundaries (zero-based, exclusive end), BLAKE2b-256 IDs and fee controls in
`execution.json`. The tests verify the generator and input digests. This is a
JS package execution and a C# port of CBOR assertions. The Rust and Haskell
suites, JSON round trips and builder witness execution were outside this run.

## Inputs and assertions

Source files under `ReferenceSources` retain the bytes from `git show <pin>:<path>`.
Commit IDs are in the manifest. CSL and IOHK notices and the Pallas Apache
license accompany the inputs.

* Emurgo/cardano-serialization-lib, under `rust/src/`. `certificates.rs` comes
  from `tests/serialization/certificates.rs`, `sets.rs` from
  `tests/protocol_types/certificates.rs`, `common.rs` from
  `tests/serialization/governance/common.rs` and `fakes.rs` from `tests/fakes.rs`.
  The generator translates the fake hash functions. All synthetic controls
  wrap the selected inputs in a body with empty inputs and outputs and fee 1,
  then fee 2. They exercise serialization only.
* **stake** ports the ten registration, deregistration and delegation
  `*_ser_round_trip` cases, including both with-coin variants. The script,
  always-abstain and always-no-confidence targets and explicit zero are
  additional cases. **collection** ports `certificates_collection_ser_round_trip`.
  **duplicate** ports the 1, 2, 1 registration sequence from
  `certificates_deduplication_test`. CSL collection insertion keeps the first
  occurrence. Body key 4 and pool owners accept an optional tag 258, empty
  collections and later duplicates. Other tags fail. A fresh body omits empty
  certificates and tags nonempty ones. A fresh pool tags its owners, even when empty.
* **committee** ports all three cold resignations, hot authorization,
  DRep registration and update with and without an anchor, and deregistration.
  Deposits and refunds are explicit. Script combinations and malformed anchors
  are derived tests. **pool** ports registration with three relays and retirement.
  DNS names and metadata URLs have a 128-byte UTF-8 ceiling. Port, missing
  metadata, padding, length boundaries and IPv6 word order are derived.
* **single** and **multiple** use the exact inputs of
  `voting_procedures_single_item_ser_round_trip` and
  `voting_procedures_muiltiple_items_ser_round_trip`. **mixed** combines the
  five voter and three vote-kind cases with additional actions and replacement.
  The source paths are `protocol_types/governance/{voter,voting_procedures}.rs`
  and `builders/voting_builder.rs`. CSL uses nested ordered maps. The package
  emitted voter tags 1, 0, 3, 2, 4, then hash within kind, then transaction ID
  and numeric action index. Insertion replaces a vote including its anchor.
  Mesh's `packages/mesh-transaction/src/tx-builder/parts/governance.ts` rejects
  repeated actions at the helper layer. This API follows CSL insertion and
  rejects duplicate wire keys and empty maps on decode. CSL's builder uses
  `or_insert` for the first voter witness. Ticket 34 owns witness handling.
* `vote.hex` extracts the literal from `tx_with_vote_deser_test` in `common.rs`.
  The test checks the full envelope and one DRep key, action and Yes vote.
  Network, inclusion and origin are unknown.
* `mary2.tx` is txpipe/pallas `test_data/mary2.tx`. Its mainnet Mary label and
  ID come from `successful_mainnet_mary_tx_with_pool_reg` in
  `pallas-validate/tests/shelley_ma.rs`. The IPv4 is `c22614bb`, port 3001.
  The four JSON inputs come from this repository at the prototype pin under
  `prototypes/TxModelShape/vectors/`. They report Koios mainnet /tx_cbor.
  Era labels follow the candidate names and features. Tests compare the
  registration and delegation credentials, voter hashes, action IDs and votes.
  Each raw body hash matches the supplied ID.
* **rebuilt** uses CSL setters with fee increased by one. **edited** is a
  derived control for retained children. Mary keeps the untagged owners and
  the CSL vote literal keeps its map output. The generator restores those
  two original forms before hashing. Other envelopes use CSL bytes directly.

## Wire choices and limits

Pass four IPv4 bytes or sixteen IPv6 bytes directly. The ledger writes IPv6
as four little-endian 32-bit words (`cardano-ledger`,
`libs/cardano-ledger-binary/src/Cardano/Ledger/Binary/Encoding/Encoder.hs`,
`putWord32le`). For example, 2001:db8::1 uses
`b80d0120 00000000 00000000 01000000`. Pallas accepts historical trailing
padding as bytes (`pallas-primitives/src/lib.rs`). The typed view uses the
address prefix. KeepRaw retains the full certificate until it is replaced.
Short addresses fail. The tests construct the word-order vector locally.

No independent block or inclusion proof accompanies the candidates. No new
chain data was acquired. IPv6, DNS names over 64 bytes, governance certificates
and many credential combinations still lack chain evidence. No evaluation,
deposit defaults or signing was tested (tickets 34, 33 and 37 respectively).
Historical tags 5 and 6 are unsupported. Body key 6 retains only the existing
historical protocol-version subset. Ticket 16 owns broader historical support.
