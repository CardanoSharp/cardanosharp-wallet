# PROTOTYPE: core transaction model shape

Throwaway code that answered [Core transaction model shape](https://github.com/CardanoSharp/cardanosharp-wallet/issues/158) on the map [Wayfinder: Conway-complete v6](https://github.com/CardanoSharp/cardanosharp-wallet/issues/150). The decision it produced is `docs/adr/0003-transaction-model-shape.md`. This folder belongs on the `prototype/core-tx-model-shape` branch, not on main.

Run: `dotnet run --project prototypes/TxModelShape`

- `vectors/`: five mainnet transactions from Koios `/tx_cbor`, fetched 2026-12-02, plus `unsigned-indefinite-plutus-data-shelley-aux.json`, taken from the abandoned `aux-data-update` branch's `DeserializeRandomBody` test. That one was never submitted, so its hash is computed rather than confirmed on chain.
- `Model.cs`, `Certificates.cs`, `Primitives.cs`: the candidate v6 model (variant A for certificates and `KeepRaw`).
- `VariantB.cs`, `FlatCertificate` in `Certificates.cs`: the rejected variants, kept so the comparison can be rerun.
- `Decoder.cs`, `Encoder.cs`, `Builders.cs`: just enough to decode, round-trip and edit. Encoding a newly built body is not implemented.
