const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const root = path.resolve(process.argv[2]);
const c = require(root);
const pkg = require(path.join(root, 'package.json'));
if (pkg.version !== '17.0.0') throw Error('Expected CSL 17.0.0');
process.chdir(__dirname);
const read = file => fs.readFileSync(file, 'utf8');
const sha = file => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const hex = bytes => Buffer.from(bytes).toString('hex');
const raw = str => Buffer.from(str, 'hex');
const src = read('ReferenceSources/rust-src-tests-metadata.rs');
const artifacts = ['regenerate.cjs', ...fs.readdirSync('ReferenceSources').sort().map(f => 'ReferenceSources/' + f),
  '../Foundation/Notices', '../Plutus/Notices/Mesh-Apache-2.0.txt', '../Governance/ReferenceSources/csl-fakes.rs']
  .flatMap(f => fs.statSync(f).isDirectory() ? fs.readdirSync(f).sort().map(n => f + '/' + n) : f);
const schema = c.MetadataJsonSchema;
const json = [];
for (const name of ['basic', 'detailed', 'detailed_complex_key']) {
  const input = src.split('fn json_encoding_' + name + '()')[1].split('let metadata')[0]
    .match(/String::from\(\s*"([\s\S]*)"\s*,?\s*\);/)[1].replace(/\\"/g, '"').replace(/\r?\n\s*/g, '');
  const mode = name === 'basic' ? 'BasicConversions' : 'DetailedSchema';
  const data = c.encode_json_str_to_metadatum(input, schema[mode]);
  json.push({name, input, mode, cbor: data.to_hex(), output: c.decode_metadatum_to_json_str(data, schema[mode])});
}
for (const input of [
  '{"z":0,"01":2,"1":3}',
  '{"\u{10000}":1,"\ue000":2}',
  '{"1":1,"1\\u0000":2}',
  '{"+02":1,"-03":2,"+2\\u0000":3,"-3\\u0000\\u0000":4,"+":5,"":6}'
]) {
  const data = c.encode_json_str_to_metadatum(input, schema.BasicConversions);
  json.push({name:'ordering', input, mode:'BasicConversions', cbor:data.to_hex(),
    output:c.decode_metadatum_to_json_str(data, schema.BasicConversions)});
}
const duplicate = src.split('fn metadatum_map_duplicate_keys()')[1].match(/hex::decode\("(\w+)"/)[1];
const chunks = c.encode_arbitrary_bytes_as_metadatum(Uint8Array.from({length:1000}, (_, i) => i));
const shelley = c.FixedTransaction.from_hex(read('ReferenceSources/test_data-shelley3.tx').trim());
const chain = {network:'mainnet', era:'Shelley', source:'Pallas successful_mainnet_shelley_tx_with_metadata',
  inclusion:'not independently verified', envelope:'Pallas four-item representation',
  bodyStart:1, bodyEndExclusive:1 + shelley.raw_body().length, body:hex(shelley.raw_body()),
  id:shelley.transaction_hash().to_hex(), auxiliary:hex(shelley.raw_auxiliary_data()),
  hash:c.hash_auxiliary_data(shelley.auxiliary_data()).to_hex()};
const cases = {};
function capture(name, aux, base = c.TransactionBody.from_hex('a3008001800200')) {
  const hash = c.hash_auxiliary_data(aux);
  base.set_auxiliary_data_hash(hash);
  const tx = c.Transaction.new(base, c.TransactionWitnessSet.new(), c.AuxiliaryData.from_bytes(aux.to_bytes()));
  const fixed = c.FixedTransaction.from_bytes(tx.to_bytes());
  cases[name] = {aux:aux.to_hex(), hash:hash.to_hex(), body:base.to_hex(), tx:tx.to_hex(), id:fixed.transaction_hash().to_hex()};
}
function metadata(label, input) {
  const md = c.GeneralTransactionMetadata.new();
  md.insert(c.BigNum.from_str(String(label)), c.encode_json_str_to_metadatum(input, schema.BasicConversions));
  const aux = c.AuxiliaryData.new();
  aux.set_metadata(md);
  return aux;
}
function native(aux, ...scripts) {
  const list = c.NativeScripts.new();
  scripts.forEach(s => list.add(s));
  aux.set_native_scripts(list);
}
function plutus(aux, ...scripts) {
  const list = c.PlutusScripts.new();
  scripts.forEach(s => list.add(s));
  aux.set_plutus_scripts(list);
  return aux;
}
const start = n => c.NativeScript.new_timelock_start(c.TimelockStart.new_timelockstart(c.BigNum.from_str(String(n))));
const script = (v, last = 17) => c.PlutusScript.from_bytes_with_version(
  raw('4e4d010000332222200512001200' + last.toString(16).padStart(2,'0')), c.Language['new_plutus_v' + v]());
capture('empty', c.AuxiliaryData.new());
capture('edit', metadata(1, '"string md"'), shelley.body());
capture('object', metadata(42, '{"9":"0xdeadbeef","n":18446744073709551615}'));
const aux = metadata(100, '"string md"');
capture('bare', aux);
aux.set_prefer_alonzo_format(true);
capture('prefer', aux);
aux.set_prefer_alonzo_format(false);
native(aux, start(20));
capture('allegra', aux);
capture('alonzo', plutus(aux, c.PlutusScript.new(Buffer.alloc(29,61))));
capture('key4', plutus(c.AuxiliaryData.new(), c.PlutusScript.new_v3(Buffer.of(1))));
for (const versions of [[],[1],[2],[3],[1,2,3]]) {
  const data = metadata(42, '{"test":148}');
  native(data, start(1234556));
  capture('round' + versions.join(''), plutus(data, ...versions.map(v => script(v))));
}
capture('repeated', plutus(c.AuxiliaryData.new(), ...[1,2,3].flatMap(v => [1,2,1].map(x => script(v,x)))));
const pub = c.NativeScript.new_script_pubkey(c.ScriptPubkey.new(c.Ed25519KeyHash.from_hex(
  '01efb5788e8713c844dfd32b2e91de1e309fefffd555f827cc9ee164')));
const inner = c.NativeScripts.new();
inner.add(pub);
const repeated = c.AuxiliaryData.new();
native(repeated, pub, c.NativeScript.new_script_n_of_k(c.ScriptNOfK.new(1,inner)), pub);
capture('nativeRepeated', repeated);
const original = 'bf18011802ff';
const nonCanonical = c.FixedTransaction.new_with_auxiliary(raw('a3008001800200'), raw('a0'), raw(original), true);
const result = {runDate:new Date().toISOString().slice(0,10), package:pkg.name, version:pkg.version,
  wasm:sha(path.join(root,'cardano_serialization_lib_bg.wasm')),
  pins:{csl:'6b4253814f1831fee06cda2718fd47174960ace1',pallas:'2b111ca808d259510856d180272a7641d60e9cd2',
    mesh:'208f4a235f6f8e055544f43cf24f886591db3957'},
  original:hex(nonCanonical.raw_auxiliary_data()), artifacts:Object.fromEntries(artifacts.map(f => [f,sha(f)])), chain, json, duplicate,
  cslDuplicate:c.TransactionMetadatum.from_hex(duplicate).to_hex(), chunks:chunks.to_hex(),
  joined:hex(c.decode_arbitrary_bytes_from_metadatum(chunks)), cases};
fs.writeFileSync('execution.json', JSON.stringify(result,null,2) + '\n');
