const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const pkg = path.resolve(process.argv[2]);
const c = require(pkg);
const version = require(path.join(pkg, 'package.json')).version;
if (version !== '17.0.0') throw Error(version);
process.chdir(__dirname);
const sha = file => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const read = file => fs.readFileSync(file, 'utf8');
const plutus = read('plutus.rs');
const utils = read('utils.rs');
const constants = read('tx_builder_constants.rs').split('fn plutus_vasil_cost_models()')[1];
const [v1, v2] = [...constants.matchAll(/vec!\[([\s\d,]+)\]/g)].map(m => m[1].match(/\d+/g).map(Number));
const custom = c.CostModel.from_bytes(Uint8Array.from(utils.split('fn correct_script_data_hash()')[1]
  .split('CostModel::from_bytes(vec![')[1].split(']')[0].match(/\d+/g).map(Number)));
const bn = n => c.BigNum.from_str(String(n));
const vectors = [];
function check(name, model, index, data, memory, steps, datum) {
  const costs = c.Costmdls.new();
  const language = model === v2 ? 'PlutusV2' : 'PlutusV1';
  if (model) costs.insert(model === v2 ? c.Language.new_plutus_v2() : c.Language.new_plutus_v1(),
    model === custom ? custom : c.CostModel.from_json(JSON.stringify(model.map(String))));
  const rs = c.Redeemers.new();
  if (data) rs.add(c.Redeemer.new(c.RedeemerTag.new_spend(), bn(index), c.PlutusData.from_hex(data),
    c.ExUnits.new(bn(memory), bn(steps))));
  const ds = datum ? c.PlutusList.new() : undefined;
  if (ds) ds.add(c.PlutusData.from_hex(datum));
  const hash = c.hash_script_data(rs, costs, ds).to_hex();
  const source = (plutus + utils).split('fn ' + name + '()')[1].split('\n}')[0];
  if (!source.includes('"' + hash + '"')) throw Error(name + ' ' + hash);
  vectors.push({ name, hash, models: model ? { [language]: model === custom ?
    Array.from({length: custom.len()}, (_, i) => Number(custom.get(i).to_str())) : model } : {},
    index, data, memory, steps, datum, redeemers: data && rs.to_hex() });
}
const fields = name => [...plutus.split('fn ' + name + '()')[1].split('\n}')[0]
  .matchAll(/hex::decode\("(\w+)"\)/g)].map(m => m[1].toLowerCase());
const [a,b,d,e,f] = fields('test_known_plutus_data_hash');
const [g,h,i] = fields('test_known_plutus_data_hash_2');
check('test_known_plutus_data_hash', v1, 1, 'd87980', 7000000, 3000000000,
  'd8799fd8799f581c'+a+'4f'+b+'ffd8799f581c'+d+'4e'+e+'ff581c'+f+'ff');
check('test_known_plutus_data_hash_with_no_datums', v2, 0, 'd87980', 842996, 246100241);
check('test_known_plutus_data_hash_2', v1, 1, 'd87a80', 61300, 18221176,
  'd8799f581c'+g+'1a03938700581c'+h+'4f'+i+'ff');
check('script_data_hash_no_redeemers', null, null, null, null, null,
  plutus.split('fn script_data_hash_no_redeemers()')[1].match(/from_hex\("(\w+)"/)[1]);
check('correct_script_data_hash', custom, 1, '1907d0', 0, 0, '1903e8');
check('test_vasil_v1_costmodel_hashing', v1, 0, '182a', 1700, 368100, '182a');
const driver = 'docs/research/oracle-qualification/original-byte/driver/';
const driverRun = JSON.parse(read('execution.stdout'));
const v1Input = c.Transaction.from_hex(driverRun.results[0].freshTransaction.transactionHex);
const rebuilt = c.TransactionWitnessSet.new();
rebuilt.set_plutus_scripts(v1Input.witness_set().plutus_scripts());
const redeemers = c.Redeemers.new();
redeemers.add(c.Redeemer.new(c.RedeemerTag.new_spend(), bn(0), c.PlutusData.from_hex('182a'),
  c.ExUnits.new(bn(1000), bn(500000))));
const datums = c.PlutusList.new();
datums.add(c.PlutusData.from_hex('182a'));
rebuilt.set_plutus_data(datums);
rebuilt.set_redeemers(redeemers);
const prices = c.Costmdls.new();
prices.insert(c.Language.new_plutus_v1(), c.CostModel.from_json(
  JSON.stringify(driverRun.effectiveParameters.costModels.PlutusV1.map(String))));
const body = v1Input.body();
body.set_script_data_hash(c.hash_script_data(redeemers, prices, datums));
const freshV1 = c.Transaction.new(body, rebuilt).to_hex();
const files = fs.readdirSync('.').filter(x => x !== 'execution.json' && x !== 'README.md').sort().map(file => ({
  file, sha256: sha(file), origin: file.endsWith('.rs') ?
    'rust/src/' + (file === 'tx_builder_constants.rs' ? 'builders/' : file === 'tx_builder.rs' ? 'tests/builders/' : 'tests/') + file :
    file === 'regenerate.cjs' ? file : driver + (['cases.json','execution.stdout'].includes(file) ? '' : 'integrity/') + file
}));
fs.writeFileSync('execution.json', JSON.stringify({ version, wasm: sha(path.join(pkg,'cardano_serialization_lib_bg.wasm')),
  csl: '6b4253814f1831fee06cda2718fd47174960ace1', ledger: 'eac9a8b9b21c07f33a5191bd4294648b2303fc40',
  files, freshV1, vectors }, null, 2) + '\n');
