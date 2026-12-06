const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const CSL = require(process.argv[2]);
const pkg = require(path.join(process.argv[2], 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0');
const bn = x => CSL.BigNum.from_str(String(x));
const sha = x => crypto.createHash('sha256').update(x).digest('hex');
const save = (name, bytes) => fs.writeFileSync(path.join(__dirname, name + '.cbor'), Buffer.from(bytes));
const address = '60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc';
const cases = {};
for (const [name, hex] of Object.entries({
    indefinite: 'bf00581d' + address + '011a00493e00ff',
    definite: 'a200581d' + address + '011a00493e00',
    hash: 'bf0282005820' + '22'.repeat(32) + '011a00493e0000581d' + address + 'ff'
})) {
    const output = CSL.TransactionOutput.from_hex(hex);
    cases[name] = { original: hex, fresh: output.to_hex() };
    const bodyHex = 'a300800182' + hex + '82581d' + address + '010200';
    save(name + '.body', Buffer.from(bodyHex, 'hex'));
    const body = CSL.TransactionBody.from_hex(bodyHex);
    cases[name].bodyHash = CSL.FixedTransaction.new_from_body_bytes(body.to_bytes()).transaction_hash().to_hex();
    // FixedTransaction hashes the original body even when CSL normalizes it.
    cases[name].originalBodyHash = CSL.FixedTransaction.new_from_body_bytes(Buffer.from(bodyHex, 'hex')).transaction_hash().to_hex();
    const outputs = CSL.TransactionOutputs.new();
    const editedOutput = CSL.TransactionOutput.new(output.address(), CSL.Value.new(bn(4800001)));
    if (output.data_hash()) editedOutput.set_data_hash(output.data_hash());
    outputs.add(editedOutput);
    outputs.add(body.outputs().get(1));
    const edited = CSL.TransactionBody.new_tx_body(body.inputs(), outputs, bn(0));
    save(name + '-edited.body', edited.to_bytes());
    cases[name].editedBodyHash = CSL.FixedTransaction.new_from_body_bytes(edited.to_bytes()).transaction_hash().to_hex();
}
const addr = CSL.Address.from_bech32('addr1qyxwnq9kylzrtqprmyu35qt8gwylk3eemq53kqd38m9kyduv2q928esxmrz4y5e78cvp0nffhxklfxsqy3vdjn3nty9s8zygkm');
const output = CSL.TransactionOutput.new(addr, CSL.Value.new(bn(435464757)));
const hashed = CSL.TransactionOutput.new(addr, output.amount());
hashed.set_data_hash(CSL.DataHash.from_hex('2f'.repeat(32)));
const legacy = CSL.TransactionOutputs.new();
for (const x of [output, hashed, hashed, output, output, hashed]) legacy.add(x);
save('tx_output_deser_lagacy.outputs', legacy.to_bytes());
if (CSL.TransactionOutputs.from_bytes(legacy.to_bytes()).to_hex() !== legacy.to_hex()) throw new Error('Legacy roundtrip');
const root = CSL.Bip32PrivateKey.from_bip39_entropy(Buffer.from('0ccb74f36b7da1649a8144675522d4d8097c6412', 'hex'), Buffer.alloc(0));
const account = root.derive(0x80000000 + 1852).derive(0x80000000 + 1815).derive(0x80000000);
const stake = CSL.Credential.from_keyhash(account.derive(2).derive(0).to_public().to_raw_key().hash());
for (const i of [0, 1]) {
    const payment = CSL.Credential.from_keyhash(account.derive(0).derive(i).to_public().to_raw_key().hash());
    const fakeAddress = CSL.BaseAddress.new(0, payment, stake).to_address();
    const fake = CSL.TransactionOutput.new(fakeAddress, CSL.Value.new(bn(1000000)));
    if (i === 1) fake.set_data_hash(CSL.DataHash.from_bytes(Buffer.from([2,239,181,120,142,135,19,200,68,223,211,43,46,145,222,30,48,159,239,255,213,85,248,39,204,158,225,100,1,2,3,4])));
    save('legacy_output_roundtrip-' + i + '.output', fake.to_bytes());
    cases['legacy-' + i] = { address: fakeAddress.to_hex(), coin: '1000000', datumHash: fake.data_hash()?.to_hex() ?? null };
}
const rejects = {
    missingBreak: 'bf00581d' + address + '011a00493e00',
    missingAmount: 'bf00581d' + address + 'ff',
    duplicateAddress: 'bf00581d' + address + '00581d' + address + '011a00493e00ff',
    unknownKey: 'bf00581d' + address + '011a00493e00091a00000001ff'
};
for (const [name, hex] of Object.entries(rejects)) {
    let rejected = false;
    try { CSL.TransactionOutput.from_hex(hex); } catch { rejected = true; }
    if (!rejected) throw new Error('Expected rejection: ' + name);
}
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, runDate: new Date().toISOString(),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    scope: 'Distributed CSL17 controls; exact indefinite/reject/legacy source inputs. Hash-map and nested edits are synthetic. No upstream Rust suite, chain binding, ledger or signing execution.',
    cases, rejects,
    artifacts: Object.fromEntries(fs.readdirSync(__dirname).filter(x => x.endsWith('.cbor')).map(x => [x, sha(fs.readFileSync(path.join(__dirname, x)))])),
    generatorSha256: sha(fs.readFileSync(__filename))
}, null, 2) + '\n');
console.log('Executed CSL17 output-form controls.');
