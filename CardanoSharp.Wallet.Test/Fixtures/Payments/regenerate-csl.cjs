const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const CSL = require(process.argv[2]);
const pkg = require(path.join(process.argv[2], 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0');
const bn = x => CSL.BigNum.from_str(String(x));
const address = CSL.Address.from_hex('016445bb08465c26cf435a4274b8dadff753b3b9a87f4aa8f88479431d4eb646b86f18f6f4266684f37fbcf4027c650747dc45278ab0bf8c8e');
const ma = CSL.MultiAsset.new();
for (const policy of ['22', '11']) {
    const assets = CSL.Assets.new();
    for (const [name, quantity] of [['0000', '18446744073709551615'], ['ff', '0'], ['', '7'], ['41', '42']])
        assets.insert(CSL.AssetName.new(Buffer.from(name, 'hex')), bn(quantity));
    ma.insert(CSL.ScriptHash.from_hex(policy.repeat(28)), assets);
}
const amount = CSL.Value.new_with_assets(bn(2000000), ma);
const inputs = CSL.TransactionInputs.new();
inputs.add(CSL.TransactionInput.new(CSL.TransactionHash.from_hex('00'.repeat(32)), 0));
const outputs = CSL.TransactionOutputs.new();
outputs.add(CSL.TransactionOutput.new(address, amount));
outputs.add(CSL.TransactionOutput.new(address, CSL.Value.new(bn(3000000))));
const body = CSL.TransactionBody.new_tx_body(inputs, outputs, bn(170000));
const cases = {};
function save(name, value) {
    const bytes = Buffer.from(value.to_bytes());
    fs.writeFileSync(path.join(__dirname, name + '.cbor'), bytes);
    return bytes;
}
save('multiasset.value', amount);
save('payment.body', body);
cases.paymentHash = CSL.FixedTransaction.new_from_body_bytes(body.to_bytes()).transaction_hash().to_hex();
amount.set_coin(bn(2000001));
const editedOutputs = CSL.TransactionOutputs.new();
editedOutputs.add(CSL.TransactionOutput.new(address, amount));
editedOutputs.add(outputs.get(1));
const edited = CSL.TransactionBody.new_tx_body(inputs, editedOutputs, bn(170000));
save('payment-edited.body', edited);
cases.editedHash = CSL.FixedTransaction.new_from_body_bytes(edited.to_bytes()).transaction_hash().to_hex();
for (const [name, hex] of [['empty', '8201a0'], ['empty-policy', '8201a1581c' + '11'.repeat(28) + 'a0']]) {
    const value = CSL.Value.from_hex(hex);
    if (value.to_hex() !== '01') throw new Error('CSL empty multiasset normalization changed');
    cases[name] = { original: hex, fresh: value.to_hex() };
}
const mixedHex = '8201a2581c' + '11'.repeat(28) + 'a0581c' + '22'.repeat(28) + 'a14000';
if (CSL.Value.from_hex(mixedHex).to_hex() !== mixedHex) throw new Error('CSL mixed empty/zero preservation changed');
cases.mixedEmptyAndZero = { original: mixedHex, fresh: mixedHex };
const sha = bytes => crypto.createHash('sha256').update(bytes).digest('hex');
const artifacts = fs.readdirSync(__dirname).filter(x => x.endsWith('.cbor'));
const sources = fs.readdirSync(path.join(__dirname, 'ReferenceSources'));
fs.writeFileSync(path.join(__dirname, 'csl-execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, runDate: new Date().toISOString(),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    classification: 'derived_synthetic',
    scope: 'Distributed CSL17 executed controls for value ordering, boundaries, payment construction and amount edit. No Rust suite, new chain provenance, fee oracle or signing execution.',
    cases,
    artifacts: Object.fromEntries(artifacts.map(x => [x, sha(fs.readFileSync(path.join(__dirname, x)))])),
    sources: Object.fromEntries(sources.map(x => [x, sha(fs.readFileSync(path.join(__dirname, 'ReferenceSources', x)))]))
}, null, 2) + '\n');
console.log('Executed CSL17 payment and multiasset controls.');
