const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const CSL = require(process.argv[2]);
const pkg = require(path.join(process.argv[2], 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0');
const dir = __dirname;
const hex = x => Buffer.from(x, 'hex');
const bn = x => CSL.BigNum.from_str(String(x));
const inputs = CSL.TransactionInputs.new();
inputs.add(CSL.TransactionInput.new(CSL.TransactionHash.from_hex('232af0dafbd6e7453254e89b2b0e4ab3559c36092a03479f1c1d6bc708bbc2a5'), 0));
const outputs = CSL.TransactionOutputs.new();
outputs.add(CSL.TransactionOutput.new(CSL.Address.from_hex('016445bb08465c26cf435a4274b8dadff753b3b9a87f4aa8f88479431d4eb646b86f18f6f4266684f37fbcf4027c650747dc45278ab0bf8c8e'), CSL.Value.new(bn(4291423))));
const proposals = CSL.ProposedProtocolParameterUpdates.new();
const keys = ['f7b341c14cd58fca4195a9b278cce1ef402dc0e06deb77e543cd1757', 'b9547b8a57656539a8d9bc42c008e38d9c8bd9c8adbb1e73ad529497', 'ad5463153dc3d24b9ff133e46136028bdc1edbb897f5a7cf1b37950c', '60baee25cbc90047e83fd01e1e57dc0b06d3d0cb150d0ab40bbfead1', '268cfc0b89e910ead22e0ade91493d8212f53f3e2164b2e4bef0819b', '2075a095b3c844a29c24317a94a643ab8e22d54a3a3a72a420260af6', '162f94554ac8c225383a2248c245659eda870eaa82d0ef25fc7dcd82'];
for (const key of keys) {
    const parameters = CSL.ProtocolParamUpdate.new();
    parameters.set_protocol_version(CSL.ProtocolVersion.new(3, 0));
    proposals.insert(CSL.GenesisHash.from_hex(key), parameters);
}
const fresh = CSL.TransactionBody.new_tx_body(inputs, outputs, bn(208577));
fresh.set_ttl(bn(16238487));
fresh.set_update(CSL.Update.new(proposals, 235));
const freshBytes = Buffer.from(fresh.to_bytes());
fs.writeFileSync(path.join(dir, 'chain-h14.csl-wholly-fresh.body.cbor'), freshBytes);
const edited = CSL.TransactionBody.from_bytes(fs.readFileSync(path.join(dir, 'chain-h14.body.cbor')));
const editedProposals = edited.update().proposed_protocol_parameter_updates();
const firstKey = editedProposals.keys().get(0);
const replacedProposals = CSL.ProposedProtocolParameterUpdates.new();
for (let i = 0; i < editedProposals.keys().len(); i++) {
    const key = editedProposals.keys().get(i);
    const parameters = editedProposals.get(key);
    if (key.to_hex() === firstKey.to_hex()) parameters.set_protocol_version(CSL.ProtocolVersion.new(4, 0));
    replacedProposals.insert(key, parameters);
}
edited.set_update(CSL.Update.new(replacedProposals, 235));
fs.writeFileSync(path.join(dir, 'chain-h14.csl-nested-edit.body.cbor'), edited.to_bytes());
const source = fs.readFileSync(path.join(dir, 'ReferenceSources', 'fixed_tx.rs'), 'utf8');
const cases = [];
for (const name of ['simple_round_trip', 'round_trip_nonstandart_body']) {
    const block = source.split(`fn ${name}() {`)[1].split('\n#[test]')[0];
    const txHex = block.match(/FixedTransaction::from_hex\("([0-9a-fA-F]+)"\)/)[1];
    const bodyHex = block.match(/let body = hex::decode\("([0-9a-fA-F]+)"\)/)[1];
    const fixed = CSL.FixedTransaction.from_hex(txHex);
    if (!Buffer.from(fixed.raw_body()).equals(hex(bodyHex))) throw new Error('Body extraction differs');
    if (!Buffer.from(fixed.to_bytes()).equals(hex(txHex))) throw new Error('Fixed envelope differs');
    const body = CSL.TransactionBody.from_hex(bodyHex);
    fs.writeFileSync(path.join(dir, `${name}.tx.cbor`), hex(txHex));
    fs.writeFileSync(path.join(dir, `${name}.body.cbor`), hex(bodyHex));
    fs.writeFileSync(path.join(dir, `${name}.csl-fresh.body.cbor`), body.to_bytes());
    cases.push({ name, classification: 'upstream_constructed', bodyHash: fixed.transaction_hash().to_hex(),
        bodyOffset: 1, bodyLength: hex(bodyHex).length, fee: body.fee().to_str(), ttl: body.ttl_bignum().to_str(),
        fields: [0, 13, 1, 2, 3, 5, 9],
        scope: 'Original-body wrapper only in C#; typed keys 5/9/13 and full-envelope/signature semantics deferred to 03/04/37.' });
}
const sha256 = bytes => crypto.createHash('sha256').update(bytes).digest('hex');
const files = fs.readdirSync(dir).filter(x => /^(simple_round_trip|round_trip_nonstandart_body|chain-h14.csl-wholly-fresh|chain-h14.csl-nested-edit)/.test(x));
const sources = fs.readdirSync(path.join(dir, 'ReferenceSources'));
fs.writeFileSync(path.join(dir, 'wrapper-execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, runDate: new Date().toISOString(),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    pallasCommit: '2b111ca808d259510856d180272a7641d60e9cd2',
    wasmSha256: sha256(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    artifacts: Object.fromEntries(files.map(x => [x, sha256(fs.readFileSync(path.join(dir, x)))])),
    sources: Object.fromEntries(sources.map(x => [x, sha256(fs.readFileSync(path.join(dir, 'ReferenceSources', x)))])),
    cases,
    scope: 'Executed distributed CSL17 controls; exact source assertions adapted at original-body boundary. Rust upstream suites not executed. No new chain, fee-oracle or signing evidence.'
}, null, 2) + '\n');
console.log('Verified wholly fresh construction and both exact CSL fixed-transaction controls.');
