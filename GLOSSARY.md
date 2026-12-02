# CardanoSharp.Wallet

A .NET library for doing Cardano wallet and transaction work offline: keys, addresses, building, serializing and signing transactions.

## Language

**Era**:
A period of Cardano ledger rules between hard forks (Byron, Shelley, Allegra, Mary, Alonzo, Babbage, Conway). Each era may add transaction fields and encodings while still accepting older ones.

**Conway-complete**:
Able to build, serialize, deserialize, hash, fee-calculate and sign every transaction the Conway ledger accepts, including features introduced in earlier eras.
_Avoid_: fully supported, up to date

**Real-chain vector**:
The CBOR of a transaction taken from mainnet or a public testnet, used as a test case. It passes when the library deserializes it, re-serializes it to identical bytes, and computes the same transaction hash.

**Original bytes**:
The exact CBOR a value was decoded from, kept so that re-serializing and hashing reproduce it.
_Avoid_: raw bytes, preserved encoding

**Reference library**:
An existing Cardano library whose implementation of a feature is ported, along with its tests and vectors, instead of designing the feature from scratch.
