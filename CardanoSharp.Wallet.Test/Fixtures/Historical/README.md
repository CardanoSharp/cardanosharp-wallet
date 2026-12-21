# Historical updates and certificates

Use `Transaction.FromBytes(bytes, LedgerEra.Mary)` or the corresponding TransactionBody overload to check update and certificate forms. Pass the era to ToBytes after editing. The original KeepRaw wrapper preserves the exact encoding. The default overloads remain era agnostic. The era checks cover the update and certificate inventory only. Fresh bodies still use the shared set writer (tag 258). They carry no guarantee of historical ledger admission.

Key 6 holds a genesis hash map and the existing CSL uint32 epoch. Key 13 distinguishes absence, neutral nonce and a 32-byte hash. Key 14 is a single major/minor pair. The era-specific read and write paths enforce the pinned CDDL major limits. Key 15 accepts an explicit zero through uint64 max. GetUtxoCost reports key 17 as coins per word in Alonzo and coins per byte in Babbage. It leaves the number unchanged. Active parameter conversion is separate.

## Offline controls

Run `node regenerate.cjs <absolute-path-to-CSL-nodejs-17.0.0>`. The execution manifest records pins, package and source digests. The tests replay it offline.

* SRC-CERT-HIST uses the Certificates sources and fake hashes. The ports of genesis_key_delegation_ser_round_trip, move_instantaneous_reward_to_pot_ser_round_trip and move_instantaneous_reward_to_stake_creds_ser_round_trip compare the enclosing certificate bytes and reconstruct the typed values. The last Rust test shadows the first map, leaving only key 2 and delta 1200. A derived negative delta exercises the full CBOR integer range.
* SRC-PPU uses the Governance controls for protocol_param_update_ser_round_trip and fake_full_protocol_param_update. The generator restores d, neutral extra entropy and version 1.2 from the pinned Rust inputs, drops keys 25 and up and applies the five era inventories. It runs CSL before and after setting minfee_a to zero. Shared cost-model payloads exercise preservation, including languages outside a given era. These splits check update keys and values only.
* SRC-LEDGER-KEY15 transcribes the 17 tokens and values from golden_serialize_pparams_update_all in Encoding.hs (lines 586-661), including version 0.1, Coin 121 and pool cost 987. The five CDDL files come from eras/<era>/impl/cddl/data at the ledger pin. Encoding.hs comes from eras/shelley/test-suite/test/Test/Cardano/Ledger/Shelley/Serialisation/Golden. The ledger license accompanies them.
* SRC-CSL6-KEY15 follows the optional Coin field in rust/src/lib.rs and rust/src/serialization.rs at the historicalSourceOnly pin. The old source was inspected only. It omits key 16 and uses a version collection. The ledger supplies both shapes here. CSL 17 omits key 15. The port checks duplicate rejection, indefinite input, explicit zero, maximum coin and an unrelated fee edit. Historical CSL licensing remains unqualified. No CSL6 code is vendored.

## Mainnet evidence

The chain rows in execution.json are the H12, H13 and H14 manifests. Prior Koios tx_info and tx_cbor checks on 2026-12-02 recorded block, slot, transaction ID and complete envelope SHA-256. Response artifacts for H12 and H13 are unavailable. H12 falls in Allegra (inclusion epoch 241, target epoch 242), H13 in Mary (epoch 258), and H14 in Shelley (epoch 235). Mainnet Allegra starts at epoch 236, Mary at 251 and Alonzo at 290. The block envelope tags 3 and 4 agree with the first two assignments.

For H12 and H13, hex-decode the pinned local Pallas block text, then concatenate 83, bodyRange, witnessRange and f6. Both ranges use half-open byte offsets for transaction index 6. The reconstructed transactions match the prior full digests. H14 reuses Foundation's envelope and manifest. See Foundation/Notices for Pallas and CSL notices. CSL FixedTransaction checks the original IDs, emits the update bytes and adds a fresh zero-seed witness. The v6 tests compare original slices, typed proposals, fresh updates, fee edits, historical fee size and signed witness bytes. The seed tests interoperability only.

Chain evidence covers keys 12, 13 and 14. Key 15, the missing Preview CBOR, other candidate blocks, historical certificates, independent fee and CLI oracles and ledger admission remain open. No new chain retrieval, upstream Rust or Haskell suite, or Pallas execution took place.
