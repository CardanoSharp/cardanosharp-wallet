const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const moduleDir = process.argv[2];
if (!moduleDir) throw new Error('Supply the installed @emurgo/cardano-serialization-lib-nodejs directory.');
const CSL = require(moduleDir);
const pkg = require(path.join(moduleDir, 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0.');
const input = fs.readFileSync(path.join(__dirname, 'chain-h14.body.cbor'));
const decoded = CSL.TransactionBody.from_bytes(input);
const edited = CSL.TransactionBody.new_tx_body(decoded.inputs(), decoded.outputs(), CSL.BigNum.from_str('208578'));
edited.set_ttl(decoded.ttl_bignum());
edited.set_update(decoded.update());
for (const [name, body] of [['chain-h14.csl-fresh.body.cbor', decoded], ['chain-h14.csl-rebuilt.body.cbor', edited]]) {
    fs.writeFileSync(path.join(__dirname, name), body.to_bytes());
}
const sha256 = file => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
fs.writeFileSync(path.join(__dirname, 'csl-execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version,
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    packageIntegrity: 'sha512-OXayQwnQXhvgEbKSNKuQCpCTrg9LvFDbr+vHPnO/9tVrRhx/Bts+g+9d6TiI15/vAeJ0NkA3tuuiJpPTS5kD6w==',
    runDate: new Date().toISOString(),
    wasmSha256: sha256(path.join(moduleDir, 'cardano_serialization_lib_bg.wasm')),
    inputSha256: sha256(path.join(__dirname, 'chain-h14.body.cbor')),
    freshSha256: sha256(path.join(__dirname, 'chain-h14.csl-fresh.body.cbor')),
    rebuiltSha256: sha256(path.join(__dirname, 'chain-h14.csl-rebuilt.body.cbor')),
    scope: 'Executed CSL17 distributed WASM codec on CHAIN-H14 and reconstructed fee edit; upstream Rust test suite and CLI oracles not executed.'
}, null, 2) + '\n');
console.log('Wrote CSL fresh and rebuilt body controls.');
