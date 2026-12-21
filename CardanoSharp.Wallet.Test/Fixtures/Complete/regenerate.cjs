const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const pkg = path.resolve(process.argv[2]);
const c = require(pkg);
const { version } = require(path.join(pkg, 'package.json'));
if (version !== '17.0.0') throw Error(version);
process.chdir(__dirname);
const sha = data => createHash('sha256').update(data).digest('hex');
const save = (file, data) => fs.writeFileSync(file, JSON.stringify(data, null, 2) + '\n');
const n = x => c.BigNum.from_str(String(x));
const ratio = (x, y) => c.UnitInterval.new(n(x), n(y));
const linear = c.LinearFee.new(n(44), n(155381));
const config = c.TransactionBuilderConfigBuilder.new().fee_algo(linear)
  .pool_deposit(n(500000000)).key_deposit(n(2000000)).max_value_size(4000).max_tx_size(8000)
  .coins_per_utxo_byte(n(4310)).ex_unit_prices(c.ExUnitPrices.new(ratio(577,10000), ratio(721,10000000)))
  .ref_script_coins_per_byte(ratio(1,2)).build();
const entropy = Buffer.from('0ccb74f36b7da1649a8144675522d4d8097c6412', 'hex');
const account = c.Bip32PrivateKey.from_bip39_entropy(entropy, Buffer.alloc(0))
  .derive(0x80000000 + 1852).derive(0x80000000 + 1815).derive(0x80000000);
const key = i => account.derive(0).derive(i).to_raw_key();
const credential = hash => c.Credential.from_keyhash(hash);
const stake = credential(account.derive(2).derive(0).to_public().to_raw_key().hash());
const address = i => c.BaseAddress.new(0, credential(key(i).to_public().hash()), stake).to_address();
const input = c.TransactionInput.new(c.TransactionHash.from_bytes(Buffer.alloc(32, 1)), 0);
function build(mode, amount, payment = 0) {
  const b = c.TransactionBuilder.new(config);
  b.add_regular_input(address(2), input, c.Value.new(n(10000000)));
  if (payment) b.add_output(c.TransactionOutput.new(address(0), c.Value.new(n(payment))));
  if (mode === 'exact' || mode === 'ledger') b.set_fee(n(amount));
  if (mode === 'floor') b.set_min_fee(n(amount));
  b.add_inputs_from_and_change(c.TransactionUnspentOutputs.new(),
    c.CoinSelectionStrategyCIP2.LargestFirstMultiAsset, c.ChangeConfig.new(address(1)));
  return mode === 'ledger' ? c.Transaction.new(b.build(), c.TransactionWitnessSet.new()) : b.build_tx();
}
function capture(mode, amount, payment = 0) {
  const tx = build(mode, amount, payment);
  const fixed = c.FixedTransaction.from_bytes(tx.to_bytes());
  fixed.sign_and_add_vkey_signature(key(2));
  const body = tx.body();
  const signed = fixed.to_bytes();
  return { mode, amount, payment, fee: +body.fee().to_str(),
    change: +body.outputs().get(body.outputs().len()-1).amount().coin().to_str(),
    unsigned: tx.to_hex(), body: body.to_hex(), id: fixed.transaction_hash().to_hex(),
    signed: Buffer.from(signed).toString('hex'), signedSha256: sha(signed),
    ledgerMinimum: 155381 + 44 * (signed.length - 1) };
}
const vectors = [capture('exact', 1000000), capture('floor', 1000000), capture('floor', 100), capture('auto', 0, 2000000)];
try { build('exact', 1064); throw Error('expected rejection'); }
catch (e) { if (!/less than the minimum fee/i.test(String(e))) throw e; }
for (const v of vectors.slice(2)) vectors.push(capture('ledger', v.ledgerMinimum, v.payment));
save('vectors.json', { addresses: [0,1,2].map(i => address(i).to_hex()),
  signingKey: key(2).to_hex(), rejected: 1064, vectors });
const { pins } = require('../Fees/execution.json');
save('execution.json', {
  version, wasmSha256: sha(fs.readFileSync(path.join(pkg, 'cardano_serialization_lib_bg.wasm'))),
  pins,
  sourceSha256: {
    'rust/src/tests/fakes.rs': 'd5b4af768d2f4ec49c88fc93c5bda02bd7dc934793785ec64e98c446ae955e94',
    'rust/src/tests/builders/tx_builder.rs': 'a752993036e0067cacb05f77542c604caa1baed8d3e423c70278da25e67d906e',
    'rust/src/builders/tx_builder.rs': 'd5cd21a15b59b055e936ecefd780ff52fe84f523f074ae4f483d630195a67533'
  },
  sha256: Object.fromEntries(['regenerate.cjs', 'vectors.json', '../Fees/blockfrost.json', '../Signing/vectors.json']
    .map(file => [file, sha(fs.readFileSync(file))]))
});
