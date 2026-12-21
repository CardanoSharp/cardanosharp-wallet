const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const CSL = require(process.argv[2]);
const pkg = require(path.join(process.argv[2], 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0');
const sha = x => crypto.createHash('sha256').update(x).digest('hex');
const read = name => fs.readFileSync(path.join(__dirname, name));
const bn = n => CSL.BigNum.from_str(String(n));
const fake = x => Buffer.from([x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4]);
const genesis = CSL.GenesisKeyDelegation.new(CSL.GenesisHash.from_bytes(fake(1).subarray(0, 28)),
    CSL.GenesisDelegateHash.from_bytes(fake(2).subarray(0, 28)), CSL.VRFKeyHash.from_bytes(fake(3)));
const amounts = CSL.MIRToStakeCredentials.new();
amounts.insert(CSL.Credential.from_keyhash(CSL.Ed25519KeyHash.from_bytes(fake(2).subarray(0, 28))), CSL.Int.new(bn(1200)));
const mir = value => CSL.Certificate.new_move_instantaneous_rewards_cert(CSL.MoveInstantaneousRewardsCert.new(value));
const certificates = [
    CSL.Certificate.new_genesis_key_delegation(genesis),
    mir(CSL.MoveInstantaneousReward.new_to_other_pot(CSL.MIRPot.Reserves, bn(100))),
    mir(CSL.MoveInstantaneousReward.new_to_stake_creds(CSL.MIRPot.Treasury, amounts))
].map(c => CSL.Certificate.from_bytes(c.to_bytes()).to_hex());

const parameters = JSON.parse(read('../Governance/execution.json')).parameters;
const splits = [];
for (const name of ['protocol_param_update_ser_round_trip', 'fake_full_protocol_param_update']) {
    const all = JSON.parse(CSL.ProtocolParamUpdate.from_hex(parameters[name].hex).to_json());
    const d = name.startsWith('fake') ? [44444, 44444] : [16444, 17444];
    for (const era of ['Shelley', 'Allegra', 'Mary', 'Alonzo', 'Babbage']) {
        const data = { ...all, protocol_version: { major: 1, minor: 2 } };
        if (era !== 'Babbage') {
            data.d = JSON.parse(CSL.UnitInterval.new(...d.map(bn)).to_json());
            data.extra_entropy = { hash: null };
        }
        const stop = ['Alonzo', 'Babbage'].includes(era) ? 'pool_voting_thresholds' : 'ada_per_utxo_byte';
        const keys = Object.keys(all);
        for (const key of keys.slice(keys.indexOf(stop))) data[key] = null;
        const encode = () => CSL.ProtocolParamUpdate.from_json(JSON.stringify(data)).to_hex();
        const hex = encode();
        data.minfee_a = '0';
        splits.push({ name, era, hex, edited: encode() });
    }
}

const chain = [
    { era: 'Allegra', transactionIndex: 6, inclusionEpoch: 241, slot: 19154550, block: 'ecddd49fd187076a6203ccac858e30504113d063c953ef48d7100966bbf1e898',
      upstream: 'test_data/alonzo11.block', upstreamSha256: 'dc23fa436f216ad0bd3042941be3162a1e8da7922545e6458ceba23e7ca2b377',
      bodyRange: [2377,2766], witnessRange: [4537,5348], epoch: 242, key: 12,
      sha256: 'ee6fed5cdfb30aaefade2e6bb9986adf0b963bd57233f83b69b11f0a791c00c9', id: '8fd8ea3d1933e05f6d474d315e1ff0d60e567a79f73fd3cec98b9cdac54ba75a' },
    { era: 'Mary', transactionIndex: 6, inclusionEpoch: 258, slot: 26250031, block: '52fd6283bc5a1e6b78707a1534abfb3aa2499ca2c108741d5db6c8c7d99353ae',
      upstream: 'test_data/alonzo13.block', upstreamSha256: '4138fc0e730335dc7df355dea95c77149ddba40e97bbfe2cf085c30421113a76',
      bodyRange: [1991,2591], witnessRange: [6946,7757], epoch: 258, key: 13,
      sha256: '46aa594da908ee95ae19853deae6d4802e37282063fe5952711b89f5f58f5f82', id: '4820a52eb681843d119a70ed3af8b3feb43c964251d02733200d48fe1a83d6e8' },
    { era: 'Shelley', manifest: '../Foundation/chain-h14.manifest.json', epoch: 235, key: 14,
      sha256: 'e47649a59d2bdfe92c23e7387d0ea2a0db4e95d3e34a2774e790de93f8348d48', id: '1fbd16c1d1b1933f2f97a313db8c749bdcf65a39d996515b0f5e5535baad68e8' }
];
for (const row of chain) {
    row.network = 'mainnet';
    row.file = (row.key === 14 ? '../Foundation/' : '') + 'chain-h' + row.key + '.tx.cbor';
    const tx = read(row.file);
    const fixed = CSL.FixedTransaction.from_bytes(tx);
    if (sha(tx) !== row.sha256 || fixed.transaction_hash().to_hex() !== row.id) throw Error(row.file);
    row.transactionBodyRange = [1, 1 + fixed.raw_body().length];
    row.update = fixed.body().update().to_hex();
    row.feeSize = tx.length;
    fixed.sign_and_add_vkey_signature(CSL.PrivateKey.from_normal_bytes(Buffer.alloc(32)));
    row.signedWitnessSha256 = sha(fixed.raw_witness_set());
}
const signedExports = {};
for (const [form, tag] of [['list', ''], ['set', 'd90102']]) {
    const body = 'a400d90102800180020104' + tag + '8182008200581c' + '00'.repeat(28);
    const fixed = CSL.FixedTransaction.from_bytes(Buffer.from('84' + body + 'a0f5f6', 'hex'));
    fixed.sign_and_add_vkey_signature(CSL.PrivateKey.from_normal_bytes(Buffer.alloc(32)));
    const exported = CSL.FixedTransaction.from_bytes(fixed.to_bytes());
    const witness = exported.witness_set().vkeys().get(0);
    if (!witness.vkey().public_key().verify(exported.transaction_hash().to_bytes(), witness.signature()))
        throw Error('Invalid signature for certificate ' + form);
    signedExports[form] = exported.to_hex();
}

const files = fs.readdirSync(path.join(__dirname, 'ReferenceSources')).map(f => 'ReferenceSources/' + f);
files.push('../Certificates/ReferenceSources/certificates.rs', '../Certificates/ReferenceSources/fakes.rs',
    '../Governance/ReferenceSources/csl-serialization-protocol_param_update.rs', '../Governance/ReferenceSources/csl-fakes.rs',
    '../Foundation/chain-h14.manifest.json', 'regenerate.cjs');
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    ledgerCommit: 'eac9a8b9b21c07f33a5191bd4294648b2303fc40',
    pallasCommit: '2b111ca808d259510856d180272a7641d60e9cd2',
    historicalSourceOnly: '6746918cf4d046f73148aec30aba4f26bb2d8829',
    certificates, splits, chain, signedExports, artifacts: Object.fromEntries(files.map(f => [f, sha(read(f))]))
}, null, 2) + '\n');
