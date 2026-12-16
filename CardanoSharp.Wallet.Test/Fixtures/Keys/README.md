# Keys, addresses and governance identifiers (GH-150, tickets 05 and 06)

Run `node regenerate.cjs <absolute CSL17 nodejs package directory>` to execute
the distributed `@emurgo/cardano-serialization-lib-nodejs` 17.0.0 controls.
`execution.json` records the WASM digest, source pins, date, CSL's outputs and
SHA-256 digests of the generator and every file in `ReferenceSources/` and
`Notices/`. Re-running changes only `runDate`. The generator throws if CSL
disagrees with any literal it checks.

Source pins:

- CSL17: Emurgo/cardano-serialization-lib `6b4253814f1831fee06cda2718fd47174960ace1`
- CIPs: cardano-foundation/CIPs `6424b4fd8c76e61b78feb303182a7aa61453e78d`
- API129: IntersectMBO/cardano-api `970abf91912c4d1c0f286ae8f6b19056afb64799`
- cardano-keys: IntersectMBO/cardano-keys tag `cardano-keys-11.0.0.0`
  (`0250d3608196116e3ab935a783267026c1ec090f`), the `^>=11.0` dependency that
  cardano-api's cabal file names at its pin

Retained unmodified files in `ReferenceSources/`:

- `csl-tests-address.rs`, `csl-tests-crypto.rs`: CSL17 `rust/src/tests/address.rs`
  and `crypto.rs`. Notices: `../Foundation/Notices/CSL-MIT.txt`, `CSL-IOHK.txt`.
- `cip-0105-test-vectors.md`, `cip-0105-test-vector-{1..4}.md`, `cip-0129-README.md`.
  Notice: `Notices/CIPs-CC-BY-4.0.txt`.
- `cardano-api-test-Cip129.hs`, `cardano-api-Serialise-Cip129.hs`,
  `cardano-api-Orphans-Serialisation.hs`. Notices: `Notices/cardano-api-LICENSE.txt`, `cardano-api-NOTICE.txt`.
- `cardano-keys-Serialise-Raw.hs`: the `Word16` raw-bytes instance.
  Notices: `Notices/cardano-keys-LICENSE.txt`, `cardano-keys-NOTICE.txt`.

## Ticket 05 ports in `KeyAddressConformanceTests`

- `base_serialize_consistency`, `ptr_serialize_consistency`,
  `enterprise_serialize_consistency`, `reward_serialize_consistency`: CSL's
  bytes decode through `Address.FromHex`/`FromBech32` to the same bytes and the
  header network nibble. v5 has no pointer or arbitrary-network construction, so
  CSL builds the bytes and v6 decodes them. CSL's in-memory network IDs 25 and 64
  do not fit the 4-bit header; the decoded nibbles (9, 0) are asserted.
- `bip32_12_base`, `bip32_24_base_multisig_hd_derivation`: exact bech32 literals
  from the CSL test, plus each derived public key, chain code and key hash.
  `bip32_12_reward` (not named by the ticket) is ported for the reward header.
- `bip32_15_byron`: the derived key at `m/44'/1815'/0'/0/0` matches CSL. The
  Icarus base58 address is checked only by CSL in the generator: v5 has no Byron
  address type, and new Byron features are outside the map.
  `Address.FromBytes` rejects Byron bytes with an explicit "not supported" error.
- `malformed_addres_deserialisation_errors`: the literal bech32 is rejected.
  Fourteen byte-level malformations (wrong lengths per header, pointer trailing,
  truncated or unterminated varints, header types 9, A, D, empty, and CSL's
  `fake_malformed_address`) are rejected by both CSL and v6.
- `addresses_network_id`: base 1, pointer 2, enterprise 3, reward 4, with
  CSL's bech32 (`addr`/`stake`, `_test` only for network 0). The Byron case is
  checked only in the generator; `MalformedAddress` maps to rejection.
- `xprv_128_test`, `chaincode_gen`: exact literals. CSL's `from_128_xprv`
  ignores the embedded public key (recorded as `mismatchedPublicKeyAccepted`);
  v6 does the same.
- `private_key_from_bech32`: CSL generates random keys; the port uses a fixed
  32-byte key (`07` repeated) and a derived 64-byte key, with CSL's
  `ed25519_sk`/`ed25519e_sk` strings. `qwe` is rejected.
- CIP-19 vectors (ported earlier in `AddressPrefixRegressionTests`): all 20 are
  read by CSL here, and v6 matches CSL's bytes and network IDs.
- Mnemonic lengths 9-24: generated and restored for every supported length.
  Fixed literals cover 12 words (CSL `root_key_12`), 15 words (CSL
  `root_key_15`) and 24 words (CIP-105 vectors 3-4). 9, 18 and 21 words have no
  pinned literal; they are checked by generate/restore round trip only.
- Derivation forms: the fluent node API, string paths and public-key soft
  derivation from an account key, for purposes 44, 1852 and 1854. Purpose 1855
  has no pinned vector here.

Behaviour fixed while porting: `PrivateKey.GetPublicKey` treated a 32-byte
seed as an already expanded scalar, so its public key disagreed with CSL and
with `Sign`. It now derives the key from the seed.

## Ticket 06 ports in `GovernanceKeyTests`

- CIP-105 vectors 1-4 are read at test time from the retained files. For each
  of DRep (role 3), committee cold (4) and committee hot (5): signing,
  verification, extended and key-hash bytes and bech32, CIP-129 key and script
  IDs, and legacy key and script IDs. All four vectors were inspected and match
  v6. In the generator, CSL also reproduces vectors 1-2 by derivation, and the
  native-script hashes and legacy/`_vkh` bech32 strings of all four. CSL has no
  BIP-39 word list, so it does not derive vectors 3-4.
- `prop_decode_cip129`: all six credential and both action samples (the
  action samples decode; v6 writes them back with a two-byte index). The
  property-based `prop_roundtrip_cip129` is ported as round trips over the CIP-105
  identifiers and the index boundaries 0, 255, 256 and 65535; no generator of
  arbitrary credentials was ported.

Governance action index width: CIP-129's examples write the index as one byte.
cardano-api reads 1 or 2 bytes as a `Word16` and writes 2 bytes big-endian
(`cardano-keys-Serialise-Raw.hs`, `word16BE`). v6 follows cardano-api: it
always writes two bytes, so index 17 is `0011`, and it reads both widths, so
the CIP-129 example strings decode to the same IDs but re-encode in the
two-byte form. Empty and 3-byte indexes are rejected, as cardano-api rejects
them. This rests on source inspection; no cardano-api code was executed.

The 28-byte (legacy CIP-105) versus 29-byte (CIP-129) dispatch is the spec's
accepted inference; neither CIP states it. `FromCip129Bech32` and
`FromLegacyBech32` each accept one form, and `FromBech32` dispatches by length.

## Evidence limits

These are constructed reference vectors and source ports. Distributed CSL17
was executed; no upstream Rust or Haskell suite was run, and no reproducible
build from a pinned commit is claimed. CIP-129 has no CSL oracle. No chain,
ledger or signing evidence was acquired.
