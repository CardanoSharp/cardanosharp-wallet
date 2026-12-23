# Migrating from CardanoSharp.Wallet v5 to v6

Start with the transaction you have. If you already have its bytes, import them. If you know every field, assemble it. If the wallet needs to choose inputs, pay fees or make change, call `Complete(ctx)` before signing. This is a breaking major release in the same package. The obsolete forwards have no scheduled removal date.

## One payment, two ways

Both paths use the public test inputs in [Complete/vectors.json](../../CardanoSharp.Wallet.Test/Fixtures/Complete/vectors.json). The input at index zero holds 10 ADA. We deliberately set an exact fee of 1 ADA so the remaining 9 ADA are easy to see. These values illustrate the API.

```csharp
using CardanoSharp.Wallet.Cbor;
using V5 = CardanoSharp.Wallet.TransactionBuilding;
using L = CardanoSharp.Wallet.Models.Ledger;

// id, destination and previousAddress are byte arrays. parameters comes from your provider.
var body = V5.TransactionBodyBuilder.Create.AddInput(id, 0)
    .AddOutput(destination, 9_000_000).SetFee(1_000_000);
L.Transaction assembled = V5.TransactionBuilder.Create.SetBody(body).Build();

var input = new L.TransactionInput(new L.Bytes(id), 0);
var previous = new L.TransactionOutput(new L.Bytes(previousAddress), 10_000_000);
var ctx = new L.CompletionContext(parameters, new[] { new L.Utxo(input, previous) });
L.Transaction completed = new L.TransactionBuilder().AddInput(input)
    .SetChangeAddress(new L.Bytes(destination)).SetFee(1_000_000).Complete(ctx);
```

The obsolete `Build()` returns a ledger transaction. It snapshots the supplied fields, including zero fees and small outputs. It neither validates the balance nor selects funds. The old `TransactionBody` property becomes `tx.Body.Value`. To assemble directly in v6, use the following equivalent.

```csharp
var output = new L.TransactionOutput(new L.Bytes(destination), 9_000_000);
var explicitBody = new L.TransactionBody(new[] { input.ToRaw() },
    new[] { output.ToRaw() }, 1_000_000);
var tx = new L.Transaction(explicitBody.ToRaw(), new L.TransactionWitnessSet().ToRaw());
```

For a gradual migration, keep the old setters and use
`V5.TransactionBuilder.Create.SetBody(V5.TransactionBodyBuilder.Create.AddInput(id, 0)).SetChangeAddress(destination).Complete(ctx)`.
Pass only payments. Completion creates change, rejects prebuilt change and requires resolved inputs, a change address and protocol parameters. Supply wallet candidates separately from resolved inputs. Sign the returned value. Reusing the builder leaves the staged inputs and outputs intact.

* Omit `SetFee` for the ledger minimum. `SetFee(0)` is an exact override and can fail. Use `SetMinFee` for a floor, `WithExtraSigners` for additional witnesses and `WithMinCoin` to prepare a small output. Fee sizing excludes the validity flag and includes resolved reference scripts. Supply current prices via `ProtocolParameters.FromBlockfrostJson` or the Koios mapper.
* Selection defaults to largest-first multi-asset. Change can split to fit value limits. Dust can increase the fee unless you use `DoNotBurnExtraChange`. A spending input cannot double as a reference. Network and validity bounds remain optional. Completion checks destination networks and output minima.
* The forward passes script witnesses, explicit collateral inputs, certificates and required signers through the public ledger builder. Completion computes script data hashes from resolved scripts and cost models. It rejects explicit hash overrides, collateral return or total, mint, withdrawals, historical updates, auxiliary data or its hash, invalid envelopes and pre-signed drafts that this builder cannot preserve. Use explicit assembly for supported fields. Import historical updates from bytes. No v5 vote or proposal builder needs governance completion.

## Preserve bytes when signing

```csharp
var original = L.Transaction.FromBytes(bytes);
byte[] unchanged = original.ToBytes();
var signed = original.Value.Sign(key);
byte[] result = signed.ToBytes();
var idAfterSigning = signed.Id;
```

Keep the outer `KeepRaw<T>` for exact replay, including three-item Shelley envelopes. A signature changes the witness set. The body and unaffected hashed children keep their original encodings. Use `AddWitness` for an existing witness, or `SignBootstrap` with the Byron address and extended key. Edit through `ToBuilder()` and sign again after selecting the body era. Export checks era compatibility and preserves the signed body. Re-import persisted v5 data from original CBOR. JSON object graphs cannot recover the bytes that were signed.

Fresh sets write tag 258. Decoding also accepts untagged and empty sets, discarding later duplicates in the typed view while retaining imported bytes. Decode success alone gives no assurance of ledger acceptance. Outputs with inline data or reference scripts use maps. Imported script refs retain their bytes and reject trailing data inside tag 24. Native script hashes use original script bytes. Historical updates, certificates and protocol parameter edits have era and numeric bounds. Use typed governance actions, voting procedures and proposal procedures for body keys 19 and 20.

## Choose the script language and byte layer

```csharp
var raw = L.PlutusScript.FromRawBytes(L.Language.PlutusV2, new byte[] { 6, 7 });
var wrapped = L.PlutusScript.FromCborBytes(L.Language.PlutusV2, new byte[] { 0x42, 6, 7 });
var datum = L.PlutusData.Constr(0, L.PlutusData.Integer(42), L.PlutusData.Bytes(owner));
var datumCbor = datum.ToBytes();
var datumHash = datum.Hash();
```

Read the language from the source contract. Raw bytes that happen to look like CBOR stay raw. Wrapped input must contain exactly one byte string. The language also determines the script hash prefix. Use `PlutusData.FromJson` with the matching schema, or construct lists, maps and alternatives directly. `Redeemers` uses `RedeemerKey(tag, index)`. Supply explicit execution units. Use the final sorted spending inputs to determine a spend index.

Metadata labels are unsigned 64-bit integers. `tx.AddMetadata(674, value)` uses JSON BasicConversions for ordinary objects. Use typed `Metadatum` for exact text, bytes and map keys. Numeric strings and hex strings can change representation. Metadata-only auxiliary data uses a map, so a v5 array hash can differ. Recompute it before signing. An explicit conflicting hash fails assembly.

## Addresses and keys

`new Address(bytes)`, `new Address(prefix, bytes)` and `new Address(bech32)` now validate payloads. Catch `FormatException` at the boundary instead of checking a half-parsed object for null bytes. The empty constructor is gone. Use `Address.FromBytes` or `FromBase58` for CRC-checked Byron data. Pointer addresses must contain all three pointer components. Output decoding can still hold raw address bytes.

For a 32-byte seed, `GetPublicKey(false)` now derives the same 32-byte verification key as signing and CSL. Re-derive cached public keys, hashes and addresses and compare them before reuse. An old address does not change ownership. For governance, choose the key role explicitly and use `GovernanceCredentialId` for CIP-129 headers and Bech32. CIP-8 and CIP-30 callers should pass the original message and matching address when verifying. For hashed payloads, the signing utility prepares the digest once.

## Public API inventory

Compared v5 `e0260ee2` with `f516b12`, including the v5 regression fixes. Rows include all overloads and corresponding interfaces unless separated below. **Forward** means an obsolete entry that reaches ledger code, sometimes through the final transaction build. **Completion** requires a context. **Change** requires a caller decision or has different semantics. **Remove** names an unsupported old operation. The CBOR-object, placeholder and namespace cutover is still pending. **Rename** means use the new name directly, with no type alias.

### Builders in TransactionBuilding

`Create`, public constructors, `GetBuilder` where available, and `IABuilder<T>/ABuilder<T>.Build` on child builders still stage v5 fields. The typed conversion happens at the transaction boundary. Child results are mutable. The top-level builder no longer implements `IABuilder<Models.Transactions.Transaction>`.

| v5 builder and members | Disposition and destination |
| --- | --- |
| TransactionBuilder.SetBody, SetWitnesses, SetAuxData, Build | Forward to ledger Transaction assembly. Supply a body. Rebuilding a mutable model cannot recover original bytes. |
| TransactionBodyBuilder.AddInput, AddOutput, AddCollateralInput, AddReferenceInput, AddRequiredSigner, SetFee, SetTtl, SetNetworkId | Forward to body fields or completion. String IDs require hex, slots widen to ulong, network ID is 0 or 1. |
| SetCollateralOutput, SetTotalCollateral, SetMint, SetScriptDataHash(byte[]) | Forward for assembly only. Use signed MintAssets for mint or burn. |
| SetScriptDataHash(redeemers, datums[, languageViews]) | Remove. Both throw. Use Complete(ctx), Transaction.CalculateScriptDataHash(ctx) or a known hash. |
| SetCertificate, SetMetadataHash | Forward to ordered certificates and typed auxiliary data hashing. |
| RemoveFeeFromChange | Completion with (ctx, changeAddress). The old arithmetic overload throws. |
| TransactionInputBuilder.WithTransactionId, WithTransactionIndex | Forward to TransactionInput. |
| TransactionOutputBuilder.SetAddress, SetTransactionOutputValue, SetDatumOption, SetScriptReference, SetOutputPurpose | Forward to TransactionOutput. Purpose is local. Pick one datum form and one reference script. |
| TransactionOutputValueBuilder.WithCoin, WithMultiAsset, NativeAssetBuilder.WithToken, TokenBundleBuilder.AddToken | Forward to Value, MultiAsset and Assets. Output quantities must fit ulong. Equal byte keys collide by content. |
| CertificateBuilder.SetStakeRegistration, SetStakeDeregistration, SetStakeDelegation, StakeDelegationBuilder.WithStakeCredential, WithPoolHash | Forward as key credentials in legacy certificate order 0, 1, 2. For Conway use RegisterStake and DeregisterStake with current deposits and recorded refunds. Use AddCertificate for explicit ordered entries. Import historical pool, MIR and genesis records directly. |
| AuxiliaryDataBuilder.AddMetadata | Forward with BasicConversions. Negative labels fail. Replace the untyped auxiliary List with typed scripts. |
| TransactionWitnessSetBuilder.AddVKeyWitness, VKeyWitnessBuilder.WithVKey, WithSKey, WithSignature | Forward to Sign or AddWitness at assembly. Keys must match. Precomputed signatures must verify against the assembled ID. |
| MockVKeyWitness, ClearMocks, CreateMocks, RemoveMocks | Change. Clear staging mocks before Build. For sizing use WithExtraSigners. |
| BootStrapWitnessBuilder.WithSignature, WithChainNode, WithAttributes | Remove from assembly. The old shape lacks the public key required by BootstrapWitness. |
| AddNativeScript, SetNativeScript, SetScriptAllNativeScript, SetScriptAnyNativeScript, SetScriptNofKNativeScript, AddScriptAllNativeScript | Forward to TransactionWitnessSet.NativeScripts. |
| NativeScriptBuilder.SetKeyHash, SetScript, SetScriptAll, SetScriptAny, SetScriptNofK, SetInvalidBefore, SetInvalidAfter | Forward to one native script variant. Ambiguous variants fail. |
| ScriptAllBuilder, ScriptAnyBuilder, ScriptNofKBuilder.SetScript and WithNativeScripts, SetN, ScriptPubKeyBuilder.WithKeyHash, ScriptInvalidBeforeBuilder.WithBefore, ScriptInvalidAfterBuilder.WithAfter | Forward to ScriptAll, ScriptAny, ScriptNOfK, ScriptPubkey, TimelockStart and TimelockExpiry. |
| PlutusV1ScriptBuilder and PlutusV2ScriptBuilder.SetScript, AddPlutusV1Script, AddPlutusV2Script | Forward. byte[] is raw and string is wrapped CBOR hex. Use the explicit factory for V3. |
| AddPlutusData, AddRedeemer, RedeemerBuilder.SetTag, SetIndex, SetPlutusData, SetExUnits | Forward to typed data and keyed redeemers. Missing inputs fail lookup. Duplicate keys fail construction. |

### Extensions and helpers

| v5 entry points | Disposition and destination |
| --- | --- |
| UseLargestFirst, UseRandomImprove | Completion on ITransactionBodyBuilder with (ctx, changeAddressBytes). Supply ctx.Wallet. Returns the transaction. Old UTxO list, mint, limit and fee-buffer arguments have no equivalent guarantee. |
| CalculateAndSetFee | Completion on the unsigned builder with ctx or on the mutable transaction with (ctx, changeAddressBytes). Use the returned transaction. The mock-count overload throws. |
| CalculateFee | Forward on ledger Transaction with ctx to MinimumFee. Supply all signing witnesses for final sizing. |
| Mutable CalculateFee, CalculateBaseFee, CalculateScriptFee, SetExUnits, GenerateScriptDataHash, FeeStructure defaults | Remove from current construction. Legacy estimates can mutate fees and miss reference costs. Use MinimumFee, ExecutionFee, explicit ExUnits and resolved scripts. |
| CalculateMinUtxoLovelace (output and token dictionary), IsValid, AggregateAssets, CoinSelectionService.GetCoinSelection, SelectInputs, CalculateChange, CalculateAdaUtxo, CalculateTokenBundleUtxo, CoinSelection.Clear | Change. Use WithMinCoin or ValidateOutput with the actual destination and prices. Use Complete for selection, value limits and change. |
| DeserializeTransaction, DeserializeTransactionBody, DeserializeTransactionInput, DeserializeTransactionOutput, DeserializeTransactionWitnessSet, DeserializeAuxiliaryData, Serialize on these imports and ledger Transaction | Forward to FromBytes and ToBytes. KeepRaw.Value gives typed access. |
| GetPolicyId (native, all, any, N-of-K, V1, V2), HashDatum | Forward to Script.Hash or PlutusData.Hash. |
| Other Serialize, Deserialize and DeserializeX on mutable values | Change. Decode the containing typed body, witness set or auxiliary data. Includes TransactionOutputValue, Certificate, StakeDelegation, IsValid, VKeyWitness, Utxo, TransactionUnspentOutput, DatumOption, Redeemer, CostModel, NativeScript and all script variants. Use explicit Plutus language and byte layer. |
| IPlutusData and PlutusDataArray, BigInt, Int, UInt, NInt, Bytes, Constr, Map helpers, SetHex, SetString, alternativeToCompactCborTag, compactCborTagToAlternative | Change. Supply bytes, numbers and alternatives directly to PlutusData factories. The codec owns tags. |
| GetCBOR, GetCBOR2, GetCbor, GetX(CBORObject), DecodeValueByCborType, DecodeValueToInt16/32/64, DecodeValueToUInt16/32/64, DecodeCoseSignature and every other public CBORObject parameter or result | Remove in the CBOR cutover. Includes certificates, scripts, Plutus data, datum options, ExUnits, cost models, outputs, witness sets, auxiliary data, UTxOs, COSE keys, signatures and headers. Use byte APIs and ICborCodec<T>. No object bridge. |
| ToAddress, HasValidNetwork, GetStakeAddress, GetStakeKeyHash, GetPublicKeyHash, GetKeyHash, GetPublicKey, Sign, Verify, GetCoseKey, GetCoseSign1, GetSigStructure, GetPayload, BuildCoseSign1, VerifyCoseSign1, SignData | Change as described above. Check the address kind before extracting credentials. |
| GetMasterNode, GetRootKey, Derive, Encrypt, Decrypt, ToAsset, ToAssetFingerprint, ToBytes, ToStringHex, ToStringUTF8, HexToByteArray, GetHexVal, ConcatFast, LastBits, Prepend, SequenceEqual, SubArray, Slice | Retained utility extensions. Use strict typed imports at the ledger boundary. |
| TransactionSerializer.DeserializeBody and DeserializeTransaction, DiscoverAccounts, placeholder relays conversion | Remove in the cutover. Use typed imports and pool relay codecs. Account discovery belongs to the caller. |
| TransactionOutputValue, NativeAsset, ScriptNofK, ScriptPubKey, ScriptInvalidBefore/After, BootStrapWitness, Withdrawls, Update | Rename or reshape to Value, Assets or MintAssets, ScriptNOfK, ScriptPubkey, TimelockStart/Expiry, BootstrapWitness, Withdrawals and HistoricalUpdate. Use Models.Ledger for transaction types. |
| CardanoSharp.Blazor.Components.Interfaces.IWebWalletApi and IWebWalletInitialApi | Namespace cleanup pending. Keep the current imports until the cutover. |

### Evidence

[CSL deprecated builder methods](https://github.com/Emurgo/cardano-serialization-lib/blob/6b4253814f1831fee06cda2718fd47174960ace1/rust/src/builders/tx_builder.rs) guide the replacements. [Mesh's migration notes](https://github.com/MeshJS/mesh/blob/208f4a235f6f8e055544f43cf24f886591db3957/packages/mesh-transaction/README.md) show a deprecated builder calling the current builder and rejecting unsafe operations. The assembly split follows [v5 Build](https://github.com/CardanoSharp/cardanosharp-wallet/blob/e0260ee2e12645c7eb1a5f3d14c1741ad4294cb2/CardanoSharp.Wallet/TransactionBuilding/ABuilder.cs).

[MigrationTests](../../CardanoSharp.Wallet.Test/MigrationTests.cs) exercises the examples. [Fixture details](../../CardanoSharp.Wallet.Test/Fixtures/Migration/README.md) distinguish constructed vectors, reference literals and the original Shelley transaction.
