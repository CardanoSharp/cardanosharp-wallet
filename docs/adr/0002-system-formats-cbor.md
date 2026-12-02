# Replace CardanoSharp.CBOR with System.Formats.Cbor

`CardanoSharp.CBOR` 0.1.0 is PeterO CBOR 4.4.2 from 2021 with a renamed namespace. Its object model normalises indefinite lengths, chunked byte strings, integer widths and map key order, and it can't return a decoded item's original bytes, so the round-trip design in ADR 0001 can't be built on it. We replace it with Microsoft's System.Formats.Cbor. Its `ReadEncodedValue`/`WriteEncodedValue` capture and splice exact bytes, it ships `netstandard2.0` and `net10.0` builds, and its reader/writer shape matches Pallas's `minicbor`, which we port from. The codec lives in a namespace inside `CardanoSharp.Wallet`. The library targets `netstandard2.0;net10.0`. Public model APIs expose no third-party CBOR types. Cardano encoding rules (int vs bignum, 64-byte `bounded_bytes` chunks, tag 258 sets) are owned by codec helpers ported from CSL and Pallas, not by callers.

## Considered options

- Fix the fork (rebase onto PeterO 4.5.5 and add raw-byte capture): rejected, because we'd be maintaining a general-purpose CBOR library.
- Dahomey.Cbor: rejected, because it can read exact bytes but has no way to write them back.
