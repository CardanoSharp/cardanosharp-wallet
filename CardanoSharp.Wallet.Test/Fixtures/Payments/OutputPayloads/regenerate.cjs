const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const CSL = require(process.argv[2]);
const pkg = require(path.join(process.argv[2], 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0');
const bn = x => CSL.BigNum.from_str(String(x));
const sha = x => crypto.createHash('sha256').update(x).digest('hex');
const hex = x => Buffer.from(x).toString('hex');
const bodyHash = bytes => CSL.FixedTransaction.new_from_body_bytes(Buffer.from(bytes)).transaction_hash().to_hex();
const format = o => { const f = o.serialization_format(); return f === undefined ? null : f === CSL.CborContainerType.Map ? 'map' : 'array'; };
const rejects = (label, fn) => { try { fn(); } catch { return; } throw new Error('Expected CSL rejection: ' + label); };

// fakes.rs helpers translated through CSL's public API
const root = CSL.Bip32PrivateKey.from_bip39_entropy(Buffer.from('0ccb74f36b7da1649a8144675522d4d8097c6412', 'hex'), Buffer.alloc(0));
const account = root.derive(0x80000000 + 1852).derive(0x80000000 + 1815).derive(0x80000000);
const stake = CSL.Credential.from_keyhash(account.derive(2).derive(0).to_public().to_raw_key().hash());
const fakeBaseAddress = i => CSL.BaseAddress.new(0, CSL.Credential.from_keyhash(account.derive(0).derive(i).to_public().to_raw_key().hash()), stake).to_address();
const fakeBytes32 = x => Buffer.from([x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4]);
const fakeTxInput = (x, i = 0) => CSL.TransactionInput.new(CSL.TransactionHash.from_bytes(Buffer.alloc(32, x)), i);
const fakeTxOutput = x => CSL.TransactionOutput.new(fakeBaseAddress(x), CSL.Value.new(bn(1000000)));
const inputsOf = (...xs) => { const s = CSL.TransactionInputs.new(); for (const x of xs) s.add(x); return s; };
const outputsOf = (...xs) => { const s = CSL.TransactionOutputs.new(); for (const x of xs) s.add(x); return s; };

const scriptRefInner = s => { const b = Buffer.from(s.to_bytes()); const r = CSL.ScriptRef.from_bytes(b); if (r.to_hex() !== s.to_hex()) throw new Error('ScriptRef'); return innerOfTag24(b); };
function innerOfTag24(b) {
    if (b[0] !== 0xd8 || b[1] !== 0x18) throw new Error('Expected tag 24');
    const m = b[2] & 0x1f;
    const [len, off] = m < 24 ? [m, 3] : m === 24 ? [b[3], 4] : m === 25 ? [b.readUInt16BE(3), 5] : [b.readUInt32BE(3), 7];
    if (off + len !== b.length) throw new Error('Tag 24 length');
    return b.subarray(off).toString('hex');
}

// babbage_output_roundtrip, all seven cases
const script = Buffer.from('4e4d01000033222220051200120011', 'hex');
const v1 = CSL.PlutusScript.from_bytes(script), v2 = CSL.PlutusScript.from_bytes_v2(script), v3 = CSL.PlutusScript.from_bytes_v3(script);
const native = CSL.ScriptRef.new_native_script(CSL.NativeScript.new_timelock_start(CSL.TimelockStart.new(123456)));
const babbage = {};
const specs = [
    { data: 42 }, { script: native }, { script: CSL.ScriptRef.new_plutus_script(v1) }, { script: CSL.ScriptRef.new_plutus_script(v2) },
    { data: 43, script: CSL.ScriptRef.new_plutus_script(v2) }, { hash: 222, script: CSL.ScriptRef.new_plutus_script(v2) },
    { script: CSL.ScriptRef.new_plutus_script(v3) }
];
specs.forEach((spec, i) => {
    const o = CSL.TransactionOutput.new(fakeBaseAddress(i), CSL.Value.new(bn(234567 + i)));
    if (spec.data !== undefined) o.set_plutus_data(CSL.PlutusData.new_empty_constr_plutus_data(bn(spec.data)));
    if (spec.hash !== undefined) o.set_data_hash(CSL.DataHash.from_bytes(fakeBytes32(spec.hash)));
    if (spec.script) o.set_script_ref(spec.script);
    if (CSL.TransactionOutput.from_bytes(o.to_bytes()).to_hex() !== o.to_hex()) throw new Error('Babbage roundtrip o' + (i + 1));
    const edited = CSL.TransactionOutput.new(o.address(), CSL.Value.new(bn(234567 + i + 1000)));
    if (o.data_hash()) edited.set_data_hash(o.data_hash());
    if (o.plutus_data()) edited.set_plutus_data(o.plutus_data());
    if (o.script_ref()) edited.set_script_ref(o.script_ref());
    babbage['o' + (i + 1)] = {
        address: o.address().to_hex(), coin: String(234567 + i),
        datumHash: o.data_hash()?.to_hex() ?? null,
        inlineDatum: o.plutus_data()?.to_hex() ?? null,
        scriptRef: o.script_ref() ? scriptRefInner(o.script_ref()) : null,
        bytes: o.to_hex(), editedCoin: String(234567 + i + 1000), edited: edited.to_hex()
    };
});

// Body-level payload edit: inline datum with a non-canonical inner encoding CSL keeps verbatim
const address = '60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc';
const payloadOutput = 'a400581d' + address + '011a00493e00028201d818439f01ff03d81849820082041a0001e240';
const payloadBody = 'a300800182' + payloadOutput + '82581d' + address + '010200';
const decodedBody = CSL.TransactionBody.from_hex(payloadBody);
const original = decodedBody.outputs().get(0);
const replacement = CSL.TransactionOutput.new(original.address(), CSL.Value.new(bn(4800001)));
replacement.set_plutus_data(original.plutus_data());
replacement.set_script_ref(original.script_ref());
const editedBody = CSL.TransactionBody.new_tx_body(decodedBody.inputs(), outputsOf(replacement, decodedBody.outputs().get(1)), bn(0));
const payloadEdit = {
    body: payloadBody, originalBodyHash: bodyHash(Buffer.from(payloadBody, 'hex')),
    freshOutput: original.to_hex(), editedBody: editedBody.to_hex(), editedBodyHash: bodyHash(editedBody.to_bytes())
};

// Container form: decoded, newly built and edited decoded outputs
const h22 = CSL.DataHash.from_hex('22'.repeat(32));
const containers = {};
const record = (name, o, from) => { containers[name] = { from, format: format(o), bytes: o.to_hex() }; };
record('decodedMapPayment', CSL.TransactionOutput.from_hex('a200581d' + address + '011a00493e00'), 'a200581d' + address + '011a00493e00');
record('decodedMapDatumHash', CSL.TransactionOutput.from_hex('a300581d' + address + '011a00493e00028200' + '5820' + '22'.repeat(32)), 'a300581d' + address + '011a00493e00028200' + '5820' + '22'.repeat(32));
record('decodedMapInline', CSL.TransactionOutput.from_hex('a300581d' + address + '011a00493e00028201d8184100'), 'a300581d' + address + '011a00493e00028201d8184100');
record('newPayment', CSL.TransactionOutput.new(CSL.Address.from_hex(address), CSL.Value.new(bn(4800000))), null);
const newInline = CSL.TransactionOutput.new(CSL.Address.from_hex(address), CSL.Value.new(bn(4800000)));
newInline.set_plutus_data(CSL.PlutusData.from_hex('00'));
record('newInline', newInline, null);
const editedMap = CSL.TransactionOutput.from_hex('a200581d' + address + '011a00493e00');
editedMap.set_data_hash(h22);
record('editedMapSetDatumHash', editedMap, 'a200581d' + address + '011a00493e00');
const editedArray = CSL.TransactionOutput.from_hex('82581d' + address + '1a00493e00');
editedArray.set_plutus_data(CSL.PlutusData.from_hex('00'));
record('editedArraySetInline', editedArray, '82581d' + address + '1a00493e00');
const editedArrayScript = CSL.TransactionOutput.from_hex('82581d' + address + '1a00493e00');
editedArrayScript.set_script_ref(native);
record('editedArraySetScriptRef', editedArrayScript, '82581d' + address + '1a00493e00');

// Output payload boundaries
const outputRejects = {
    datumTag25: 'a300581d' + address + '011a00493e00028201d8194100',
    datumNotBytes: 'a300581d' + address + '011a00493e00028201d81800',
    datumOption2: 'a300581d' + address + '011a00493e00028202d8184100',
    datumOptionLength3: 'a300581d' + address + '011a00493e00028301d818410000',
    scriptNoTag: 'a300581d' + address + '011a00493e00038201410000',
    scriptNotArray: 'a300581d' + address + '011a00493e0003d8184100',
    scriptType4: 'a300581d' + address + '011a00493e0003d8184482044100',
    scriptLength3: 'a300581d' + address + '011a00493e0003d8184483014100',
    plutusScriptNotBytes: 'a300581d' + address + '011a00493e0003d81843820100',
    duplicateScriptRef: 'a400581d' + address + '011a00493e0003d81849820082041a0001e24003d81849820082041a0001e240'
};
for (const [name, x] of Object.entries(outputRejects)) rejects(name, () => CSL.TransactionOutput.from_hex(x));
const cslLenient = {
    datumTrailingBytes: { input: 'a300581d' + address + '011a00493e00028201d818420000', csl: null },
    datumTextString: { input: 'a300581d' + address + '011a00493e00028201d818426161', csl: null },
    nativeScriptIndefinite: { input: 'a300581d' + address + '011a00493e0003d8184a9f0082041a0001e240ff', csl: null }
};
for (const value of Object.values(cslLenient)) {
    try { value.csl = CSL.TransactionOutput.from_hex(value.input).to_hex(); } catch { value.csl = 'rejected'; }
}

// Input sets
const in1 = '825820' + '01'.repeat(32) + '00', in2 = '825820' + '02'.repeat(32) + '00';
const inputSets = {};
for (const [name, inputs] of Object.entries({
    tagged: 'd9010282' + in1 + in2, untagged: '82' + in1 + in2,
    duplicateTagged: 'd9010283' + in1 + in1 + in2, duplicateUntagged: '83' + in1 + in2 + in1,
    emptyTagged: 'd9010280', emptyUntagged: '80',
    indefiniteUntagged: '9f' + in1 + 'ff', indefiniteTagged: 'd901029f' + in1 + in2 + 'ff'
})) {
    const body = 'a300' + inputs + '01800200';
    const decoded = CSL.TransactionBody.from_hex(body);
    const ids = [];
    for (let i = 0; i < decoded.inputs().len(); i++) ids.push(decoded.inputs().get(i).to_hex());
    inputSets[name] = { body, inputs: ids, fresh: decoded.to_hex(), originalBodyHash: bodyHash(Buffer.from(body, 'hex')) };
}
const inputRejects = { tag259: 'a300d9010382' + in1 + in2 + '01800200', tag258OnElement: 'a30081d90102' + in1 + '01800200' };
for (const [name, x] of Object.entries(inputRejects)) rejects(name, () => CSL.TransactionBody.from_hex(x));
const duplicateAdd = CSL.TransactionInputs.new();
const addResults = [duplicateAdd.add(fakeTxInput(1)), duplicateAdd.add(fakeTxInput(1)), duplicateAdd.add(fakeTxInput(2))];

// SRC-BODY ports at the supported-field boundary
const txInputs = inputsOf(fakeTxInput(1), fakeTxInput(2), fakeTxInput(3));
if (CSL.TransactionInputs.from_bytes(txInputs.to_bytes()).to_hex() !== txInputs.to_hex()) throw new Error('tx_inputs_round_trip');
const txInputsBody = CSL.TransactionBody.new_tx_body(txInputs, CSL.TransactionOutputs.new(), bn(0));
const roundtrip = CSL.TransactionBody.new(inputsOf(fakeTxInput(0)), outputsOf(fakeTxOutput(1)), bn(1234567), 12345678);
const full = CSL.TransactionBody.new_tx_body(inputsOf(fakeTxInput(1)), outputsOf(CSL.TransactionOutput.new(fakeBaseAddress(2), CSL.Value.new(bn(1000001)))), bn(1000002));
full.set_ttl(bn(1000003));
full.set_update(CSL.Update.new(CSL.ProposedProtocolParameterUpdates.new(), 1));
for (const b of [txInputsBody, roundtrip, full])
    if (CSL.TransactionBody.from_bytes(b.to_bytes()).to_hex() !== b.to_hex()) throw new Error('SRC-BODY roundtrip');
const sourceBodies = {
    tx_inputs_round_trip: { inputs: txInputs.to_hex(), body: txInputsBody.to_hex(), bodyHash: bodyHash(txInputsBody.to_bytes()) },
    test_tx_body_roundtrip: { address: fakeBaseAddress(1).to_hex(), body: roundtrip.to_hex(), bodyHash: bodyHash(roundtrip.to_bytes()) },
    transaction_round_trip_test: { address: fakeBaseAddress(2).to_hex(), body: full.to_hex(), bodyHash: bodyHash(full.to_bytes()) }
};

// Pallas token_output vector, decoded by CSL as an independent comparison
const tokenTx = CSL.Transaction.from_hex(fs.readFileSync(path.join(__dirname, 'token_output.tx'), 'utf8').trim());
const tokenOutputs = [];
for (let i = 0; i < tokenTx.body().outputs().len(); i++) {
    const o = tokenTx.body().outputs().get(i);
    tokenOutputs.push({ address: o.address().to_hex(), coin: o.amount().coin().to_str(), format: format(o), inlineDatum: o.plutus_data()?.to_hex() ?? null, fresh: o.to_hex() });
}
const tokenOutput = {
    inputs: tokenTx.body().inputs().len(), fee: tokenTx.body().fee().to_str(), ttl: tokenTx.body().ttl_bignum()?.to_str() ?? null,
    validityStart: tokenTx.body().validity_start_interval_bignum()?.to_str() ?? null,
    witnessesEmpty: tokenTx.witness_set().to_hex() === 'a0', isValid: tokenTx.is_valid(), outputs: tokenOutputs
};

const files = dir => fs.readdirSync(path.join(__dirname, dir)).map(x => path.join(dir, x).replace(/\\/g, '/'));
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, runDate: new Date().toISOString(),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    pallasCommit: '2b111ca808d259510856d180272a7641d60e9cd2',
    wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    scope: 'Distributed CSL17 controls for output payloads, container form, input sets and SRC-BODY ports at the supported-field boundary. No upstream Rust suite, chain binding, ledger or signing execution.',
    babbage, payloadEdit, containers, outputRejects, cslLenient, inputSets, inputRejects, duplicateAdd: addResults,
    sourceBodies, tokenOutput,
    artifacts: Object.fromEntries(['token_output.tx', ...files('ReferenceSources')].map(x => [x, sha(fs.readFileSync(path.join(__dirname, x)))])),
    generatorSha256: sha(fs.readFileSync(__filename))
}, null, 2) + '\n');
console.log('Executed CSL17 output-payload controls.');
