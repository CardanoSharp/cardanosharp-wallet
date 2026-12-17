const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const CSL = require(process.argv[2]);
const pkg = require(path.join(process.argv[2], 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0');
const bn = x => CSL.BigNum.from_str(String(x));
const sha = x => crypto.createHash('sha256').update(x).digest('hex');
const hex = x => Buffer.from(x).toString('hex');
const bodyHash = h => CSL.FixedTransaction.new_from_body_bytes(Buffer.from(h, 'hex')).transaction_hash().to_hex();
const fakeBytes32 = x => Buffer.from([x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4]);
const fakeKeyHash = x => CSL.Ed25519KeyHash.from_bytes(fakeBytes32(x).subarray(0, 28));
const fakeScriptHash = x => CSL.ScriptHash.from_bytes(fakeBytes32(x).subarray(0, 28));
const fakeTxHash = x => CSL.TransactionHash.from_bytes(Buffer.alloc(32, x));
const fakeAnchorDataHash = x => CSL.AnchorDataHash.from_bytes(fakeBytes32(x));
const anchorOf = (url, x) => CSL.Anchor.new(CSL.URL.new(url), fakeAnchorDataHash(x));
const fakeAnchor = () => anchorOf('https://iohk.io', 1);
const keyCred = x => CSL.Credential.from_keyhash(fakeKeyHash(x));
const scriptCred = x => CSL.Credential.from_scripthash(fakeScriptHash(x));
const rewardOf = (network, cred) => CSL.RewardAddress.new(network, cred);
const actionId = (x, i) => CSL.GovernanceActionId.new(fakeTxHash(x), i);
const ui = (n, d) => CSL.UnitInterval.new(bn(n), bn(d));
const k = keyCred(1), pool = fakeKeyHash(2), d = CSL.DRep.new_key_hash(fakeKeyHash(3));
const c = CSL.Certificate, coin = bn(100), anchor = anchorOf('https://iohk.io', 255);
const reg = x => c.new_stake_registration(CSL.StakeRegistration.new(keyCred(x)));
const unreg = x => c.new_stake_deregistration(CSL.StakeDeregistration.new(keyCred(x)));
const delegate = (x,y) => c.new_stake_delegation(CSL.StakeDelegation.new(keyCred(x), fakeKeyHash(y)));
const vote = target => c.new_vote_delegation(CSL.VoteDelegation.new(k, target));
const owners = CSL.Ed25519KeyHashes.new();
owners.add(pool);
owners.add(fakeKeyHash(3));
const relays = CSL.Relays.new();
relays.add(CSL.Relay.new_single_host_addr(CSL.SingleHostAddr.new(123,
    CSL.Ipv4.new(Buffer.from([127,0,0,1])), CSL.Ipv6.new(Buffer.from([127, ...Array(15).fill(1)])))));
relays.add(CSL.Relay.new_multi_host_name(CSL.MultiHostName.new(CSL.DNSRecordSRV.new('hi there'))));
relays.add(CSL.Relay.new_single_host_name(CSL.SingleHostName.new(123, CSL.DNSRecordAorAAAA.new('hi there'))));
const metadata = CSL.PoolMetadata.new(CSL.URL.new('https://iohk.io'), CSL.PoolMetadataHash.from_bytes(fakeBytes32(5)));
const params = CSL.PoolParams.new(fakeKeyHash(1), CSL.VRFKeyHash.from_bytes(fakeBytes32(2)), coin,
    bn(200), ui(110,220), rewardOf(0,k), owners, relays, metadata);
const cases = {
    stake: [reg(1), unreg(1), delegate(1,2),
        c.new_stake_registration(CSL.StakeRegistration.new_with_explicit_deposit(k, coin)),
        c.new_stake_deregistration(CSL.StakeDeregistration.new_with_explicit_refund(k, coin)), vote(d),
        c.new_stake_and_vote_delegation(CSL.StakeAndVoteDelegation.new(k, pool, d)),
        c.new_stake_registration_and_delegation(CSL.StakeRegistrationAndDelegation.new(k, pool, coin)),
        c.new_vote_registration_and_delegation(CSL.VoteRegistrationAndDelegation.new(k, d, coin)),
        c.new_stake_vote_registration_and_delegation(CSL.StakeVoteRegistrationAndDelegation.new(k, pool, d, coin)),
        vote(CSL.DRep.new_script_hash(fakeScriptHash(3))), vote(CSL.DRep.new_always_abstain()),
        vote(CSL.DRep.new_always_no_confidence())],
    collection: [reg(1), unreg(2), delegate(3,4)],
    duplicate: [reg(1), reg(2), reg(1)],
    committee: [
        c.new_committee_cold_resign(CSL.CommitteeColdResign.new(k)),
        c.new_committee_cold_resign(CSL.CommitteeColdResign.new(scriptCred(1))),
        c.new_committee_cold_resign(CSL.CommitteeColdResign.new_with_anchor(k, fakeAnchor())),
        c.new_committee_hot_auth(CSL.CommitteeHotAuth.new(k, keyCred(2))),
        c.new_drep_registration(CSL.DRepRegistration.new(k, coin)),
        c.new_drep_registration(CSL.DRepRegistration.new_with_anchor(k, coin, anchor)),
        c.new_drep_deregistration(CSL.DRepDeregistration.new(k, coin)),
        c.new_drep_update(CSL.DRepUpdate.new(k)),
        c.new_drep_update(CSL.DRepUpdate.new_with_anchor(k, anchor))],
    pool: [c.new_pool_registration(CSL.PoolRegistration.new(params)),
        c.new_pool_retirement(CSL.PoolRetirement.new(fakeKeyHash(1), 100))]
};
const bodies = {};
function capture(name, configure) {
    function build(fee) {
        const body = CSL.TransactionBody.new_tx_body(CSL.TransactionInputs.new(), CSL.TransactionOutputs.new(), bn(fee));
        configure(body);
        return body.to_hex();
    }
    const body = build(1), edited = build(2);
    bodies[name] = { body, hash: bodyHash(body), edited, editedHash: bodyHash(edited) };
}
for (const [name, items] of Object.entries(cases)) {
    const set = CSL.Certificates.new();
    for (const item of items) set.add(item);
    capture(name, b => b.set_certs(set));
}
const hot = CSL.Voter.new_constitutional_committee_hot_credential;
const rep = CSL.Voter.new_drep_credential;
const yes = CSL.VotingProcedure.new(CSL.VoteKind.Yes);
const no = CSL.VotingProcedure.new(CSL.VoteKind.No);
const abstain = CSL.VotingProcedure.new(CSL.VoteKind.Abstain);
const votes = CSL.VotingProcedures.new();
votes.insert(hot(k), actionId(1,42), yes);
capture('single', b => b.set_voting_procedures(votes));
votes.insert(hot(keyCred(2)), actionId(2,43), no);
votes.insert(hot(keyCred(3)), actionId(3,44), abstain);
capture('multiple', b => b.set_voting_procedures(votes));
const mixed = CSL.VotingProcedures.new();
for (const voter of [CSL.Voter.new_stake_pool_key_hash(fakeKeyHash(1)), rep(k), rep(scriptCred(1)), hot(k), hot(scriptCred(1))])
    mixed.insert(voter, actionId(1,42), yes);
mixed.insert(rep(k), actionId(2,0), abstain);
mixed.insert(rep(k), actionId(1,1), no);
mixed.insert(rep(k), actionId(1,42), CSL.VotingProcedure.new_with_anchor(CSL.VoteKind.No, fakeAnchor()));
capture('mixed', b => b.set_voting_procedures(mixed));

const read = file => fs.readFileSync(path.join(__dirname, file));
const sources = fs.readdirSync(path.join(__dirname, 'ReferenceSources')).sort().map(x => 'ReferenceSources/' + x);
const artifacts = Object.fromEntries([...sources, 'mary2.tx', 'vote.hex'].map(x => [x, sha(read(x))]));
const envelopes = {};
for (const file of Object.keys(artifacts).filter(x => /\.(json|tx|hex)$/.test(x))) {
    const input = file.endsWith('.json') ? JSON.parse(read(file)) : { cbor: read(file).toString().trim() };
    const tx = CSL.FixedTransaction.from_hex(input.cbor);
    const body = hex(tx.raw_body()), hash = bodyHash(body);
    if (input.tx_hash && input.tx_hash !== hash) throw new Error(file);
    if (!input.cbor.startsWith('84' + body)) throw new Error('Unexpected envelope');
    const network = file === 'vote.hex' ? null : 'mainnet';
    const era = file === 'mary2.tx' ? 'Mary' : file.includes('babbage') ? 'Babbage' : network ? 'Conway' : null;
    envelopes[file] = { network, era, inclusion: null, sha256: sha(Buffer.from(input.cbor, 'hex')),
        bodyStart: 1, bodyEndExclusive: 1 + body.length / 2, hash };
    // Each candidate has just inputs, outputs, fee, optional TTL, and certificates or votes.
    const original = tx.body();
    const fee = original.fee().checked_add(bn(1));
    const fresh = CSL.TransactionBody.new_tx_body(original.inputs(), original.outputs(), fee);
    if (original.ttl_bignum()) fresh.set_ttl(original.ttl_bignum());
    if (original.certs()) fresh.set_certs(original.certs());
    if (original.voting_procedures()) fresh.set_voting_procedures(original.voting_procedures());
    const rebuilt = fresh.to_hex();
    // The Mary certificate retains its original untagged owners when only the fee changes.
    let edited = rebuilt;
    if (file === 'mary2.tx') edited = rebuilt.replace('d9010281581cfb2b', '81581cfb2b');
    if (file === 'vote.hex') {
        const legacy = original.outputs().get(0).to_hex();
        const map = 'a200' + legacy.slice(2, 120) + '01' + legacy.slice(120);
        if (!body.includes(map)) throw new Error('Expected original map output');
        edited = rebuilt.replace(legacy, map);
    }
    Object.assign(envelopes[file], { rebuilt, edited, editedHash: bodyHash(edited) });
}
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version,
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    pallas: '2b111ca808d259510856d180272a7641d60e9cd2',
    prototype: 'b9d804d26ed4564661f46853c597469c8245ab3c',
    ledger: 'eac9a8b9b21c07f33a5191bd4294648b2303fc40',
    mesh: '208f4a235f6f8e055544f43cf24f886591db3957',
    wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    generatorSha256: sha(read('regenerate.cjs')), artifacts, bodies, envelopes
}, null, 2) + '\n');
