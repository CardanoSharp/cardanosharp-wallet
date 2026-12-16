# Governance proposal and parameter-update fixtures

Controls for GH-150 tickets 11-15: body key 20, the seven governance actions,
Conway protocol-parameter updates and cost models. `GovernanceProposalTests`
and `ProtocolParameterUpdateTests` read `execution.json`.

## Regenerating

```
npm install @emurgo/cardano-serialization-lib-nodejs@17.0.0
node regenerate.cjs <path>/node_modules/@emurgo/cardano-serialization-lib-nodejs
```

The generator refuses any CSL version other than 17.0.0. It records the
package, WASM SHA-256, run date, source pins, every CSL output used by the
tests, and SHA-256 digests of `ReferenceSources`, `Notices` and itself.
`GovernanceArtifactsAndGeneratorMatchManifestDigests` checks those digests.

## Pins and reference sources

- CSL17: Emurgo/cardano-serialization-lib `6b4253814f1831fee06cda2718fd47174960ace1`.
- Ledger: IntersectMBO/cardano-ledger `eac9a8b9b21c07f33a5191bd4294648b2303fc40`.

Each file was taken with `git show <pin>:<path>` and is kept byte-for-byte (LF).

- `csl-serialization-proposals.rs` (`rust/src/tests/serialization/governance/proposals.rs`):
  action, proposal and proposal-set round trips, the two literal transactions, tag 258.
- `csl-protocol_types-proposals.rs` (`rust/src/tests/protocol_types/governance/proposals.rs`):
  setter/getter tests and proposal deduplication.
- `csl-serialization-protocol_param_update.rs`, `csl-protocol_types-protocol_param_update.rs`:
  parameter-update and threshold round trips and setters.
- `csl-plutus.rs` (`rust/src/tests/plutus.rs`): `test_cost_model`,
  `test_cost_model_roundtrip`, `test_language_roundtrip`.
- `csl-tx_builder_constants.rs` (`rust/src/builders/tx_builder_constants.rs`):
  `plutus_vasil_cost_models`. CSL's JS package does not export `TxBuilderConstants`,
  so the generator reads the V1 and V2 arrays from this file.
- `csl-fakes.rs` (`rust/src/tests/fakes.rs`): fake hashes, anchors, reward
  addresses, `fake_full_protocol_param_update`, thresholds and cost models.
- `ledger-conway.cddl` (`eras/conway/impl/cddl/data/conway.cddl`): Conway
  proposal, action, anchor and parameter-update domains.
- `ledger-CostModels.hs` (`libs/cardano-ledger-core/src/Cardano/Ledger/Plutus/CostModels.hs`):
  `Map Word8 [Int64]` storage, lenient and legacy decoders, initial parameter
  counts, `updateCostModels`.
- `ledger-CostModelsSpec.hs` (`eras/alonzo/impl/testlib/Test/Cardano/Ledger/Alonzo/Binary/CostModelsSpec.hs`):
  `validCostModelProp`, `underspecifiedCostModelProp`, `unknownCostModelProp`, `applyPPUpdates`.

`Notices` holds the CSL MIT and IOHK notices and the cardano-ledger Apache-2.0
licence and NOTICE, copied from the Foundation and Transactions fixtures.

## Source ports

Each port rebuilds the source's inputs through CSL17's JS API, records CSL's
bytes and decoded fields, and asserts that v6 decodes those bytes to the same
fields, re-encodes them unchanged, and builds the same bytes from its own
constructors.

- Actions: `hard_fork_initiation_action_ser_round_trip` (and `_with_action_id`),
  `new_committee_action_ser_round_trip` (and `_with_action_id`, `_with_empty`),
  `new_committee_action_setters_getters_test`, `new_constitution_action_ser_round_trip`
  (and `_with_action_id`), `constitution_with_script_hash_ser_round_trip`,
  `no_confidence_action_ser_round_trip` (and `_with_action_id`),
  `parameter_change_action_ser_round_trip` (and `_with_action_id`, `_with_script_hash`),
  `treasury_withdrawals_action_ser_round_trip` (and `_with_script_hash`),
  `treasury_withdrawals_setters_getters_test`, and the info action.
- Proposals: `voting_proposals_ser_round_trip`, `voting_proposal_round_trip_test`,
  `voting_proposals_set_always_should_be_with_tag`, `voting_proposals_deduplication_test`,
  `tx_with_voting_proposal_deser_test`, `tx_with_info_proposal_deser_test`. The two
  literal transactions are decoded with `Transaction.FromBytes`; their body hashes
  come from CSL's `FixedTransaction`.
- Parameter updates: `protocol_param_update_ser_round_trip`,
  `fake_full_protocol_param_update`, `pool_voting_thresholds_ser_round_trip`,
  `drep_voting_thresholds_ser_round_trip`.
- Cost models: `test_cost_model` (model bytes only), `test_cost_model_roundtrip`,
  `test_language_roundtrip`.
- Ledger properties (#176 rows): COST-VALID, COST-SHORT, COST-UNKNOWN and
  COST-UPDATE. A fixed 64-bit LCG stands in for QuickCheck's generated values,
  so each property runs on recorded cases instead of random ones: every known
  language at its initial count; counts 0, 1 and initial minus 1; unknown IDs 4,
  128 and 255; an original and update map with known and unknown IDs.

## Adaptations

- Conway subset: `protocol_param_update_ser_round_trip` and
  `fake_full_protocol_param_update` drop keys 12-14 (`d`, `extra_entropy`,
  `protocol_version`). Conway removed them, and v6 rejects them.
- Network 2: CSL's treasury tests build `RewardAddress::new(2, ...)`, header `e2`.
  The ports use network 0 for that address. `SourceTreasuryWithReservedNetworkBitsIsRejected`
  shows that v6 rejects the source form on decode and on construction.
- `test_cost_model` asserts the language-view encoding, which belongs to ticket 30
  (COST-LANGUAGE-VIEW). This port checks the model bytes and values only.
- The ledger cost-model properties decode at each era's protocol version. v6
  decodes Conway updates only, so the pre-9 assertions run on the standalone
  decoder `CostModels.FromBytes(bytes, 8)` and on `CheckProtocolVersion(8)` for the
  update's models. Pre-Conway updates as a whole belong to ticket 16.
- COST-SHORT under an update at protocol version 9 is a derived assertion; the
  ledger property checks only the standalone result there.

## Derived controls

These are synthetic inputs built for v6, not upstream cases.

- CSL ordering: 28 proposals across all seven actions, inserted in a scrambled
  order into `VotingProposalBuilder`, with one repeat. `ProposalProcedure.SortLikeCsl`
  matches `build()`'s order.
- Body key 20 set forms: tagged, untagged, indefinite, empty, duplicate and tag 259.
- Action, proposal and update wire variants (`actionVariants`, `updateVariants`,
  `proposalUpdateVariants`), each with CSL's outcome.
- First tests: `treasuryProposal`, `sparseMinFeeZero`, `thresholdOrder`,
  `executionGovernance` and `allThirty` bodies, each with a fee or anchor edit.
- `zeroes`: every Conway field set to its zero value (`0`, `0/1`, `[0, 0]`, an
  empty cost-model map), in a body with a fee edit.
- Anchor text: malformed UTF-8 in definite and chunked strings, an encoded
  surrogate, a valid chunked URL, a real U+FFFD, and the 128/129-byte boundary
  for both proposal and constitution anchors.
- COST-I64 (ID 255 with Int64 extremes), COST-EXTENDED (ID 255 with 300 values)
  and COST-EDIT (key 0 edited next to `{255: [-1, 0, 9223372036854775807]}`). CSL
  rejects language ID 255, so v6 alone checks these; the generator fails if CSL
  starts accepting them.

## Where v6 follows the ledger rather than CSL

The tests assert CSL's recorded outcome next to v6's.

- Update keys 12, 13 and 14 are rejected. CSL accepts them.
- Unit intervals need a positive denominator and numerator at most denominator
  (expansion, treasury growth, thresholds, quorum). Nonnegative intervals need a
  positive denominator. CSL checks neither.
- Rationals accept an untagged pair, as the ledger does from protocol version 9.
  CSL requires tag 30. v6 writes tag 30.
- A rational with more than two items is rejected. CSL reads the first two.
- Field widths follow the CDDL: `uint .size 2` for keys 4, 8, 23, 24 and 27;
  execution units up to Int64 maximum; governance-action index up to 65535.
  CSL uses 32-bit and 64-bit unsigned widths.
- A hard-fork major version is at most 12 (`major_protocol_version = 0 .. 12`),
  checked on decode and construction. CSL accepts 13. The minor version is any
  32-bit value.
- Committee epochs use the ledger's unsigned 64-bit domain. CSL rejects epochs
  above 32 bits.
- Reward accounts with reserved network bits (`e2`) are rejected, as in body
  key 5.
- Cost models: language IDs 0-255 with signed Int64 values are stored. IDs 0-3
  (PlutusV1-PlutusV4 at the ledger pin) are known; others are unknown and kept.
  CSL accepts only IDs 0-2.

v6 matches CSL on everything else these controls cover, including strict UTF-8
anchor text (malformed bytes are rejected, not replaced with U+FFFD), legacy
three-item parameter changes and two-item treasury withdrawals (re-encoded with
the policy slot), sorted withdrawals and committee members, deduplicated
members to remove, set tags, and duplicate map keys, which both reject.

Body key 20 keeps the order the caller or the wire gives, like CSL's
`VotingProposals`. CSL's builder order is opt-in through `ProposalProcedure.SortLikeCsl`.

## Ticket 15 coverage bindings

`execution.json`'s `coverage` section binds each stable ID `PPU-C-00` to
`PPU-C-33` to its key, its `ProtocolParamUpdate` property, and the fixture case
and test for each wire form: absent (`sparseMinFeeZero`, or `thresholdOrder` for
key 0), explicit zero (`zeroes`), nonzero (`protocol_param_update_ser_round_trip`)
and a rebuilt body edit (`allThirty`). `ConwayParameterCoverageBindingsAreComplete`
checks that every binding names a real test and a fixture whose field is absent
or present as stated. Every binding records `chainEvidence: none`; these are CSL
and synthetic controls, not chain fixtures, and the research matrix in the main
checkout is not updated by this PR.

## Evidence limits

- No upstream Rust or Haskell suite was run. The ledger properties are ported as
  recorded cases; QuickCheck's generators were not executed.
- No chain fixtures were acquired. Only the two CSL literal transactions came
  from outside this generator, and their chain provenance is unknown. Every other
  body is synthetic. "Matches CSL" here means CSL17's JS package produced the same
  bytes or fields; nothing here is proven on chain.
- Unknown cost-model storage makes no claim that such a language can execute.
- Signing is out of scope (ticket 37).
