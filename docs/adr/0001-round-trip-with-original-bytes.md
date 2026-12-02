# Round-trip decoded transactions with original bytes

The ledger hashes the bytes it receives, and Conway allows several encodings of the same value (tag 258 optional, indefinite or definite lengths, array or map redeemers), so re-encoding a decoded transaction can change its hash. We port Pallas's `KeepRaw<T>`: the body, witness set, auxiliary data, and each datum, redeemer set, native script and Plutus data item keep their original bytes, and hashing and re-serializing use those bytes when present. Decoded values are read-only. Editing goes through a builder (`ToBuilder()`), which drops the original bytes of whatever it changes. Newly built items are encoded the way CSL encodes them, so CSL's vectors are valid expected outputs. Adding witnesses re-encodes only the witness set and leaves the body and aux data bytes untouched.

## Considered options

- CSL's approach (re-encode by default, keep raw bytes only in `FixedTransaction`): rejected, because round-tripping would then hold only for the top-level pieces, and datum, script and script data hashes could still drift.
- Mutable models whose setters clear the stored bytes: rejected, because C# can't stop a nested edit from leaving a parent's bytes stale. Immutability gives the same guarantee that Rust's ownership rules give Pallas.
