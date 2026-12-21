const fs = require('node:fs');
const path = require('node:path');
const sha = bytes => require('node:crypto').createHash('sha256').update(bytes).digest('hex');
const hex = bytes => Buffer.from(bytes).toString('hex');
const dir = path.resolve(process.argv[2]);
const c = require(dir);
if (require(path.join(dir, 'package.json')).version !== '17.0.0') throw Error('Expected CSL 17.0.0');

process.chdir(__dirname);
const source = '../Foundation/ReferenceSources/fixed_tx.rs';
const rust = fs.readFileSync(source, 'utf8');
const hashes = {};
for (const file of ['regenerate.cjs', source, '../Foundation/chain-h14.tx.cbor'])
  hashes[file] = sha(fs.readFileSync(file));

const keys = [1, 2].map(n => c.Bip32PrivateKey.from_bip39_entropy(Buffer.alloc(32, n), Buffer.alloc(0)));
const cases = [];
for (const name of [
  'fixed_tx_add_signature', 'fixed_tx_add_daedalus_boostrap_signature',
  'fixed_tx_add_icarus_boostrap_signature', 'fixed_transaction_with_plutus_witnesses',
  'add_witnesses_to_tagged_tx', 'add_witnesses_to_untagged_tx'
]) {
  const body = rust.split('fn ' + name + '() {')[1].split('\n}')[0];
  const input = body.match(/"([0-9a-fA-F]{100,})"/)[1].toLowerCase();
  const tx = c.FixedTransaction.from_hex(input);
  const base58 = body.match(/ByronAddress::from_base58\("([^"]+)"/)?.[1];
  const addr = base58 && c.ByronAddress.from_base58(base58);
  const mixed = name.startsWith('add_witnesses');
  const count = mixed || name.includes('plutus') ? 1 : 2;
  for (const key of keys.slice(0, count)) {
    if (!addr || mixed) tx.sign_and_add_vkey_signature(key.to_raw_key());
    if (name.includes('daedalus'))
      tx.sign_and_add_daedalus_bootstrap_signature(addr, c.LegacyDaedalusPrivateKey.from_bytes(key.as_bytes()));
    else if (addr) tx.sign_and_add_icarus_bootstrap_signature(addr, key);
  }
  const w = tx.witness_set();
  cases.push({name, input, base58, byron: addr && hex(addr.to_bytes()), count,
    id: tx.transaction_hash().to_hex(), witnesses: hex(tx.raw_witness_set()),
    vkeys: w.vkeys()?.len() || 0, bootstraps: w.bootstraps()?.len() || 0});
}
const owner = keys[0].to_public().to_raw_key().hash();
const recipient = c.EnterpriseAddress.new(1, c.Credential.from_keyhash(owner)).to_address();
const inputs = c.TransactionInputs.new();
inputs.add(c.TransactionInput.new(c.TransactionHash.from_bytes(Buffer.alloc(32)), 0));
const outputs = c.TransactionOutputs.new();
outputs.add(c.TransactionOutput.new(recipient, c.Value.new(c.BigNum.from_str('2000000'))));
const body = c.TransactionBody.new_tx_body(inputs, outputs, c.BigNum.from_str('200000'));
const required = c.Ed25519KeyHashes.new();
required.add(owner);
body.set_required_signers(required);
const tx = c.FixedTransaction.new_from_body_bytes(body.to_bytes());
tx.sign_and_add_vkey_signature(keys[0].to_raw_key());
const fresh = {address: hex(recipient.to_bytes()), owner: owner.to_hex(), signed: tx.to_hex()};

const byron = [
  c.ByronAddress.from_base58('DdzFFzCqrhsrcTVhLygT24QwTnNqQqQ8mZrq5jykUzMveU26sxaH529kMpo7VhPrt5pwW3dXeB2k3EEvKcNBRmzCfcQ7dTkyGzTs658C'),
  c.ByronAddress.icarus_from_key(keys[0].to_public(), 1)
].map(a => ({base58: a.to_base58(), bytes: hex(a.to_bytes()), attributes: hex(a.attributes())}));
const insertions = [
  '84a300d901028001800201a101d9010281820400f5f6',
  '84a3008001800201a60581840000018201020781410306814102048101038141010181820400f5f6'
].map((input, index) => {
  const fixed = c.FixedTransaction.from_hex(input);
  fixed.sign_and_add_vkey_signature(c.PrivateKey.from_normal_bytes(Buffer.alloc(32)));
  if (index === 1)
    fixed.sign_and_add_icarus_bootstrap_signature(c.ByronAddress.from_base58(byron[0].base58), keys[0]);
  return {input, witnesses: hex(fixed.raw_witness_set())};
});
const vectors = JSON.stringify({keys: keys.map(k => hex(k.as_bytes())), cases, fresh, byron, insertions}, null, 2) + '\n';
fs.writeFileSync('vectors.json', vectors);
hashes['vectors.json'] = sha(vectors);
fs.writeFileSync('execution.json', JSON.stringify({
  csl: '6b4253814f1831fee06cda2718fd47174960ace1',
  wasmSha256: sha(fs.readFileSync(path.join(dir, 'cardano_serialization_lib_bg.wasm'))),
  package: '@emurgo/cardano-serialization-lib-nodejs@17.0.0',
  messageSigning: 'f76a82442594c8435fb577cb85da3ad594cf1063',
  pallas: '2b111ca808d259510856d180272a7641d60e9cd2',
  mesh: '208f4a235f6f8e055544f43cf24f886591db3957',
  wallet: 'e0260ee2e12645c7eb1a5f3d14c1741ad4294cb2', hashes
}, null, 2) + '\n');
