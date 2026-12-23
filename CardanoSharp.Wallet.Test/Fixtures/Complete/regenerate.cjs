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
const enterprise = c.Address.from_bech32('addr1vyy6nhfyks7wdu3dudslys37v252w2nwhv0fw2nfawemmnqs6l44z');
const byron = text => c.ByronAddress.from_base58(text).to_address();
const recipient = byron('Ae2tdPwUPEZD9QQf2ZrcYV34pYJwxK4vqXaF8EXkup1eYH73zUScHReM42b');
const change = byron('Ae2tdPwUPEZGUEsuMAhvDcy94LKsZxDjCbgaiBBMgYpR8sKf96xJmit7Eho');
const names = [null, Buffer.alloc(8,1), Buffer.alloc(11,2), Buffer.alloc(9,3)];
function value(coin, ...assets) {
  const ma = c.MultiAsset.new();
  for (const [p, name, amount] of assets)
    ma.set_asset(c.ScriptHash.from_bytes(Buffer.alloc(28,p)), c.AssetName.new(names[name] || name), n(amount));
  return assets.length ? c.Value.new_with_assets(n(coin), ma) : c.Value.new(n(coin));
}
const utxo = (i, amount, addr = enterprise) => c.TransactionUnspentOutput.new(
  c.TransactionInput.new(c.TransactionHash.from_bytes(Buffer.alloc(32,i)), 0), c.TransactionOutput.new(addr,amount));
function select(wallet, out, destination, fixed, maxValue, preserve = false) {
  const realistic = fixed == null;
  const cfg = c.TransactionBuilderConfigBuilder.new()
    .fee_algo(realistic ? linear : c.LinearFee.new(n(0),n(fixed)))
    .pool_deposit(n(realistic ? 500000000 : 1)).key_deposit(n(realistic ? 2000000 : 1))
    .max_tx_size(8000).max_value_size(maxValue).coins_per_utxo_byte(n(realistic ? 4310 : 1))
    .do_not_burn_extra_change(preserve);
  const priced = maxValue === 5000 ? cfg.ex_unit_prices(c.ExUnitPrices.new(ratio(577,10000),ratio(721,10000000)))
    .ref_script_coins_per_byte(ratio(1,2)) : cfg;
  const builder = c.TransactionBuilder.new(priced.build());
  const pool = c.TransactionUnspentOutputs.new();
  wallet.forEach(u => pool.add(u));
  builder.add_output(out);
  builder.add_inputs_from_and_change(pool,c.CoinSelectionStrategyCIP2.LargestFirstMultiAsset,c.ChangeConfig.new(destination));
  const tx = builder.build_tx();
  return { wallet: wallet.map(u => Buffer.from(u.to_bytes()).toString('hex')), change: destination.to_hex(),
    fixed, maxValue, preserve, body: tx.body().to_hex(), id: c.FixedTransaction.from_bytes(tx.to_bytes()).transaction_hash().to_hex() };
}
const multi = select([value(150), value(200,[1,1,10],[1,2,1],[2,2,2]), value(10,[1,1,20],[2,3,4]),
  value(50,[2,1,5],[1,2,15]), value(10,[1,1,10],[1,2,10]), value(10,[1,2,10],[2,2,3]),
  value(900), value(100)].map((v,i) => utxo(i,v)),
  c.TransactionOutput.new(enterprise,value(415,[1,1,5],[1,2,1],[2,2,2],[2,3,4])),change,0,4000);
const minimum = select([
  '82825820731224c9d2bc3528578009fec9f9e34a67110aca2bd4dde0f050845a2daf660d0082583900436075347d6a452eba4289ae345a8eb15e73eb80979a7e817d988fc56c8e2cfd5a9478355fa1d60759f93751237af3299d7faa947023e493821a001deabfa1581c9a5e0d55cdf4ce4e19c8acbff7b4dafc890af67a594a4c46d7dd1c0fa14001',
  '82825820a04996d5ef87fdece0c74625f02ee5c1497a06e0e476c5095a6b0626b295074a00825839001772f234940519e71318bb9c5c8ad6eacfe8fd91a509050624e3855e6c8e2cfd5a9478355fa1d60759f93751237af3299d7faa947023e4931a0016e360'
].map(h => c.TransactionUnspentOutput.from_bytes(Buffer.from(h,'hex'))),
  c.TransactionOutput.new(c.Address.from_bech32('addr_test1qppkqaf5044y2t46g2y6udz636c4uultszte5l5p0kvgl3tv3ck06k550q64lgwkqavljd63yda0x2va074fguprujfsjre4xh'),value(969750)),
  c.Address.from_bech32('addr_test1qqzf7fhgm0gf370ngxgpskg5c3kgp2g0u4ltxlrmsvumaztv3ck06k550q64lgwkqavljd63yda0x2va074fguprujfs43mc83'),null,4000);
const split = select([utxo(0,value(1000,[0,Buffer.alloc(32,99),500],[1,Buffer.from([0,1,2,3]),500],
  [2,Buffer.from([4,5,6,7,8,9]),500]),byron('Ae2tdPwUPEZ5uzkzh1o2DHECiUi3iugvnnKHRisPgRRP3CTF4KCMvy54Xd3'))],
  c.TransactionOutput.new(recipient,value(208)),change,1,100);
const dust = preserve => select([utxo(0,value(2000000)),utxo(1,value(1000000))],
  c.TransactionOutput.new(recipient,value(1000000)),change,null,5000,preserve);
function retryChange() {
  const b = c.TransactionBuilder.new(config);
  const token = (policy, name = 1) => [policy,Buffer.from([name]),1];
  b.add_regular_input(address(2),input,value(2500000,token(1)));
  b.add_output(c.TransactionOutput.new(address(1),value(2000000)));
  const pool = c.TransactionUnspentOutputs.new();
  pool.add(utxo(2,value(6000000,token(2),token(3)),address(2)));
  pool.add(utxo(3,value(5000000,token(4),token(4,2),token(4,3)),address(2)));
  b.add_inputs_from_and_change(pool,c.CoinSelectionStrategyCIP2.LargestFirstMultiAsset,c.ChangeConfig.new(address(1)));
  const tx = b.build_tx();
  return { body:tx.body().to_hex(), id:c.FixedTransaction.from_bytes(tx.to_bytes()).transaction_hash().to_hex() };
}
save('selection.json',{retry:retryChange(), multi, minimum, split, burn:dust(false), preserve:dust(true)});
const cert = c.Certificate;
const hash = index => c.Ed25519KeyHash.from_bytes(Buffer.from(String(index).padStart(28,'0')));
const meshStake = credential(hash(1)), poolHash = hash(7), rep = credential(hash(3));
const drep = c.DRep.new_key_hash(hash(3));
const anchor = c.Anchor.new(c.URL.new('https://example.com/a.json'), c.AnchorDataHash.from_bytes(Buffer.alloc(32,0xab)));
const registration = cred => cert.new_stake_registration(c.StakeRegistration.new_with_explicit_deposit(cred,n(2000000)));
const regRep = cert.new_drep_registration(c.DRepRegistration.new_with_anchor(rep,n(500000000),anchor));
const owners = c.Ed25519KeyHashes.new();
owners.add(hash(1));
const relays = c.Relays.new();
relays.add(c.Relay.new_single_host_addr(c.SingleHostAddr.new(3001,c.Ipv4.new(Buffer.from([10,0,0,1])))));
relays.add(c.Relay.new_single_host_addr(c.SingleHostAddr.new(undefined,undefined,
  c.Ipv6.new(Buffer.from('20010db8000000000000000000000001','hex')))));
relays.add(c.Relay.new_single_host_name(c.SingleHostName.new(3001,c.DNSRecordAorAAAA.new('relay.example.com'))));
relays.add(c.Relay.new_multi_host_name(c.MultiHostName.new(c.DNSRecordSRV.new('_relays._tcp.example.com'))));
const metadata = c.PoolMetadata.new(c.URL.new('https://example.com/p.json'),c.PoolMetadataHash.from_bytes(Buffer.alloc(32,0xef)));
const poolParams = c.PoolParams.new(poolHash,c.VRFKeyHash.from_bytes(Buffer.alloc(32,0xcd)),n(1000000000),
  n(340000000),ratio(1,100),c.RewardAddress.new(1,meshStake),owners,relays,metadata);
function certificates(...items) {
  const b = c.TransactionBuilder.new(config);
  b.add_regular_input(address(2),input,value(600000000));
  const batch = c.CertificatesBuilder.new();
  items.forEach(item => batch.add(item));
  b.set_certs_builder(batch);
  b.set_fee(n(1000000));
  b.add_change_if_needed(address(1));
  const tx = b.build_tx();
  const fixed = c.FixedTransaction.from_bytes(tx.to_bytes());
  return { body:tx.body().to_hex(), id:fixed.transaction_hash().to_hex(),
    deposit:+b.get_deposit().to_str(), refund:+b.get_implicit_input().coin().to_str() };
}
const known = certificates(registration(credential(key(3).to_public().hash())));
const knownOwners = c.Ed25519KeyHashes.new();
knownOwners.add(key(3).to_public().hash());
const knownPool = certificates(cert.new_pool_registration(c.PoolRegistration.new(c.PoolParams.new(
  key(4).to_public().hash(),poolParams.vrf_keyhash(),poolParams.pledge(),poolParams.cost(),ratio(1,100),
  c.RewardAddress.new(0,credential(key(3).to_public().hash())),knownOwners,relays,metadata))));
for (const [row, indexes] of [[known,[2,3]], [knownPool,[2,3,4]]]) {
  const signed = c.FixedTransaction.from_bytes(Buffer.from('84'+row.body+'a0f5f6','hex'));
  indexes.forEach(i => signed.sign_and_add_vkey_signature(key(i)));
  row.keys = indexes.map(i => key(i).to_hex());
  row.signed = Buffer.from(signed.to_bytes()).toString('hex');
}
save('deposits.json',{
  stake:certificates(registration(meshStake)),
  legacy:certificates(cert.new_stake_registration(c.StakeRegistration.new(meshStake))),
  stakePool:certificates(cert.new_stake_registration_and_delegation(c.StakeRegistrationAndDelegation.new(meshStake,poolHash,n(2000000)))),
  vote:certificates(cert.new_vote_registration_and_delegation(c.VoteRegistrationAndDelegation.new(meshStake,c.DRep.new_always_abstain(),n(2000000)))),
  both:certificates(cert.new_stake_vote_registration_and_delegation(c.StakeVoteRegistrationAndDelegation.new(meshStake,poolHash,drep,n(2000000)))),
  drep:certificates(regRep),
  lifecycle:certificates(regRep,cert.new_drep_update(c.DRepUpdate.new(rep)),cert.new_drep_deregistration(c.DRepDeregistration.new(rep,n(500000000)))),
  pool:certificates(cert.new_pool_registration(c.PoolRegistration.new(poolParams))),
  known, knownPool
});
function collateralCase(mode, pct = 150) {
  const b = c.TransactionBuilder.new(config);
  const pool = c.TransactionUnspentOutputs.new();
  const inputs = c.TxInputsBuilder.new();
  const fake = x => Buffer.from([x,239,181,120,142,135,19,200,68,223,211,43,46,145,222,30,
    48,159,239,255,213,85,248,39,204,158,225,100,1,2,3,4]);
  if (mode === 'flow') {
    minimum.wallet.forEach(hex => pool.add(c.TransactionUnspentOutput.from_bytes(Buffer.from(hex,'hex'))));
    const u = pool.get(1);
    inputs.add_regular_input(u.output().address(), u.input(), u.output().amount());
    b.set_collateral(inputs);
    b.add_output(c.TransactionBody.from_hex(minimum.body).outputs().get(0));
    b.add_inputs_from_and_change_with_collateral_return(pool, c.CoinSelectionStrategyCIP2.LargestFirstMultiAsset,
      c.ChangeConfig.new(c.Address.from_hex(minimum.change)), n(pct));
  } else {
    const amount = value(2000000);
    if (mode === 'assets') {
      const policy = c.NativeScript.new_script_pubkey(c.ScriptPubkey.new(c.Ed25519KeyHash.from_bytes(fake(234).subarray(0,28))));
      const ma = c.MultiAsset.new();
      ma.set_asset(policy.hash(), c.AssetName.new(fake(235)), n(123));
      amount.set_multiasset(ma);
    }
    const u = utxo(0,amount,address(0));
    pool.add(u);
    inputs.add_regular_input(address(0),u.input(),amount);
    b.set_collateral(inputs);
    b.set_fee(n(123456));
    b.set_total_collateral_and_return(n(mode === 'assets' ? 345678 : 2000000), address(1));
    b.add_regular_input(address(2),input,value(10000000));
    b.add_output(c.TransactionOutput.new(address(1),value(9876544)));
  }
  const tx = mode === 'flow' ? b.build_tx() : c.Transaction.new(b.build(),c.TransactionWitnessSet.new());
  return { wallet: Array.from({length:pool.len()},(_,i)=>Buffer.from(pool.get(i).to_bytes()).toString('hex')),
    tx: tx.to_hex(), sha256: sha(tx.to_bytes()), body: tx.body().to_hex(),
    id: c.FixedTransaction.from_bytes(tx.to_bytes()).transaction_hash().to_hex() };
}
let short;
try { collateralCase('flow',15000); } catch(e) { short = String(e); }
if (!short) throw Error('expected insufficient collateral');
const models = c.Costmdls.new();
models.insert(c.Language.new_plutus_v3(), c.CostModel.from_json(
  JSON.stringify(require('../Fees/blockfrost.json').cost_models_raw.PlutusV3.map(String))));
const spends = c.Redeemers.new();
for (const i of [0,1]) spends.add(c.Redeemer.new(c.RedeemerTag.new_spend(), n(i),
  c.PlutusData.from_hex(i ? 'd8799f02ff' : 'd8799f01ff'), c.ExUnits.new(n(5000),n(7000))));
const scriptHash = c.hash_script_data(spends,models).to_hex();
save('scripts.json', {hash:scriptHash, redeemers:spends.to_hex(), flow:collateralCase('flow'),assets:collateralCase('assets'),zero:collateralCase('zero'),short});
const { pins } = require('../Fees/execution.json');
save('execution.json', {
  version, wasmSha256: sha(fs.readFileSync(path.join(pkg, 'cardano_serialization_lib_bg.wasm'))),
  pins,
  sourceSha256: {
    'packages/mesh-transaction/src/tx-builder/builder.ts': '92dfdd7e52389df3487ffeab6162de10f03e56b8c3759559e4eb7ee74d6b702b',
    'packages/mesh-transaction/test/tx-builder/builder.test.ts': '245e077b783bfc2039be661def6442f364fd7319784b5cd7c06f07e4a3dcd4c5',
    'packages/mesh-transaction/test/tx-builder/selection.test.ts': '8294af4021539907143ebd119386b3cb01e565c148c50089f6648f32721025c4',
    'packages/mesh-transaction/test/test-util.ts': '787f37126c77c6355b739b7ea24168059167c4c994579e86536cb3daa9fe3b31',
    'packages/mesh-transaction/src/tx-builder/balance.ts': 'eb7fddcbe984f252da4ed8d675f7374a3e4fd74cbff6d5b209afb400451afdda',
    'packages/mesh-transaction/test/tx-builder/parts/certificates.test.ts': '494db140cb5f0430d9203f8c0bc0a0105118c43f50c4e0cda1c9097f5ee396c5',
    'rust/src/tests/fakes.rs': 'd5b4af768d2f4ec49c88fc93c5bda02bd7dc934793785ec64e98c446ae955e94',
    'rust/src/tests/builders/tx_builder.rs': 'a752993036e0067cacb05f77542c604caa1baed8d3e423c70278da25e67d906e',
    'rust/src/builders/tx_builder.rs': 'd5cd21a15b59b055e936ecefd780ff52fe84f523f074ae4f483d630195a67533'
  },
  sha256: Object.fromEntries(['regenerate.cjs', 'scripts.json', 'vectors.json', 'selection.json', 'deposits.json', '../Fees/vectors.json', '../Certificates/execution.json', '../Fees/blockfrost.json', '../Signing/vectors.json']
    .map(file => [file, sha(fs.readFileSync(file))]))
});
