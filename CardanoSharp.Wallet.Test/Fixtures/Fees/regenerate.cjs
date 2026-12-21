const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const c = require(path.resolve(process.argv[2]));
const version = require(path.resolve(process.argv[2], 'package.json')).version;
if (version !== '17.0.0') throw Error(version);
const wasm = fs.readFileSync(path.resolve(process.argv[2], 'cardano_serialization_lib_bg.wasm'));
process.chdir(__dirname);
const read = name => fs.readFileSync(name);
const save = (name, data) => fs.writeFileSync(name, JSON.stringify(data, null, 2) + '\n');
const sha = data => createHash('sha256').update(data).digest('hex');
const pins = {
  csl: '6b4253814f1831fee06cda2718fd47174960ace1',
  ledger: 'eac9a8b9b21c07f33a5191bd4294648b2303fc40',
  lucid: '8db7d3ce7cf81eea7a6c6c11bb182f1a5232b0a3',
  mesh: '208f4a235f6f8e055544f43cf24f886591db3957',
  pallas: '2b111ca808d259510856d180272a7641d60e9cd2'
};
const p = JSON.parse(read('cases.json')).parameters;
const common = {
  min_fee_a: p.txFeePerByte, min_fee_b: p.txFeeFixed, max_tx_size: p.maxTxSize,
  max_val_size: String(p.maxValueSize), key_deposit: String(p.stakeAddressDeposit),
  pool_deposit: String(p.stakePoolDeposit), drep_deposit: String(p.dRepDeposit),
  gov_action_deposit: String(p.govActionDeposit), price_mem: p.executionUnitPrices.priceMemory,
  price_step: p.executionUnitPrices.priceSteps, max_tx_ex_mem: String(p.maxTxExecutionUnits.memory),
  max_tx_ex_steps: String(p.maxTxExecutionUnits.steps), coins_per_utxo_size: String(p.utxoCostPerByte),
  collateral_percent: p.collateralPercentage, max_collateral_inputs: p.maxCollateralInputs,
  min_fee_ref_script_cost_per_byte: p.minFeeRefScriptCostPerByte
};
save('koios.json', [{ ...common, protocol_major: 10, protocol_minor: 0, cost_models: p.costModels }]);
save('blockfrost.json', { ...common, protocol_major_ver: 10, protocol_minor_ver: 0, cost_models_raw: p.costModels });

const bn = n => c.BigNum.from_str(String(n));
const ratio = (n,d) => c.UnitInterval.new(bn(n),bn(d));
const historical = [...read('fees.rs').toString().matchAll(/^fn (tx_\w+)\(\) \{[\s\S]*?"(84[a-f0-9]+)"[\s\S]*?"(\d{5,6})"/gm)]
  .map(([,name,hex,expected]) => {
    const tx = c.Transaction.from_hex(hex);
    const fee = c.min_fee(tx, c.LinearFee.new(bn(500),bn(2))).to_str();
    if (tx.to_hex() !== hex || fee !== expected) throw Error(name);
    return { name, hex, fee: +fee, ledger: +fee - 500, hash: c.FixedTransaction.from_hex(hex).transaction_hash().to_hex() };
  });
if (historical.length !== 5) throw Error('fees.rs');
const execution = [[10,20,2,1,3,1],[22,33,12,6,33,11],[10,20,5,7,9,13],[22,33,7,5,13,9]]
  .map(([m,s,a,b,d,e]) => [m,s,a,b,d,e,+c.calculate_ex_units_ceil_cost(c.ExUnits.new(bn(m),bn(s)),
    c.ExUnitPrices.new(ratio(a,b),ratio(d,e))).to_str()]);
const references = [0,1000,25599,25600,25601,30000,51200,204800,1000000].map(n => [n,1,1000])
  .concat([[10000,0,1],[60000,15,1],[500,1,2],[84332,1,2]])
  .map(([size,n,d]) => [size,n,d,+c.min_ref_script_fee(size,ratio(n,d)).to_str()]);

const address = c.Address.from_hex('611c616f1acb460668a9b2f123c80372c2adad3583b9c6cd2b1deeed1c');
const outputs = [];
function output(name, cost, configure = () => {}, addr = address, assets) {
  function build(coin) {
    const value = c.Value.new(bn(coin));
    if (assets) value.set_multiasset(assets);
    const out = c.TransactionOutput.new(addr, value);
    configure(out);
    return out;
  }
  const price = c.DataCost.new_coins_per_byte(bn(cost));
  const fromZero = +c.min_ada_for_output(build(0), price).to_str();
  const coin = +c.min_ada_for_output(build(fromZero), price).to_str();
  outputs.push({ name, cost, fromZero, coin, hex: build(coin).to_hex() });
}
for (const cost of [0,1,2,336,337,4310,22000000]) output('ada',cost);
output('hash',4310,o => o.set_data_hash(c.DataHash.from_hex('14'.repeat(32))));
const datum = o => o.set_plutus_data(c.PlutusData.new_integer(c.BigInt.from_str('42')));
output('inline',4310,datum);
output('native',4310,o => o.set_script_ref(c.ScriptRef.new_native_script(c.NativeScript.from_hex('8204182a'))));
for (const v of [1,2,3]) output('v'+v,4310,o => {
  if (v === 2) datum(o);
  const script = c.PlutusScript[v === 1 ? 'new' : 'new_v'+v](Buffer.alloc(100,61));
  o.set_script_ref(c.ScriptRef.new_plutus_script(script));
});
function asset(addr,policy,name,amount) {
  const ma = c.MultiAsset.new();
  ma.set_asset(c.ScriptHash.from_hex(policy), c.AssetName.new(Buffer.from(name,'hex')), bn(amount));
  output(name,4310,undefined,c.ByronAddress.from_base58(addr).to_address(),ma);
}
asset('Ae2tdPwUPEZ5uzkzh1o2DHECiUi3iugvnnKHRisPgRRP3CTF4KCMvy54Xd3','00'.repeat(28),'00010203',1234);
asset('DdzFFzCqrht5sQ6gwv7tcc7JKPph7uP4JCB1GNeAN5XTmadgF9t1E4A1vhEZ5Ef8k3wRpDroes5pUQmWhUDkFYSJpbczr4QmJkqtRMVJ',
  'defce71d5df55e8041a94008fe0547f85e35f1725da1e87741510423','4c414d424f',254545845);
const root = c.Bip32PrivateKey.from_bip39_entropy(Buffer.from('0ccb74f36b7da1649a8144675522d4d8097c6412','hex'),Buffer.alloc(0));
const stake = [1852,1815,0].reduce((key,i) => key.derive(i+0x80000000),root)
  .derive(2).derive(0).to_public().to_raw_key().hash();
const fake = x => Buffer.from([x,239,181,120,142,135,19,200,68,223,211,43,46,145,222,30,48,159,239,255,213,85,248,39,204,158,225,100,1,2,3,4]);
const change = c.BaseAddress.new(0,c.Credential.from_scripthash(c.PlutusScript.new(fake(15)).hash()),
  c.Credential.from_keyhash(stake)).to_address();
output('change-with-datum',1,o => o.set_data_hash(c.DataHash.from_bytes(fake(20))),change);
const bundle = c.MultiAsset.new();
[Buffer.alloc(32,99),Buffer.from([0,1,2,3]),Buffer.from([4,5,6,7,8,9])].forEach((name,i) =>
  bundle.set_asset(c.ScriptHash.from_bytes(Buffer.alloc(28,i)),c.AssetName.new(name),bn(500)));
const value = c.Value.new(bn(50));
value.set_multiasset(bundle);
const tooBig = c.TransactionOutput.new(c.ByronAddress.from_base58('Ae2tdPwUPEZD9QQf2ZrcYV34pYJwxK4vqXaF8EXkup1eYH73zUScHReM42b').to_address(),value).to_hex();
const control = JSON.parse(read('execution.stdout')).results[0].freshTransaction;
const tx = c.Transaction.from_hex(control.transactionHex);
const witnesses = tx.witness_set();
const datums = c.PlutusList.new();
datums.add(c.PlutusData.new_integer(c.BigInt.from_str('42')));
witnesses.set_plutus_data(datums);
const fresh = c.Transaction.new(tx.body(), witnesses);
const freshHex = fresh.to_hex();
const freshHash = c.FixedTransaction.from_hex(freshHex).transaction_hash().to_hex();
save('vectors.json',{ historical, execution, references, outputs, tooBig, freshHex, freshHash });
const files = ['regenerate.cjs','fees.rs','cases.json','execution.stdout','driver-identity.stdout','koios.json','blockfrost.json','vectors.json'];
save('execution.json',{ version, wasmSha256: sha(wasm), pins, sha256: Object.fromEntries(files.map(file => [file,sha(read(file))])) });
