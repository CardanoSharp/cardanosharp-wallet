# Signing fixtures

Run from this directory with Node and an absolute path to the installed package.

```sh
node regenerate.cjs /path/to/node_modules/@emurgo/cardano-serialization-lib-nodejs
```

`execution.json` pins the sources, the executed CSL 17.0.0 WASM digest and the
SHA-256 of the generator, inputs and vectors. The entropy and private keys here
are public test data. Never fund them.

## Transaction signing

`SigningTests.FixedTransactionMatchesCsl` uses the exact inputs from
[fixed_tx.rs](../Foundation/ReferenceSources/fixed_tx.rs) at the CSL pin.
The retained file matches the Git blob at `rust/src/tests/protocol_types/fixed_tx.rs`.
See the [Emurgo](../Foundation/Notices/CSL-MIT.txt) and
[IOHK](../Foundation/Notices/CSL-IOHK.txt) notices.

| Rust selector | What the port checks |
| --- | --- |
| fixed_tx_add_signature | Two original witnesses plus two new signatures over the nonstandard body |
| fixed_tx_add_daedalus_boostrap_signature | Two legacy 96-byte keys and Byron attributes |
| fixed_tx_add_icarus_boostrap_signature | Two Icarus keys and Byron attributes |
| fixed_transaction_with_plutus_witnesses | Original ID, key 11, both signatures and the full witness map including script data |
| add_witnesses_to_tagged_tx, add_witnesses_to_untagged_tx | Both new witness fields follow the transaction's set tags |

CSL generates the expected transaction ID, witness counts and complete witness
bytes. Deterministic keys replace random keys and sizing stubs. The C# API
returns a new transaction. Both bootstrap paths use the same extended signing
operation on the supplied key and chain code. CSL's separate legacy and Icarus
entry points supply the expected bytes. No Byron key derivation is involved.
The Ddz address comes from CSL's `rust/src/legacy_address/address.rs`. The
second address uses protocol magic 1. Both test nonempty attributes. The
decoder checks tag 24, CRC32, the root, attributes and type, and rejects
trailing data. Base58 is the Byron text format.

Pallas `pallas-txbuilder/tests/build_conway.rs` supplies the preservation and
two-signer assertions. Two additional CSL 17 controls insert a vkey before
native scripts and add both witness types to a shuffled map. The rebuilt
map follows CSL field order (0, 1, 2, 3, 6, 7, 4, 5) with a definite length.
Signing copies existing field keys, untouched values and prior witness items
verbatim, even inside indefinite arrays. For a nonminimal key such as
`18 01`, CSL writes `01`. We retain `18 01` to preserve imported bytes.
The existing CSL envelope writer emits four items,
including for the three-item Shelley input. See the
[CHAIN-H14 manifest](../Foundation/chain-h14.manifest.json) for original
bytes, body boundaries, mainnet inclusion and provenance. A new test key
proves preservation only. The separate fresh transaction has a known
required signer and synthetic input. Its complete signed bytes match CSL.
Historical input ownership, bootstrap authorization, ledger execution and
script-data hash calculation remain unverified. Key 11 carries the imported
32-byte hash. Callers changing script data must supply the corresponding hash.

## Message signing

```csharp
var signed = tx.Sign(paymentKey).Sign(secondKey);
var data = SignDataUtility.SignData(address, payloadBytes, paymentKey);
bool valid = data.Verify(address, payloadBytes);
```

CIP-30 signs the original bytes. Mesh's
`packages/mesh-core-cst/src/message-signing/sign-data.ts` decodes hex into
bytes and places the address in the protected header. Use `Address.FromHex`
and decode payload hex before calling the byte overload. The result holds
hex strings for the COSE key and Sign1. For CIP-8 use
`SignCip8(address, payloadBytes, key, hashed: true)` and pass the same mode to
`Verify`. The flag is unprotected, so the caller selects the expected mode.
SignDataUtility hashes once before calling ICoseSigner in hashed mode.
Direct BuildCoseSign1 callers supply the prepared digest when hashed is true.
The parameterless v5 verifier can check an old signature with an empty address.
Use the address and payload overload for ownership and challenge checks.

- COSE-KEY ports `eddsa25519key` from Emurgo message-signing
  `rust/src/builders.rs` with 32 zero bytes.
- COSE-WALLET-LUCID and COSE-WALLET-ETERNL reuse the complete v5
  `CompatibleWithWebWallets` literals, checked against the pinned source.
  `CompatibleWithCIP30Verification` exercises both legacy helper modes.
- COSE-HEADERS, COSE-TAMPER and COSE-BINDING use the original protected bytes,
  empty external AAD and payment or reward credentials. Tests include an
  indefinite header, a changed stake component, a script claim and independent
  changes to the address, payload and signature.
- COSE-HASHED uses the BLAKE2b-224 digest of `Hello Cardano!`. Calling
  `COSESign1Builder.hash_payload()` twice in
  `@emurgo/cardano-message-signing-nodejs@1.1.0` returned the same digest
  both times. The package check is separate from inspection of the source pin.

The distributed CSL package generated transaction controls only. No upstream
Rust suites, live wallets, node or CLI ran. The wallet literals remain
regression evidence. The header and rejection cases are derived tests.
