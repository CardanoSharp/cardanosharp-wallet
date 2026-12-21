const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const CSL = require(process.argv[2]);
const pkg = require(path.join(process.argv[2], 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0');
const bn = x => CSL.BigNum.from_str(String(x));
const sha = x => crypto.createHash('sha256').update(x).digest('hex');
const hex = x => Buffer.from(x).toString('hex');
const outcome = fn => { try { return fn(); } catch { return 'rejected'; } };
const source = name => fs.readFileSync(path.join(__dirname, 'ReferenceSources', name), 'utf8');
const literal = (file, test, index = 0) => {
    const body = source(file).split(new RegExp('fn ' + test + '\\('))[1];
    return [...body.matchAll(/"([0-9a-f]{2,})"/g)][index][1];
};

// Plutus data (ticket 19)
const detailed = d => d.to_json(CSL.PlutusDatumSchema.DetailedSchema);
const datumHash = d => CSL.hash_plutus_data(d).to_hex();
const integer = s => CSL.PlutusData.new_integer(CSL.BigInt.from_str(String(s)));
const listOf = (...xs) => { const l = CSL.PlutusList.new(); for (const x of xs) l.add(x); return l; };
const constr = (alt, ...fields) => CSL.PlutusData.new_constr_plutus_data(CSL.ConstrPlutusData.new(bn(alt), listOf(...fields)));
const pattern = n => Buffer.from(Array.from({ length: n }, (_, i) => i % 256));
const fresh = d => ({ bytes: d.to_hex(), hash: datumHash(d), json: detailed(d) });
const decodeDatum = input => {
    const d = outcome(() => CSL.PlutusData.from_hex(input));
    if (d === 'rejected') return { input, csl: 'rejected' };
    return { input, csl: d.to_hex(), hash: datumHash(d), json: detailed(d), rebuilt: CSL.PlutusData.from_json(detailed(d), CSL.PlutusDatumSchema.DetailedSchema).to_hex() };
};

const sameDatum = {
    indefinite: decodeDatum(literal('csl-tests-plutus.rs', 'test_same_datum_in_different_formats_with_expected_hashes', 0)),
    definite: decodeDatum(literal('csl-tests-plutus.rs', 'test_same_datum_in_different_formats_with_expected_hashes', 2))
};
if (sameDatum.indefinite.hash !== 'ec3028f46325b983a470893a8bdc1b4a100695b635fb1237d301c3490b23e89b') throw new Error('same datum');

const constrs = {};
for (const alt of ['0', '1', '6', '7', '127', '128', '1854', '18446744073709551615']) {
    constrs[alt] = { empty: fresh(constr(alt)), oneField: fresh(constr(alt, integer(1))) };
}
const emptyConstr = CSL.PlutusData.new_empty_constr_plutus_data(bn(1));
if (emptyConstr.to_hex() !== constr(1).to_hex()) throw new Error('test_empty_constr_data');
const plutusConstrData = datumHash(constr(0));
if (plutusConstrData !== '923918e403bf43c34b4ef6b48eb2ee04babed17320d8d1b9ff9ad086e86f44ec') throw new Error('plutus_constr_data');

const bigPositive = '123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890';
const integers = {};
for (const s of ['0', '23', '24', '100', '-1', '-100', '-1000', '1000000000000', '9223372036854775807', '-9223372036854775808', '-9223372036854775809',
    '18446744073709551615', '18446744073709551616', '-18446744073709551616', '-18446744073709551617', bigPositive, '-' + bigPositive,
    '340282366920938463463374607431768211456']) integers[s] = fresh(integer(s));

const bytes = {};
for (const n of [0, 1, 63, 64, 65, 128, 129]) bytes[n] = { value: hex(pattern(n)), ...fresh(CSL.PlutusData.new_bytes(pattern(n))) };
const chunkedWrite = Buffer.concat([Buffer.alloc(64, 37), Buffer.from('01020304', 'hex')]);
const chunked = {
    bounded_bytes_read_chunked: decodeDatum('5f' + '52736f6d652072616e646f6d20737472696e67' + '4401020304' + 'ff'),
    bounded_bytes_write_chunked: { value: hex(chunkedWrite), ...fresh(CSL.PlutusData.new_bytes(chunkedWrite)) }
};

const cliDatum = literal('csl-tests-plutus.rs', 'plutus_list_serialization_cli_compatibility', 0);
const oneList = listOf(integer(1));
const ws = CSL.TransactionWitnessSet.new();
ws.set_plutus_data(oneList);
const lists = {
    empty: fresh(CSL.PlutusData.new_list(CSL.PlutusList.new())),
    one: fresh(CSL.PlutusData.new_list(oneList)),
    nested: fresh(CSL.PlutusData.new_list(listOf(CSL.PlutusData.new_list(CSL.PlutusList.new()), CSL.PlutusData.new_list(listOf(integer(2)))))),
    cliDatum: decodeDatum(cliDatum),
    cliWitnessSet: ws.to_hex()
};
const cliWs = CSL.TransactionWitnessSet.new();
cliWs.set_plutus_data(listOf(CSL.PlutusData.from_hex(cliDatum)));
lists.cliDatumWitnessSet = cliWs.to_hex();
if (lists.cliDatumWitnessSet !== 'a104d901029f' + cliDatum + 'ff') throw new Error('plutus_list_serialization_cli_compatibility witness set');
if (lists.cliDatum.csl !== cliDatum || ws.to_hex() !== 'a104d901029f01ff') throw new Error('plutus_list_serialization_cli_compatibility');
const respectOriginal = literal('csl-tests-plutus.rs', 'plutus_datums_respect_deserialized_encoding', 0);
const respected = CSL.PlutusList.from_hex(respectOriginal).to_hex();
if (respected !== respectOriginal) throw new Error('plutus_datums_respect_deserialized_encoding');

const mapOf = entries => {
    const m = CSL.PlutusMap.new();
    for (const [k, vs] of entries) { const v = CSL.PlutusMapValues.new(); for (const x of vs) v.add(x); m.insert(k, v); }
    return CSL.PlutusData.new_map(m);
};
const interleavedInput = 'a3' + '4141' + '01' + '4142' + '02' + '4141' + '03';
const interleaved = CSL.PlutusData.from_hex(interleavedInput);
const maps = {
    empty: fresh(mapOf([])),
    grouped: fresh(mapOf([[CSL.PlutusData.new_bytes(Buffer.from('B')), [integer(2)]], [CSL.PlutusData.new_bytes(Buffer.from('A')), [integer(1), integer(3)]]])),
    constrKey: fresh(mapOf([[constr(0, integer(1)), [CSL.PlutusData.new_list(CSL.PlutusList.new())]]])),
    interleaved: { ...decodeDatum(interleavedInput), keys: interleaved.as_map().len(), rebuiltMap: CSL.PlutusData.new_map(interleaved.as_map()).to_hex() }
};
const keyIdentity = {};
for (const [name, input] of Object.entries({
    integerEncodings: 'a301010202180103',
    bytesChunking: 'a24100015f4100ff02',
    constrTagForms: 'a2d8798001d86682008002',
    emptyListEncodings: 'a280019fff02',
    listEncodings: 'a28101019f01ff02',
    nestedListEncodings: 'a2818001819fff02',
    constrFieldEncodings: 'a2d8798001d8799fff02',
    mapEncodings: 'a2a001bfff02'
})) {
    const d = outcome(() => CSL.PlutusData.from_hex(input));
    keyIdentity[name] = d === 'rejected' ? { input, csl: 'rejected' } : { input, csl: d.to_hex(), keys: d.as_map().len(), rebuiltMap: CSL.PlutusData.new_map(d.as_map()).to_hex() };
}
maps.keyIdentity = keyIdentity;

const variants = {};
for (const [name, input] of Object.entries({
    constrGeneralFormSmall: 'd866820080',
    constrGeneralFormIndefinite: 'd8669f0080ff',
    constrGeneralFormIndefiniteFields: 'd86682189a9f01ff',
    constrDefiniteFields: 'd8798101',
    bignumSmall: 'c24101',
    bignumEmpty: 'c240',
    negativeBignumSmall: 'c34100',
    bignumLeadingZeros: 'c2430000ff',
    bignumChunked: 'c25f4101ff',
    indefiniteMap: 'bf0102ff',
    indefiniteEmptyBytes: '5fff',
    nonMinimalInteger: '1801',
    nonMinimalBytesHeader: '580101',
    definiteBytes64: '5840' + '00'.repeat(64),
    definiteBytes65: '5841' + '00'.repeat(65),
    indefiniteChunk65: '5f5841' + '00'.repeat(65) + 'ff',
    indefiniteNestedChunk: '5f5f4100ffff',
    indefiniteTextChunk: '5f6161ff',
    constrGeneralFormThree: 'd86683008000',
    constrGeneralFormOne: 'd8668100',
    constrGeneralFormNegative: 'd866822080',
    constrGeneralFormBigAlternative: 'd86682c249010000000000000000' + '80',
    setTaggedList: 'd901028101',
    setTaggedConstrFields: 'd879d901028101',
    tag120: 'd87880',
    tag128: 'd88080',
    tag1279: 'd904ff80',
    tag1401: 'd9057980',
    tag4: 'c48101',
    text: '6161',
    float: 'f93c00',
    trueValue: 'f5',
    nullValue: 'f6',
    undefinedValue: 'f7',
    bignumText: 'c26161',
    bignumChunk65: 'c25841' + '01'.repeat(65),
    mapMissingValue: 'a101',
    listMissingBreak: '9f01'
})) variants[name] = decodeDatum(input);

const address = CSL.Address.from_hex('60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc');
const importedDatum = CSL.PlutusData.from_hex('d8799f581c' + '11'.repeat(28) + '9f0102ff1a000f4240ff');
const inlineOutput = CSL.TransactionOutput.new(address, CSL.Value.new(bn(2000000)));
inlineOutput.set_plutus_data(importedDatum);
const hashOutput = CSL.TransactionOutput.new(address, CSL.Value.new(bn(3000000)));
hashOutput.set_data_hash(CSL.hash_plutus_data(importedDatum));
const freshDatum = constr(0, CSL.PlutusData.new_bytes(Buffer.alloc(28, 0x11)), CSL.PlutusData.new_list(listOf(integer(1), integer(2))), integer(1000000));
const freshInlineOutput = CSL.TransactionOutput.new(address, CSL.Value.new(bn(2000000)));
freshInlineOutput.set_plutus_data(freshDatum);
const inputsOf = (...xs) => { const s = CSL.TransactionInputs.new(); for (const x of xs) s.add(x); return s; };
const outputsOf = (...xs) => { const s = CSL.TransactionOutputs.new(); for (const x of xs) s.add(x); return s; };
const input = CSL.TransactionInput.new(CSL.TransactionHash.from_bytes(Buffer.alloc(32, 1)), 0);
const datumBody = fee => CSL.TransactionBody.new_tx_body(inputsOf(input), outputsOf(inlineOutput, hashOutput, freshInlineOutput), bn(fee));
const bodyHash = b => CSL.FixedTransaction.new_from_body_bytes(b.to_bytes()).transaction_hash().to_hex();
const datumTx = CSL.Transaction.new(datumBody(200000), CSL.TransactionWitnessSet.new());
const outputs = {
    importedDatum: { bytes: importedDatum.to_hex(), hash: datumHash(importedDatum), fresh: CSL.PlutusData.from_json(detailed(importedDatum), CSL.PlutusDatumSchema.DetailedSchema).to_hex() },
    freshDatum: fresh(freshDatum),
    inlineOutput: inlineOutput.to_hex(),
    hashOutput: hashOutput.to_hex(),
    freshInlineOutput: freshInlineOutput.to_hex(),
    body: datumBody(200000).to_hex(),
    bodyHash: bodyHash(datumBody(200000)),
    editedBody: datumBody(200001).to_hex(),
    editedBodyHash: bodyHash(datumBody(200001)),
    transaction: datumTx.to_hex(),
    decodedOutputDatum: CSL.TransactionOutput.from_hex(inlineOutput.to_hex()).plutus_data().to_hex()
};

const textDatumOutput = 'a300581d60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc011a001e8480028201d818426161';
outputs.textDatum = { input: textDatumOutput, csl: outcome(() => CSL.TransactionOutput.from_hex(textDatumOutput).to_hex()) };

const plutusData = { sameDatum, constrs, plutusConstrData, integers, bytes, chunked, lists, respectOriginal: { input: respectOriginal, csl: respected }, maps, variants, outputs };

// Native and Plutus scripts, script references (ticket 21)
const fakeBytes32 = x => Buffer.from([x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4]);
const fakeKeyHash = x => CSL.Ed25519KeyHash.from_bytes(fakeBytes32(x).subarray(0, 28));
const nativeOf = (...xs) => { const s = CSL.NativeScripts.new(); for (const x of xs) s.add(x); return s; };
const pubkey = x => CSL.NativeScript.new_script_pubkey(CSL.ScriptPubkey.new(fakeKeyHash(x)));
const start = s => CSL.NativeScript.new_timelock_start(CSL.TimelockStart.new_timelockstart(bn(s)));
const expiry = s => CSL.NativeScript.new_timelock_expiry(CSL.TimelockExpiry.new_timelockexpiry(bn(s)));
const all = (...xs) => CSL.NativeScript.new_script_all(CSL.ScriptAll.new(nativeOf(...xs)));
const any = (...xs) => CSL.NativeScript.new_script_any(CSL.ScriptAny.new(nativeOf(...xs)));
const nOfK = (n, ...xs) => CSL.NativeScript.new_script_n_of_k(CSL.ScriptNOfK.new(n, nativeOf(...xs)));
const nativeCase = s => ({ bytes: s.to_hex(), hash: s.hash().to_hex(), kind: s.kind(), refBytes: CSL.ScriptRef.new_native_script(s).to_hex() });
const native = {
    pubkey: nativeCase(pubkey(1)),
    all: nativeCase(all(pubkey(1), pubkey(2))),
    any: nativeCase(any(pubkey(1), start(10))),
    nOfK: nativeCase(nOfK(2, pubkey(1), pubkey(2), pubkey(3))),
    timelockStart: nativeCase(start(123456)),
    timelockExpiry: nativeCase(expiry(20)),
    nested: nativeCase(all(any(pubkey(1), nOfK(1, pubkey(2))), start(1), expiry(2))),
    emptyAll: nativeCase(all()),
    nOfKMax: nativeCase(nOfK(4294967295)),
    slotMax: nativeCase(start('18446744073709551615')),
    native_scripts_roundtrip: { bytes: nativeOf(pubkey(1)).to_hex() }
};
if (CSL.NativeScripts.from_hex(native.native_scripts_roundtrip.bytes).to_hex() !== native.native_scripts_roundtrip.bytes) throw new Error('native_scripts_roundtrip');
const decodeNative = input => {
    const s = outcome(() => CSL.NativeScript.from_hex(input));
    return s === 'rejected' ? { input, csl: 'rejected' } : { input, csl: s.to_hex(), hash: s.hash().to_hex(), kind: s.kind() };
};
const kh = '581c' + fakeKeyHash(1).to_hex();
const nativeVariants = {};
for (const [name, input] of Object.entries({
    pubkeyIndefinite: '9f00' + kh + 'ff',
    allIndefiniteList: '82019f8200' + kh + 'ff',
    allTaggedList: '8201d90102818200' + kh,
    startUInt32: '82041a0001e240',
    startNonMinimal: '82041a00000064',
    nOfKAboveUInt32: '8303' + '1b0000000100000000' + '80',
    nOfKNegative: '830320' + '80',
    nOfKInt64Max: '8303' + '1b7fffffffffffffff' + '80',
    nOfKInt64Min: '8303' + '3b7fffffffffffffff' + '80',
    nOfKAboveInt64: '8303' + '1b8000000000000000' + '80',
    nOfKBelowInt64: '8303' + '3b8000000000000000' + '80',
    pubkeyShortHash: '8200581b' + fakeKeyHash(1).to_hex().slice(2),
    pubkeyThreeItems: '8300' + kh + '00',
    unknownType: '820600',
    startNegative: '820420',
    notArray: '00'
})) nativeVariants[name] = decodeNative(input);

const flat = '4d01000033222220051200120011';
const wrapped = '4e' + flat;
const plutusScript = (lang, cbor = wrapped) => CSL.PlutusScript.from_bytes_with_version(Buffer.from(cbor, 'hex'), lang);
const languages = [CSL.Language.new_plutus_v1(), CSL.Language.new_plutus_v2(), CSL.Language.new_plutus_v3()];
const plutusScripts = languages.map(lang => {
    const s = plutusScript(lang);
    const raw = CSL.PlutusScript.new_with_version(Buffer.from(flat, 'hex'), lang);
    if (raw.hash().to_hex() !== s.hash().to_hex()) throw new Error('raw and wrapped factories');
    const ws = CSL.TransactionWitnessSet.new();
    const list = CSL.PlutusScripts.new();
    list.add(s);
    ws.set_plutus_scripts(list);
    return { language: lang.kind(), bytes: hex(s.bytes()), cbor: s.to_hex(), hash: s.hash().to_hex(), refBytes: CSL.ScriptRef.new_plutus_script(s).to_hex(), witnessSet: ws.to_hex() };
});
const versionBytes = Buffer.from(literal('csl-tests-plutus.rs', 'test_plutus_script_version', 0), 'hex');
const hashSource = literal('csl-tests-plutus.rs', 'test_plutus_script_hash', 0);
const hashAddress = 'addr1w896t6qnpsjs32xhw8jl3kw34pqz69kgd72l8hqw83w0k3qahx2sv';
const sourcePorts = {
    test_plutus_script_version: { input: hex(versionBytes), versions: languages.map(lang => hex(CSL.PlutusScript.from_bytes_with_version(versionBytes, lang).bytes())) },
    test_plutus_script_hash: {
        cbor: hashSource,
        hash: CSL.PlutusScript.from_bytes(Buffer.from(hashSource, 'hex')).hash().to_hex(),
        addressHash: CSL.EnterpriseAddress.from_address(CSL.Address.from_bech32(hashAddress)).payment_cred().to_scripthash().to_hex(),
        v2Hash: CSL.PlutusScript.from_hex_with_version(hashSource, languages[1]).hash().to_hex()
    },
    test_script_ref_roundtrip: { timelockStart: CSL.ScriptRef.new_native_script(start(123456)).to_hex(), plutus: plutusScripts.map(x => x.refBytes) }
};
if (sourcePorts.test_plutus_script_hash.hash !== sourcePorts.test_plutus_script_hash.addressHash) throw new Error('test_plutus_script_hash');

const bech = 'addr1qyxwnq9kylzrtqprmyu35qt8gwylk3eemq53kqd38m9kyduv2q928esxmrz4y5e78cvp0nffhxklfxsqy3vdjn3nty9s8zygkm';
const sourceOutputs = (configure) => {
    const plain = CSL.TransactionOutput.new(CSL.Address.from_bech32(bech), CSL.Value.new(bn('435464757')));
    const withRef = CSL.TransactionOutput.from_bytes(plain.to_bytes());
    configure(withRef);
    const txos = outputsOf(plain, withRef, withRef, plain, plain, withRef);
    if (CSL.TransactionOutputs.from_hex(txos.to_hex()).to_hex() !== txos.to_hex()) throw new Error('outputs round trip');
    return { address: hex(CSL.Address.from_bech32(bech).to_bytes()), outputs: txos.to_hex(), withRef: withRef.to_hex() };
};
sourcePorts.tx_output_deser_post_alonzo_with_plutus_script_and_datum = sourceOutputs(o => {
    o.set_plutus_data(CSL.PlutusData.new_bytes(fakeBytes32(11)));
    o.set_script_ref(CSL.ScriptRef.new_plutus_script(CSL.PlutusScript.new(Buffer.alloc(29, 61))));
});
sourcePorts.tx_output_deser_post_alonzo_with_native_script_and_data_hash = sourceOutputs(o => {
    o.set_data_hash(CSL.DataHash.from_bytes(Buffer.from(Array.from({ length: 32 }, (_, i) => 201 + i))));
    o.set_script_ref(CSL.ScriptRef.new_native_script(start(20)));
});
const v3Output = CSL.TransactionOutput.new(CSL.Address.from_bech32(bech), CSL.Value.new(bn('435464757')));
const v3Script = CSL.PlutusScript.new_v3(Buffer.from(flat, 'hex'));
v3Output.set_script_ref(CSL.ScriptRef.new_plutus_script(v3Script));
sourcePorts.utxo_json_round_trip_keeps_a_v3_reference_script = { output: v3Output.to_hex(), hash: v3Script.hash().to_hex(), language: v3Script.language_version().kind() };

const witnessScripts = CSL.TransactionWitnessSet.new();
witnessScripts.set_native_scripts(nativeOf(pubkey(1), start(10)));
const mixed = CSL.PlutusScripts.new();
for (const lang of [languages[2], languages[0], languages[1]]) mixed.add(plutusScript(lang));
witnessScripts.set_plutus_scripts(mixed);
const decodeWitness = input => { const r = outcome(() => CSL.TransactionWitnessSet.from_hex(input)); return r === 'rejected' ? { input, csl: 'rejected' } : { input, csl: r.to_hex() }; };
const p1 = wrapped, p2 = '4e' + flat.slice(0, -2) + '12';
const n1 = '8200' + kh, n2 = '82041864';
const witnessFields = {};
for (const [name, input] of Object.entries({
    nativeUntagged: 'a10182' + n1 + n2,
    nativeEmptyTagged: 'a101d9010280',
    nativeEmptyUntagged: 'a10180',
    nativeDuplicate: 'a101d9010283' + n1 + n2 + n1,
    nativeTag259: 'a101d9010381' + n1,
    v1Untagged: 'a10382' + p1 + p2,
    v1EmptyTagged: 'a103d9010280',
    v2Duplicate: 'a106d9010283' + p1 + p2 + p1,
    v3Indefinite: 'a1079f' + p1 + 'ff',
    v3Tag259: 'a107d9010381' + p1,
    v3NotBytes: 'a107d901028100',
    datumsUntagged: 'a10482' + '01' + '9f02ff',
    datumsEmptyTagged: 'a104d9010280',
    datumsEmptyUntagged: 'a10480',
    datumsDuplicate: 'a104d9010283' + '01' + '02' + '01',
    datumsSameValueOtherEncoding: 'a104d9010282' + '01' + '1801',
    datumsTag259: 'a104d9010381' + '01',
    v3ThenV1: 'a207d9010281' + p1 + '03d9010281' + p1
})) witnessFields[name] = decodeWitness(input);

const refCase = input => {
    const r = outcome(() => CSL.ScriptRef.from_hex(input));
    if (r === 'rejected') return { input, csl: 'rejected' };
    return { input, csl: r.to_hex(), native: r.is_native_script(), language: r.is_plutus_script() ? r.plutus_script().language_version().kind() : null };
};
const cborBytes = h => { const n = h.length / 2; return (n < 24 ? (0x40 + n).toString(16) : '58' + n.toString(16).padStart(2, '0')) + h; };
const scriptRefs = {};
for (const [name, [tag, payload]] of Object.entries({
    nativeIndefinite: ['d818', '9f00' + '82041864' + 'ff'],
    v3Indefinite: ['d818', '9f03' + wrapped + 'ff'],
    v1Canonical: ['d818', '8201' + wrapped],
    plutusType4: ['d818', '8204' + wrapped],
    threeItems: ['d818', '8303' + wrapped + '00'],
    oneItem: ['d818', '8103'],
    plutusNotBytes: ['d818', '820300'],
    nativeAsBytes: ['d818', '8200' + wrapped],
    trailing: ['d818', '8203' + wrapped + '00'],
    notTag24: ['d819', '8203' + wrapped]
})) {
    const input = tag + cborBytes(payload);
    scriptRefs[name] = { payload, ...refCase(input) };
}

const scripts = { native, nativeVariants, plutusScripts, sourcePorts, witnessScripts: witnessScripts.to_hex(), witnessFields, scriptRefs };

// Redeemers (ticket 23)
const tags = [CSL.RedeemerTag.new_spend(), CSL.RedeemerTag.new_mint(), CSL.RedeemerTag.new_cert(), CSL.RedeemerTag.new_reward(), CSL.RedeemerTag.new_vote(), CSL.RedeemerTag.new_voting_proposal()];
const redeemer = (tag, index, data, mem, steps) => CSL.Redeemer.new(tags[tag], bn(index), data, CSL.ExUnits.new(bn(mem), bn(steps)));
const redeemersOf = (...xs) => { const list = CSL.Redeemers.new(); for (const x of xs) list.add(x); return list; };
const arrayForm = redeemers => {
    const entries = [];
    for (let i = 0; i < redeemers.len(); i++) entries.push(redeemers.get(i).to_hex());
    const n = entries.length;
    return (n < 24 ? (0x80 + n).toString(16) : '98' + n.toString(16).padStart(2, '0')) + entries.join('');
};
const sourceRedeemers = () => [
    redeemer(0, 12, CSL.PlutusData.new_integer(CSL.BigInt.from_str('1')), 123, 456),
    redeemer(2, 2, CSL.PlutusData.new_integer(CSL.BigInt.from_str('22')), 23, 45)
];
const fresh2 = redeemersOf(...sourceRedeemers());
const arrayFormat = CSL.Redeemers.from_hex(arrayForm(fresh2));
const mapDeserializationHex = literal('csl-tests-serialization-general.rs', 'redeemers_map_deserialization', 0);
const redeemerPorts = {
    redeemers_default_array_round_trip: fresh2.to_hex(),
    redeemers_array_round_trip: arrayFormat.to_hex(),
    redeemers_map_round_trip: CSL.Redeemers.from_hex(fresh2.to_hex()).to_hex(),
    redeemers_map_deserialization: { input: mapDeserializationHex, csl: CSL.Redeemers.from_hex(mapDeserializationHex).to_hex(), total: CSL.Redeemers.from_hex(mapDeserializationHex).total_ex_units().mem().to_str() }
};
if (redeemerPorts.redeemers_array_round_trip.slice(0, 2) !== '82') throw new Error('array format');
const purposes = tags.map((_, tag) => redeemer(tag, tag * 2 + 1, CSL.PlutusData.new_constr_plutus_data(CSL.ConstrPlutusData.new(bn(tag), CSL.PlutusList.new())), 1000 + tag, 2000 + tag));
const allPurposes = redeemersOf(...purposes);
const allPurposesArray = CSL.Redeemers.from_hex(arrayForm(allPurposes));

const witnessWith = redeemers => { const ws = CSL.TransactionWitnessSet.new(); ws.set_redeemers(redeemers); return ws; };
const body = CSL.TransactionBody.from_hex('a3008182582000000000000000000000000000000000000000000000000000000000000000000001800200');
const listTx = CSL.Transaction.new(body, witnessWith(allPurposesArray));
const editedBody = CSL.TransactionBody.from_hex(body.to_hex());
editedBody.set_ttl(bn(1000));
const editedTx = CSL.Transaction.new(editedBody, CSL.TransactionWitnessSet.from_hex(listTx.witness_set().to_hex()));
const decodeRedeemers = input => {
    const r = outcome(() => CSL.Redeemers.from_hex(input));
    if (r === 'rejected') return { input, csl: 'rejected' };
    const entries = [];
    for (let i = 0; i < r.len(); i++) { const x = r.get(i); entries.push([x.tag().kind(), x.index().to_str(), x.data().to_hex(), x.ex_units().mem().to_str(), x.ex_units().steps().to_str()]); }
    return { input, csl: r.to_hex(), entries };
};
const e = (tag, index, data = '01', mem = '0a', steps = '0b') => tag + index + data + '82' + mem + steps;
const redeemerVariants = {};
for (const [name, input] of Object.entries({
    listIndefinite: '9f' + '84' + e('00', '00') + 'ff',
    entryIndefinite: '81' + '9f' + e('00', '00') + 'ff',
    mapIndefinite: 'bf' + '820000' + '82' + '01820a0b' + 'ff',
    keyIndefinite: 'a1' + '9f0000ff' + '82' + '01820a0b',
    exUnitsIndefinite: '81' + '84' + '0000' + '01' + '9f0a0bff',
    listEmpty: '80',
    mapEmpty: 'a0',
    listDuplicate: '83' + '84' + e('00', '00', '01') + '84' + e('01', '00', '02') + '84' + e('00', '00', '03'),
    mapDuplicate: 'a3' + '820000' + '8201820a0b' + '820100' + '8202820a0b' + '820000' + '8203820a0b',
    listDuplicateUnits: '82' + '84' + e('00', '00', '01', '02', '03') + '84' + e('00', '00', '03', '04', '05'),
    mapDuplicateUnits: 'a2' + '820000' + '8201820203' + '820000' + '8203820405',
    listTagged: 'd90102' + '81' + '84' + e('00', '00'),
    tag6: '81' + '84' + e('06', '00'),
    indexAboveUInt32: '81' + '84' + e('00', '1b0000000100000000'),
    indexUInt32Max: '81' + '84' + e('00', '1affffffff'),
    indexNegative: '81' + '84' + e('00', '20'),
    entryThreeItems: '81' + '83' + '0000' + '01',
    entryFiveItems: '81' + '85' + e('00', '00') + '00',
    mapKeyThreeItems: 'a1' + '83000000' + '8201820a0b',
    mapValueThreeItems: 'a1' + '820000' + '8301820a0b00',
    exUnitsAboveInt64: '81' + '84' + e('00', '00', '01', '1b8000000000000000'),
    exUnitsNegative: '81' + '84' + e('00', '00', '01', '20'),
    dataText: '81' + '84' + e('00', '00', '6161'),
    notContainer: '00'
})) redeemerVariants[name] = decodeRedeemers(input);

const redeemers = {
    sourcePorts: redeemerPorts,
    allPurposes: { map: allPurposes.to_hex(), array: allPurposesArray.to_hex(), dataHashes: purposes.map(x => x.data().to_hex()) },
    listTransaction: { original: listTx.to_hex(), edited: editedTx.to_hex(), editedBody: editedBody.to_hex(), witnessSet: listTx.witness_set().to_hex() },
    variants: redeemerVariants
};

const jsonCases = ['basic', 'detailed_duplicated_keys', 'detailed'].map(name => {
    const body = source('csl-tests-plutus.rs').split('fn plutus_datum_from_json_' + name + '()')[1];
    const input = body.split('let json = "')[1].split('";')[0].replace(/\\"/g, '"');
    const mode = name === 'basic' ? CSL.PlutusDatumSchema.BasicConversions : CSL.PlutusDatumSchema.DetailedSchema;
    const datum = CSL.PlutusData.from_json(input, mode);
    return { name, input, bytes: datum.to_hex(), json: datum.to_json(mode) };
});
const addressCases = ['01', '11', '21', '31', '41', '51', '61', '71'].map(header => {
    const input = header + 'ab'.repeat(28) + (header < '40' ? 'cd'.repeat(28) : header < '60' ? '81000102' : '');
    const datum = CSL.PlutusData.from_address(CSL.Address.from_hex(input));
    return { input, bytes: datum.to_hex(), restored: datum.as_address(CSL.NetworkInfo.mainnet()).to_hex() };
});

const files = dir => fs.readdirSync(path.join(__dirname, dir)).map(x => path.join(dir, x).replace(/\\/g, '/'));
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, runDate: new Date().toISOString(),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    ledgerCommit: 'eac9a8b9b21c07f33a5191bd4294648b2303fc40',
    pallasCommit: '2b111ca808d259510856d180272a7641d60e9cd2',
    meshCommit: '208f4a235f6f8e055544f43cf24f886591db3957',
    wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    scope: 'Distributed CSL17 controls for Plutus data, native and Plutus scripts, script references and redeemers. No upstream Rust suite, ledger execution, script evaluation, chain acquisition or signing.',
    jsonCases, addressCases,
    plutusData,
    scripts,
    redeemers,
    artifacts: Object.fromEntries([...files('ReferenceSources'), ...files('Notices')].map(x => [x, sha(fs.readFileSync(path.join(__dirname, x)))])),
    generatorSha256: sha(fs.readFileSync(__filename))
}, null, 2) + '\n');
console.log('Executed CSL17 Plutus data, script and redeemer controls.');
