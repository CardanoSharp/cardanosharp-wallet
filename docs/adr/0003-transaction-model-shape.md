# Transaction model shape

The v6 model follows CSL's shape with the Conway CDDL's names: `Inputs`, `Outputs`, `Certificates`, `Withdrawals`, `AuxiliaryDataHash`, `ValidityIntervalStart`, `VotingProcedures`, `ProposalProcedures`, `CurrentTreasuryValue`, `Donation`, and so on for body keys 0–22. Values are immutable records with `init` properties and `IReadOnlyList`/`IReadOnlyDictionary` collections (netstandard2.0 gets an `IsExternalInit` polyfill). An optional field is `null` when absent, because Conway rejects most optional fields that are present but empty.

Original bytes live in a `KeepRaw<T>` wrapper that is the property's type (`Transaction.Body` is `KeepRaw<TransactionBody>`), following Pallas. Editing the inner value, through `ToBuilder()` or a record `with`, yields a new `T` with no wrapper bytes, so stale bytes can't survive an edit. An implicit conversion from `KeepRaw<T>` to `T` keeps reads short.

Certificates are a closed hierarchy: an abstract `Certificate` record with one sealed record per CDDL tag (0–4, 7–18), each holding only its own fields. Credentials, DReps, voters and gov actions are modelled the same way. Hashes and keys use a `Bytes` value type with value equality instead of `byte[]`, so dictionaries keyed by reward account, policy id or voter look up correctly. Redeemers are always a map from `RedeemerKey(Tag, Index)` to data and ex units, whichever wire form they were decoded from; `KeepRaw` keeps the wire form for the script data hash.

The prototype on the `prototype/core-tx-model-shape` branch decodes five mainnet vectors into this model (DRep and committee votes, a Plutus V3 treasury-withdrawal proposal with a map-form Propose redeemer, a vote delegation, and a Babbage-era registration) and re-serializes each to identical bytes and the same tx hash.

## Considered options

- Original bytes inside each model type (`tx.Body.Fee` with no `.Value`): rejected. On the proposal vector, a record `with { Fee = 1 }` kept the original bytes and reported the old tx id. Guarding against that needs a hand-written copy constructor on every hashed type, and a field missing from it is lost silently.
- One `Certificate` class with a `Kind` enum and nullable fields, as in v5: rejected, because combinations that make no sense compile and only fail when the certificate is encoded.
