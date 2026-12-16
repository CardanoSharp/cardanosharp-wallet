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
const outcome = fn => { try { return fn(); } catch { return 'rejected'; } };

// fakes.rs helpers translated through CSL's public API
const root = CSL.Bip32PrivateKey.from_bip39_entropy(Buffer.from('0ccb74f36b7da1649a8144675522d4d8097c6412', 'hex'), Buffer.alloc(0));
const account = root.derive(0x80000000 + 1852).derive(0x80000000 + 1815).derive(0x80000000);
const stake = CSL.Credential.from_keyhash(account.derive(2).derive(0).to_public().to_raw_key().hash());
const fakeBaseAddress = i => CSL.BaseAddress.new(0, CSL.Credential.from_keyhash(account.derive(0).derive(i).to_public().to_raw_key().hash()), stake).to_address();
const fakeRewardAddress = i => CSL.RewardAddress.new(0, CSL.Credential.from_keyhash(account.derive(1).derive(i).to_public().to_raw_key().hash()));
const fakeBytes32 = x => Buffer.from([x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4]);
const fakeKeyHash = x => CSL.Ed25519KeyHash.from_bytes(fakeBytes32(x).subarray(0, 28));
const fakeScriptHash = x => CSL.ScriptHash.from_bytes(fakeBytes32(x).subarray(0, 28));
const fakeTxHash = x => CSL.TransactionHash.from_bytes(Buffer.alloc(32, x));
const fakeAnchorDataHash = x => CSL.AnchorDataHash.from_bytes(fakeBytes32(x));
const anchorOf = (url, x) => CSL.Anchor.new(CSL.URL.new(url), fakeAnchorDataHash(x));
const fakeAnchor = () => anchorOf('https://iohk.io', 1);
const fakeTxInput = (x, i = 0) => CSL.TransactionInput.new(fakeTxHash(x), i);
const fakeTxOutput = x => CSL.TransactionOutput.new(fakeBaseAddress(x), CSL.Value.new(bn(1000000)));
const keyCred = x => CSL.Credential.from_keyhash(fakeKeyHash(x));
const scriptCred = x => CSL.Credential.from_scripthash(fakeScriptHash(x));
const rewardOf = (network, cred) => CSL.RewardAddress.new(network, cred);
const actionId = (x, i) => CSL.GovernanceActionId.new(fakeTxHash(x), i);
const ui = (n, d) => CSL.UnitInterval.new(bn(n), bn(d));
const inputsOf = (...xs) => { const s = CSL.TransactionInputs.new(); for (const x of xs) s.add(x); return s; };
const outputsOf = (...xs) => { const s = CSL.TransactionOutputs.new(); for (const x of xs) s.add(x); return s; };
const proposalsOf = (...xs) => { const s = CSL.VotingProposals.new(); for (const x of xs) s.add(x); return s; };
const credentialsOf = (...xs) => { const s = CSL.Credentials.new(); for (const x of xs) s.add(x); return s; };
const withdrawalsOf = (...entries) => { const w = CSL.TreasuryWithdrawals.new(); for (const [a, c] of entries) w.insert(a, bn(c)); return w; };
const proposal = (action, reward, deposit, anchor = fakeAnchor()) => CSL.VotingProposal.new(action, anchor, reward, bn(deposit));
const listOf = (s, f) => { const r = []; for (let i = 0; i < s.len(); i++) r.push(f(s.get(i))); return r; };

const optionalFields = ['ttl_bignum', 'certs', 'withdrawals', 'update', 'auxiliary_data_hash', 'validity_start_interval_bignum', 'mint',
    'script_data_hash', 'collateral', 'required_signers', 'network_id', 'collateral_return', 'total_collateral', 'reference_inputs',
    'voting_procedures', 'voting_proposals', 'current_treasury_value', 'donation'];
const setterFor = f => f === 'ttl_bignum' ? 'set_ttl' : 'set_' + f;
function withFee(body, fee) {
    const copy = CSL.TransactionBody.new_tx_body(body.inputs(), body.outputs(), bn(fee));
    for (const f of optionalFields) { const v = body[f](); if (v !== undefined) copy[setterFor(f)](v); }
    return copy;
}
const opt = (v, f) => v === undefined || v === null ? null : f(v);
const credentialText = c => (c.kind() === CSL.CredKind.Script ? 'script:' + c.to_scripthash().to_hex() : 'key:' + c.to_keyhash().to_hex());
const idText = id => opt(id, x => x.transaction_id().to_hex() + '#' + x.index());
const ratio = u => [u.numerator().to_str(), u.denominator().to_str()];
const anchorFields = a => ({ url: a.url().url(), dataHash: a.anchor_data_hash().to_hex() });
function actionFields(action) {
    const kind = action.kind();
    switch (kind) {
        case CSL.GovernanceActionKind.ParameterChangeAction: {
            const a = action.as_parameter_change_action();
            return { kind, previous: idText(a.gov_action_id()), update: a.protocol_param_updates().to_hex(), policyHash: opt(a.policy_hash(), x => x.to_hex()) };
        }
        case CSL.GovernanceActionKind.HardForkInitiationAction: {
            const a = action.as_hard_fork_initiation_action();
            return { kind, previous: idText(a.gov_action_id()), major: a.protocol_version().major(), minor: a.protocol_version().minor() };
        }
        case CSL.GovernanceActionKind.TreasuryWithdrawalsAction: {
            const a = action.as_treasury_withdrawals_action();
            const w = a.withdrawals();
            return { kind, withdrawals: listOf(w.keys(), k => [hex(k.to_address().to_bytes()), w.get(k).to_str()]), policyHash: opt(a.policy_hash(), x => x.to_hex()) };
        }
        case CSL.GovernanceActionKind.NoConfidenceAction:
            return { kind, previous: idText(action.as_no_confidence_action().gov_action_id()) };
        case CSL.GovernanceActionKind.UpdateCommitteeAction: {
            const a = action.as_new_committee_action();
            const c = a.committee();
            return { kind, previous: idText(a.gov_action_id()), membersToRemove: listOf(a.members_to_remove(), credentialText),
                members: listOf(c.members_keys(), k => [credentialText(k), String(c.get_member_epoch(k))]), quorum: ratio(c.quorum_threshold()) };
        }
        case CSL.GovernanceActionKind.NewConstitutionAction: {
            const a = action.as_new_constitution_action();
            return { kind, previous: idText(a.gov_action_id()), anchor: anchorFields(a.constitution().anchor()), scriptHash: opt(a.constitution().script_hash(), x => x.to_hex()) };
        }
        case CSL.GovernanceActionKind.InfoAction:
            return { kind };
    }
    throw new Error('Unknown action kind ' + kind);
}
const proposalFields = p => ({ deposit: p.deposit().to_str(), rewardAccount: hex(p.reward_account().to_address().to_bytes()), anchor: anchorFields(p.anchor()), action: actionFields(p.governance_action()) });
const proposalsOfBody = body => { const p = body.voting_proposals(); return p ? listOf(p, x => ({ hex: x.to_hex(), fields: proposalFields(x) })) : null; };
const bodyWith = (fee, proposals) => {
    const body = CSL.TransactionBody.new_tx_body(inputsOf(fakeTxInput(1)), outputsOf(fakeTxOutput(2)), bn(fee));
    body.set_voting_proposals(proposals);
    return body;
};
const bodyCase = (body, editedFee) => {
    const edited = withFee(body, editedFee);
    if (CSL.TransactionBody.from_bytes(body.to_bytes()).to_hex() !== body.to_hex()) throw new Error('Body round trip');
    return { body: body.to_hex(), bodyHash: bodyHash(body.to_hex()), proposals: proposalsOfBody(body), editedFee: String(editedFee), editedBody: edited.to_hex(), editedBodyHash: bodyHash(edited.to_hex()) };
};

// Ticket 11 first test: a treasury proposal with a policy hash survives a fee edit
const treasury = CSL.GovernanceAction.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new_with_policy_hash(
    withdrawalsOf([rewardOf(1, keyCred(1)), '4294967301'], [rewardOf(0, scriptCred(2)), 2]), fakeScriptHash(3)));
const bodies = {
    treasuryProposal: bodyCase(bodyWith(170000, proposalsOf(proposal(treasury, fakeRewardAddress(1), '100000000000'))), 170001)
};


// Conway-only adaptation of fakes.rs fake_full_protocol_param_update: keys 12-14 (d, extra_entropy, protocol_version) dropped
const fakeCostModelsV1 = [197209, 0, 1, 1, 396231, 621, 0, 1, 150000, 1000, 0, 1, 150000, 32, 2477736, 29175, 4,
    29773, 100, 29773, 100, 29773, 100, 29773, 100, 29773, 100, 29773, 100, 100, 100,
    29773, 100, 150000, 32, 150000, 32, 150000, 32, 150000, 1000, 0, 1, 150000, 32, 150000,
    1000, 0, 8, 148000, 425507, 118, 0, 1, 1, 150000, 1000, 0, 8, 150000, 112536, 247, 1,
    150000, 10000, 1, 136542, 1326, 1, 1000, 150000, 1000, 1, 150000, 32, 150000, 32,
    150000, 32, 1, 1, 150000, 1, 150000, 4, 103599, 248, 1, 103599, 248, 1, 145276, 1366,
    1, 179690, 497, 1, 150000, 32, 150000, 32, 150000, 32, 150000, 32, 150000, 32, 150000,
    32, 148000, 425507, 118, 0, 1, 1, 61516, 11218, 0, 1, 150000, 32, 148000, 425507, 118,
    0, 1, 1, 148000, 425507, 118, 0, 1, 1, 2477736, 29175, 4, 0, 82363, 4, 150000, 5000, 0,
    1, 150000, 32, 197209, 0, 1, 1, 150000, 32, 150000, 32, 150000, 32, 150000, 32, 150000,
    32, 150000, 32, 150000, 32, 3345831, 1, 1];
const costModel = values => { const m = CSL.CostModel.new(); values.forEach((v, i) => m.set(i, CSL.Int.from_str(String(v)))); return m; };
const fakeCostModels = () => { const c = CSL.Costmdls.new(); c.insert(CSL.Language.new_plutus_v1(), costModel(fakeCostModelsV1)); return c; };
const poolThresholds = (...r) => CSL.PoolVotingThresholds.new(...r.map(([n, d]) => ui(n, d)));
const drepThresholds = (...r) => CSL.DRepVotingThresholds.new(...r.map(([n, d]) => ui(n, d)));
const fakePoolThresholds = () => poolThresholds([44401, 44402], [44403, 44404], [44405, 44406], [44406, 44407], [44408, 44409]);
const fakeDRepThresholds = () => drepThresholds([44401, 44402], [44403, 44404], [44405, 44406], [44406, 44407], [44408, 44409],
    [44410, 44411], [44412, 44412], [44414, 44415], [44416, 44417], [44418, 44419]);
function conwayUpdate(v) {
    const u = CSL.ProtocolParamUpdate.new();
    u.set_minfee_a(bn(v.minFeeA)); u.set_minfee_b(bn(v.minFeeB)); u.set_max_block_body_size(v.maxBlockBodySize); u.set_max_tx_size(v.maxTxSize);
    u.set_max_block_header_size(v.maxBlockHeaderSize); u.set_key_deposit(bn(v.keyDeposit)); u.set_pool_deposit(bn(v.poolDeposit)); u.set_max_epoch(v.maxEpoch);
    u.set_n_opt(v.nOpt); u.set_pool_pledge_influence(ui(...v.poolPledgeInfluence)); u.set_expansion_rate(ui(...v.expansionRate));
    u.set_treasury_growth_rate(ui(...v.treasuryGrowthRate)); u.set_min_pool_cost(bn(v.minPoolCost)); u.set_ada_per_utxo_byte(bn(v.adaPerUtxoByte));
    u.set_cost_models(fakeCostModels());
    u.set_execution_costs(CSL.ExUnitPrices.new(ui(577, 10000), ui(721, 10000000)));
    u.set_max_tx_ex_units(CSL.ExUnits.new(bn(842996), bn(246100241))); u.set_max_block_ex_units(CSL.ExUnits.new(bn(842996), bn(246100241)));
    u.set_max_value_size(v.maxValueSize); u.set_collateral_percentage(v.collateralPercentage); u.set_max_collateral_inputs(v.maxCollateralInputs);
    u.set_pool_voting_thresholds(fakePoolThresholds()); u.set_drep_voting_thresholds(fakeDRepThresholds());
    u.set_min_committee_size(v.minCommitteeSize); u.set_committee_term_limit(v.committeeTermLimit);
    u.set_governance_action_validity_period(v.governanceActionValidityPeriod); u.set_governance_action_deposit(bn(v.governanceActionDeposit));
    u.set_drep_deposit(bn(v.drepDeposit)); u.set_drep_inactivity_period(v.drepInactivityPeriod); u.set_ref_script_coins_per_byte(ui(...v.refScriptCoinsPerByte));
    return u;
}
const same = x => ({ minFeeA: x, minFeeB: x, maxBlockBodySize: x, maxTxSize: x, maxBlockHeaderSize: x, keyDeposit: x, poolDeposit: x, maxEpoch: x, nOpt: x,
    poolPledgeInfluence: [x, x], expansionRate: [x, x], treasuryGrowthRate: [x, x], minPoolCost: x, adaPerUtxoByte: x, maxValueSize: x,
    collateralPercentage: x, maxCollateralInputs: x, minCommitteeSize: x, committeeTermLimit: x, governanceActionValidityPeriod: x,
    governanceActionDeposit: x, drepDeposit: x, drepInactivityPeriod: x, refScriptCoinsPerByte: [x, x] });
const fakeFullConwayUpdate = () => conwayUpdate(same(44444));

// SRC-GOV-ACTIONS: serialization/governance/proposals.rs and protocol_types/governance/proposals.rs
const committeeOf = (quorum, ...members) => { const c = CSL.Committee.new(ui(...quorum)); for (const [cred, epoch] of members) c.add_member(cred, epoch); return c; };
const sourceCommittee = () => committeeOf([1, 2], [keyCred(1), 1], [scriptCred(2), 2]);
const constitutionOf = (hash) => hash ? CSL.Constitution.new_with_script_hash(anchorOf('https://iohk.io', 1), hash) : CSL.Constitution.new(anchorOf('https://iohk.io', 1));
const G = CSL.GovernanceAction;
const adaptedTreasury = () => withdrawalsOf([rewardOf(1, keyCred(1)), 1], [rewardOf(0, keyCred(2)), 2]);
const actionSources = {
    hard_fork_initiation_action_ser_round_trip: G.new_hard_fork_initiation_action(CSL.HardForkInitiationAction.new(CSL.ProtocolVersion.new(1, 2))),
    hard_fork_initiation_action_with_action_id_ser_round_trip: G.new_hard_fork_initiation_action(CSL.HardForkInitiationAction.new_with_action_id(actionId(1, 0), CSL.ProtocolVersion.new(1, 2))),
    new_committee_action_ser_round_trip: G.new_new_committee_action(CSL.UpdateCommitteeAction.new(sourceCommittee(), credentialsOf(keyCred(1), scriptCred(2)))),
    new_committee_action_with_action_id_ser_round_trip: G.new_new_committee_action(CSL.UpdateCommitteeAction.new_with_action_id(actionId(1, 0), sourceCommittee(), credentialsOf(keyCred(1), scriptCred(2)))),
    new_committee_action_with_empty_ser_round_trip: G.new_new_committee_action(CSL.UpdateCommitteeAction.new(committeeOf([1, 2]), credentialsOf())),
    new_committee_action_setters_getters_test: G.new_new_committee_action(CSL.UpdateCommitteeAction.new_with_action_id(actionId(1, 1), committeeOf([1, 2]), credentialsOf(keyCred(1), keyCred(2)))),
    new_constitution_action_ser_round_trip: G.new_new_constitution_action(CSL.NewConstitutionAction.new(constitutionOf())),
    new_constitution_action_with_action_id_ser_round_trip: G.new_new_constitution_action(CSL.NewConstitutionAction.new_with_action_id(actionId(1, 0), constitutionOf())),
    constitution_with_script_hash_ser_round_trip: G.new_new_constitution_action(CSL.NewConstitutionAction.new(constitutionOf(fakeScriptHash(1)))),
    no_confidence_action_ser_round_trip: G.new_no_confidence_action(CSL.NoConfidenceAction.new()),
    no_confidence_action_with_action_id_ser_round_trip: G.new_no_confidence_action(CSL.NoConfidenceAction.new_with_action_id(actionId(1, 0))),
    treasury_withdrawals_action_ser_round_trip: G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new(adaptedTreasury())),
    treasury_withdrawals_action_with_script_hash_ser_round_trip: G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new_with_policy_hash(adaptedTreasury(), fakeScriptHash(1))),
    treasury_withdrawals_setters_getters_test: G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new(withdrawalsOf([rewardOf(1, keyCred(1)), 100], [rewardOf(1, keyCred(2)), 200]))),
    info_action: G.new_info_action(CSL.InfoAction.new()),
    parameter_change_action_ser_round_trip: G.new_parameter_change_action(CSL.ParameterChangeAction.new(fakeFullConwayUpdate())),
    parameter_change_action_with_action_id_ser_round_trip: G.new_parameter_change_action(CSL.ParameterChangeAction.new_with_action_id(actionId(1, 0), fakeFullConwayUpdate())),
    parameter_change_action_with_script_hash: G.new_parameter_change_action(CSL.ParameterChangeAction.new_with_policy_hash(fakeFullConwayUpdate(), fakeScriptHash(1)))
};
const actions = {};
for (const [name, action] of Object.entries(actionSources)) {
    if (G.from_hex(action.to_hex()).to_hex() !== action.to_hex()) throw new Error(name);
    actions[name] = { hex: action.to_hex(), fields: actionFields(action) };
}
// The source treasury cases use RewardAddress::new(2, ...): header e2 has reserved network bits
const sourceTreasury = withdrawalsOf([rewardOf(1, keyCred(1)), 1], [rewardOf(2, keyCred(2)), 2]);
const unadaptedTreasury = { hex: G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new(sourceTreasury)).to_hex() };

const sourceProposals = () => [
    proposal(G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new(adaptedTreasury())), fakeRewardAddress(1), 100),
    proposal(G.new_no_confidence_action(CSL.NoConfidenceAction.new()), fakeRewardAddress(2), 200),
    proposal(G.new_info_action(CSL.InfoAction.new()), fakeRewardAddress(3), 300)
];
const setCase = set => ({ hex: set.to_hex(), items: listOf(set, x => ({ hex: x.to_hex(), fields: proposalFields(x) })) });
const dedup = proposalsOf();
const dedupItems = [proposal(G.new_no_confidence_action(CSL.NoConfidenceAction.new()), fakeRewardAddress(1), 100),
    proposal(G.new_parameter_change_action(CSL.ParameterChangeAction.new(fakeFullConwayUpdate())), fakeRewardAddress(2), 100)];
const dedupAdds = [dedup.add(dedupItems[0]), dedup.add(dedupItems[1]), dedup.add(dedupItems[0])];
const taggedSet = proposalsOf(...sourceProposals());
const untagged = taggedSet.to_hex().replace(/^d90102/, '');
const literal = h => {
    const tx = CSL.Transaction.from_hex(h);
    const fixed = CSL.FixedTransaction.from_hex(h);
    return { transaction: h, bodyHash: fixed.transaction_hash().to_hex(), proposals: proposalsOfBody(tx.body()) };
};
const proposals = {
    voting_proposals_ser_round_trip: setCase(taggedSet),
    voting_proposal_round_trip_test: { hex: sourceProposals()[0].to_hex(), fields: proposalFields(sourceProposals()[0]) },
    voting_proposals_set_always_should_be_with_tag: { untagged, untaggedReencoded: CSL.VotingProposals.from_hex(untagged).to_hex() },
    voting_proposals_deduplication_test: { adds: dedupAdds, ...setCase(dedup) },
    tx_with_voting_proposal_deser_test: literal('84a40081825820017b91576a79a3602a02a65b600665ab71037ad14aa162538a26e64b3f5069fc000181a2005839002d745f050a8f7e263f4d0749a82284ed9cc065018c1f4f6a7c1b764882293a49e3ef29a4f9c32e4c18f202f5324182db7790f48dccf7a6dd011b0000000253d1efbc021a0002b3b11481841a000f4240581de082293a49e3ef29a4f9c32e4c18f202f5324182db7790f48dccf7a6dd8305f68282781968747470733a2f2f73686f727475726c2e61742f6173494a365820ee90ece16c47bf812b88edb89a01539e6683d6549a80b15383a4fb218ab9412df682781968747470733a2f2f73686f727475726c2e61742f784d53313558206f890de0c6e418e6526e2b1aa821850cb87aee94a6d77dc2a2e440116abc8e09a0f5f6'),
    tx_with_info_proposal_deser_test: literal('84a40081825820f83bdffcbc203eec54dc71208aa7974c538414898673cd7af900149e8c8e392b0001818258390030a33756d8cbf4d18ce8c9995feca1ea1fc70093943c17bd96d65fed0aed6caa1cfe93f03f6ef1d9701df8024494d0b3b8a53a1ee37c5ab21b0000000253cd778c021a0002a75114818400581de00aed6caa1cfe93f03f6ef1d9701df8024494d0b3b8a53a1ee37c5ab2810682781868747470733a2f2f73686f727475726c2e61742f7279616e582013b0234dab754774e4530a0918d8272491541a8d2f6cf8ab0a10abdaa81f2440a10081825820684cb4218cb7e943e5f728ec09ed7f9486b6c164f332312c095067e21db9592b5840a3294bdea8fd49c8e7bd965d02b37033285db1907d1fab13cce281686cae7b23ee7c8aa534f229aade6b0bacfd71a518a24aeb73d08d879aaaee14aa16abf30af5f6'),
    unadaptedSourceSet: proposalsOf(proposal(G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new(sourceTreasury)), fakeRewardAddress(1), 100)).to_hex()
};

// CSL proposal order: VotingProposalBuilder keeps a BTreeMap over VotingProposal's derived Ord
const script = CSL.PlutusScript.from_bytes_v3(Buffer.from('4e4d01000033222220051200120011', 'hex'));
const witness = () => CSL.PlutusWitness.new_without_datum(script, CSL.Redeemer.new(CSL.RedeemerTag.new_voting_proposal(), bn(0), CSL.PlutusData.new_integer(CSL.BigInt.one()), CSL.ExUnits.new(bn(1), bn(2))));
const updateWith = f => { const u = CSL.ProtocolParamUpdate.new(); f(u); return u; };
const orderItems = [
    proposal(G.new_info_action(CSL.InfoAction.new()), fakeRewardAddress(1), 5),
    proposal(G.new_info_action(CSL.InfoAction.new()), fakeRewardAddress(1), 4),
    proposal(G.new_info_action(CSL.InfoAction.new()), rewardOf(1, keyCred(1)), 4),
    proposal(G.new_info_action(CSL.InfoAction.new()), rewardOf(0, scriptCred(9)), 4),
    proposal(G.new_info_action(CSL.InfoAction.new()), fakeRewardAddress(1), 4, anchorOf('https://a.io', 1)),
    proposal(G.new_info_action(CSL.InfoAction.new()), fakeRewardAddress(1), 4, anchorOf('https://iohk.io', 0)),
    proposal(G.new_new_constitution_action(CSL.NewConstitutionAction.new(constitutionOf())), fakeRewardAddress(1), 1),
    proposal(G.new_new_constitution_action(CSL.NewConstitutionAction.new(constitutionOf(fakeScriptHash(1)))), fakeRewardAddress(1), 1),
    proposal(G.new_new_constitution_action(CSL.NewConstitutionAction.new_with_action_id(actionId(1, 0), constitutionOf())), fakeRewardAddress(1), 1),
    proposal(G.new_new_committee_action(CSL.UpdateCommitteeAction.new(sourceCommittee(), credentialsOf(keyCred(1)))), fakeRewardAddress(1), 1),
    proposal(G.new_new_committee_action(CSL.UpdateCommitteeAction.new(sourceCommittee(), credentialsOf(scriptCred(1)))), fakeRewardAddress(1), 1),
    proposal(G.new_new_committee_action(CSL.UpdateCommitteeAction.new(committeeOf([1, 3], [keyCred(1), 1]), credentialsOf())), fakeRewardAddress(1), 1),
    proposal(G.new_new_committee_action(CSL.UpdateCommitteeAction.new(committeeOf([1, 2], [keyCred(1), 1]), credentialsOf())), fakeRewardAddress(1), 1),
    proposal(G.new_no_confidence_action(CSL.NoConfidenceAction.new_with_action_id(actionId(2, 0))), fakeRewardAddress(1), 1),
    proposal(G.new_no_confidence_action(CSL.NoConfidenceAction.new_with_action_id(actionId(1, 7))), fakeRewardAddress(1), 1),
    proposal(G.new_no_confidence_action(CSL.NoConfidenceAction.new()), fakeRewardAddress(1), 1),
    proposal(G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new(withdrawalsOf([rewardOf(1, keyCred(1)), 1]))), fakeRewardAddress(1), 1),
    proposal(G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new(withdrawalsOf([rewardOf(0, keyCred(1)), 1]))), fakeRewardAddress(1), 1),
    proposal(G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new(withdrawalsOf([rewardOf(0, keyCred(1)), 1], [rewardOf(0, scriptCred(1)), 1]))), fakeRewardAddress(1), 1),
    proposal(G.new_treasury_withdrawals_action(CSL.TreasuryWithdrawalsAction.new_with_policy_hash(withdrawalsOf([rewardOf(0, keyCred(1)), 1]), fakeScriptHash(2))), fakeRewardAddress(1), 1),
    proposal(G.new_hard_fork_initiation_action(CSL.HardForkInitiationAction.new(CSL.ProtocolVersion.new(10, 0))), fakeRewardAddress(1), 1),
    proposal(G.new_hard_fork_initiation_action(CSL.HardForkInitiationAction.new(CSL.ProtocolVersion.new(9, 1))), fakeRewardAddress(1), 1),
    proposal(G.new_parameter_change_action(CSL.ParameterChangeAction.new(updateWith(u => u.set_minfee_b(bn(0))))), fakeRewardAddress(1), 1),
    proposal(G.new_parameter_change_action(CSL.ParameterChangeAction.new(updateWith(u => u.set_minfee_a(bn(7))))), fakeRewardAddress(1), 1),
    proposal(G.new_parameter_change_action(CSL.ParameterChangeAction.new(updateWith(u => u.set_minfee_a(bn(0))))), fakeRewardAddress(1), 1),
    proposal(G.new_parameter_change_action(CSL.ParameterChangeAction.new(updateWith(u => u.set_ref_script_coins_per_byte(ui(15, 1))))), fakeRewardAddress(1), 1),
    proposal(G.new_parameter_change_action(CSL.ParameterChangeAction.new(fakeFullConwayUpdate())), fakeRewardAddress(1), 1),
    proposal(G.new_parameter_change_action(CSL.ParameterChangeAction.new_with_policy_hash(updateWith(u => u.set_minfee_a(bn(0))), fakeScriptHash(2))), fakeRewardAddress(1), 1)
];
const builder = CSL.VotingProposalBuilder.new();
const insertion = [...orderItems.keys()].map(i => (i * 11) % orderItems.length);
for (const i of insertion) {
    const p = orderItems[i];
    const action = p.governance_action();
    const hasPolicy = (action.as_parameter_change_action()?.policy_hash() ?? action.as_treasury_withdrawals_action()?.policy_hash()) !== undefined;
    if (hasPolicy) builder.add_with_plutus_witness(p, witness()); else builder.add(p);
}
builder.add(orderItems[0]);
const built = builder.build();
const ordering = { insertion: insertion.map(i => orderItems[i].to_hex()), built: listOf(built, x => x.to_hex()), builtSet: built.to_hex() };
if (new Set(ordering.insertion).size !== orderItems.length || ordering.built.length !== orderItems.length) throw new Error('ordering inputs');

// Key 20 set forms and wire variants
const p1 = sourceProposals()[1].to_hex(), p2 = sourceProposals()[2].to_hex();
const base = value => 'a4008001800200' + '14' + value;
const decodeCase = (input, editedFee = 1) => {
    const r = outcome(() => CSL.TransactionBody.from_hex(input));
    if (r === 'rejected') return { input, csl: 'rejected' };
    return { input, csl: r.to_hex(), inputHash: bodyHash(input), proposals: proposalsOfBody(r), editedFee: String(editedFee), editedBody: withFee(r, editedFee).to_hex() };
};
const sets = {
    tagged: decodeCase(base('d9010282' + p1 + p2)),
    untagged: decodeCase(base('82' + p1 + p2)),
    indefiniteUntagged: decodeCase(base('9f' + p1 + p2 + 'ff')),
    indefiniteTagged: decodeCase(base('d901029f' + p1 + p2 + 'ff')),
    emptyTagged: decodeCase(base('d9010280')),
    emptyUntagged: decodeCase(base('80')),
    duplicateTagged: decodeCase(base('d9010283' + p1 + p2 + p1)),
    duplicateUntagged: decodeCase(base('83' + p1 + p1 + p2)),
    tag259: decodeCase(base('d9010382' + p1 + p2))
};
const deposit = '1864', returnAccount = '581d' + hex(fakeRewardAddress(1).to_address().to_bytes()), anchorHex = fakeAnchor().to_hex();
const wrap = action => '84' + deposit + returnAccount + action + anchorHex;
const proposalCase = input => { const r = outcome(() => CSL.VotingProposal.from_hex(input)); return r === 'rejected' ? { input, csl: 'rejected' } : { input, csl: r.to_hex(), fields: proposalFields(r) }; };
const txid = '5820' + '01'.repeat(32), h28 = x => '581c' + fakeScriptHash(x).to_hex(), k1 = '8200' + '581c' + fakeKeyHash(1).to_hex(), s2 = '8201' + h28(2);
const acct = h => '581d' + h + fakeKeyHash(1).to_hex();
const infoWith = urlCbor => '84' + deposit + returnAccount + '8106' + '82' + urlCbor + '5820' + fakeBytes32(1).toString('hex');
const actionVariants = {
    parameterChangeWithoutPolicySlot: proposalCase(wrap('8300f6a10000')),
    treasuryWithoutPolicySlot: proposalCase(wrap('8202a0')),
    treasuryEmpty: proposalCase(wrap('8302a0f6')),
    indefiniteNoConfidence: proposalCase(wrap('9f03f6ff')),
    unknownAction: proposalCase(wrap('8107')),
    infoExtraItem: proposalCase(wrap('8206f6')),
    noConfidenceMissingId: proposalCase(wrap('8103')),
    hardForkMajor12: proposalCase(wrap('8301f6820c00')),
    hardForkMajor13: proposalCase(wrap('8301f6820d00')),
    hardForkMinorAboveUInt32: proposalCase(wrap('8301f682091b0000000100000000')),
    actionIdIndexMax: proposalCase(wrap('820382' + txid + '19ffff')),
    actionIdIndexAboveUInt16: proposalCase(wrap('820382' + txid + '1a00010000')),
    actionIdShortTx: proposalCase(wrap('820382' + '581f' + '01'.repeat(31) + '00')),
    treasuryDuplicate: proposalCase(wrap('8302a2' + acct('e0') + '01' + acct('e0') + '02' + 'f6')),
    treasuryReservedNetwork: proposalCase(wrap('8302a1' + acct('e2') + '01' + 'f6')),
    treasuryEnterpriseKey: proposalCase(wrap('8302a1' + acct('60') + '01' + 'f6')),
    treasuryWireOrder: proposalCase(wrap('8302a2' + acct('e1') + '01' + acct('e0') + '02' + 'f6')),
    treasuryShortPolicy: proposalCase(wrap('8302a0' + '581b' + '01'.repeat(27))),
    committeeWireOrder: proposalCase(wrap('8504f6d9010280a2' + k1 + '01' + s2 + '02' + 'd81e820102')),
    committeeDuplicateMember: proposalCase(wrap('8504f6d9010280a2' + k1 + '01' + k1 + '02' + 'd81e820102')),
    committeeEpochAboveUInt32: proposalCase(wrap('8504f6d9010280a1' + k1 + '1b0000000100000000' + 'd81e820102')),
    removeDuplicate: proposalCase(wrap('8504f6d9010283' + k1 + s2 + k1 + 'a0' + 'd81e820102')),
    removeUntagged: proposalCase(wrap('8504f682' + s2 + k1 + 'a0' + 'd81e820102')),
    removeTag259: proposalCase(wrap('8504f6d9010381' + k1 + 'a0' + 'd81e820102')),
    removeCredentialKind2: proposalCase(wrap('8504f6d9010281' + '8202' + '581c' + fakeKeyHash(1).to_hex() + 'a0' + 'd81e820102')),
    quorumAboveOne: proposalCase(wrap('8504f6d9010280a0' + 'd81e820302')),
    quorumZeroDenominator: proposalCase(wrap('8504f6d9010280a0' + 'd81e820000')),
    quorumUntagged: proposalCase(wrap('8504f6d9010280a0' + '820102')),
    quorumTag31: proposalCase(wrap('8504f6d9010280a0' + 'd81f820102')),
    constitutionOneItem: proposalCase(wrap('8305f681' + anchorHex)),
    anchorUrl128: proposalCase('84' + deposit + returnAccount + '8106' + '82' + '7880' + '61'.repeat(128) + '5820' + fakeBytes32(1).toString('hex')),
    anchorUrl129: proposalCase('84' + deposit + returnAccount + '8106' + '82' + '7881' + '61'.repeat(129) + '5820' + fakeBytes32(1).toString('hex')),
    anchorMalformedUtf8: proposalCase(infoWith('6261ff')),
    anchorChunkedMalformedUtf8: proposalCase(infoWith('7f6161' + '61ff' + 'ff')),
    anchorChunkedValid: proposalCase(infoWith('7f' + '6668747470733a' + '662f2f612e696f' + 'ff')),
    anchorReplacementCharacter: proposalCase(infoWith('6461efbfbd')),
    anchorLoneSurrogate: proposalCase(infoWith('63eda080')),
    constitutionUrl128: proposalCase(wrap('8305f682' + '82' + '7880' + '61'.repeat(128) + '5820' + fakeBytes32(1).toString('hex') + 'f6')),
    constitutionUrl129: proposalCase(wrap('8305f682' + '82' + '7881' + '61'.repeat(129) + '5820' + fakeBytes32(1).toString('hex') + 'f6')),
    constitutionMalformedUtf8: proposalCase(wrap('8305f682' + '82' + '6261ff' + '5820' + fakeBytes32(1).toString('hex') + 'f6')),
    anchorShortHash: proposalCase('84' + deposit + returnAccount + '8106' + '82' + '60' + '581f' + '01'.repeat(31)),
    rewardAccountReservedNetwork: proposalCase('84' + deposit + acct('e2') + '8106' + anchorHex),
    rewardAccountEnterprise: proposalCase('84' + deposit + acct('60') + '8106' + anchorHex),
    depositMax: proposalCase('84' + '1bffffffffffffffff' + returnAccount + '8106' + anchorHex),
    depositNegative: proposalCase('84' + '20' + returnAccount + '8106' + anchorHex),
    proposalThreeItems: proposalCase('83' + deposit + returnAccount + '8106')
};

// Tickets 12-15: parameter-change updates
const pairs = r => [r.numerator().to_str(), r.denominator().to_str()];
const exUnitsText = e => [e.mem().to_str(), e.steps().to_str()];
const thresholdsOf = (t, names) => names.map(n => pairs(t[n]()));
const poolNames = ['motion_no_confidence', 'committee_normal', 'committee_no_confidence', 'hard_fork_initiation', 'security_relevant_threshold'];
const drepNames = ['motion_no_confidence', 'committee_normal', 'committee_no_confidence', 'update_constitution', 'hard_fork_initiation',
    'pp_network_group', 'pp_economic_group', 'pp_technical_group', 'pp_governance_group', 'treasury_withdrawal'];
const costModelsText = c => Object.fromEntries(listOf(c.keys(), l => [String(l.kind()), listOf(c.get(l), x => x.to_str())]));
const num = v => v === undefined ? null : String(v);
const big = v => v === undefined ? null : v.to_str();
const rat = v => v === undefined ? null : pairs(v);
const ppuFields = u => ({
    MinFeeA: big(u.minfee_a()), MinFeeB: big(u.minfee_b()), MaxBlockBodySize: num(u.max_block_body_size()), MaxTxSize: num(u.max_tx_size()),
    MaxBlockHeaderSize: num(u.max_block_header_size()), KeyDeposit: big(u.key_deposit()), PoolDeposit: big(u.pool_deposit()), MaxEpoch: num(u.max_epoch()),
    NOpt: num(u.n_opt()), PoolPledgeInfluence: rat(u.pool_pledge_influence()), ExpansionRate: rat(u.expansion_rate()), TreasuryGrowthRate: rat(u.treasury_growth_rate()),
    MinPoolCost: big(u.min_pool_cost()), AdaPerUtxoByte: big(u.ada_per_utxo_byte()), CostModels: opt(u.cost_models(), costModelsText),
    ExecutionCosts: opt(u.execution_costs(), e => [pairs(e.mem_price()), pairs(e.step_price())]),
    MaxTxExUnits: opt(u.max_tx_ex_units(), exUnitsText), MaxBlockExUnits: opt(u.max_block_ex_units(), exUnitsText), MaxValueSize: num(u.max_value_size()),
    CollateralPercentage: num(u.collateral_percentage()), MaxCollateralInputs: num(u.max_collateral_inputs()),
    PoolVotingThresholds: opt(u.pool_voting_thresholds(), t => thresholdsOf(t, poolNames)), DRepVotingThresholds: opt(u.drep_voting_thresholds(), t => thresholdsOf(t, drepNames)),
    MinCommitteeSize: num(u.min_committee_size()), CommitteeTermLimit: num(u.committee_term_limit()), GovernanceActionValidityPeriod: num(u.governance_action_validity_period()),
    GovernanceActionDeposit: big(u.governance_action_deposit()), DRepDeposit: big(u.drep_deposit()), DRepInactivityPeriod: num(u.drep_inactivity_period()),
    RefScriptCoinsPerByte: rat(u.ref_script_coins_per_byte())
});
const updateCase = u => ({ hex: u.to_hex(), fields: ppuFields(u) });
const paramChange = (u, id, policy) => G.new_parameter_change_action(id && policy ? CSL.ParameterChangeAction.new_with_policy_hash_and_action_id(id, u, policy)
    : id ? CSL.ParameterChangeAction.new_with_action_id(id, u)
    : policy ? CSL.ParameterChangeAction.new_with_policy_hash(u, policy) : CSL.ParameterChangeAction.new(u));

// SRC protocol_param_update_ser_round_trip with keys 12-14 removed for Conway
const serRoundTripValues = {
    minFeeA: 1444, minFeeB: 2444, maxBlockBodySize: 3444, maxTxSize: 4444, maxBlockHeaderSize: 5444, keyDeposit: 6444, poolDeposit: 7444,
    maxEpoch: 8444, nOpt: 9444, poolPledgeInfluence: [10444, 11444], expansionRate: [12444, 13444], treasuryGrowthRate: [14444, 15444],
    minPoolCost: 18444, adaPerUtxoByte: 19444, maxValueSize: 20444, collateralPercentage: 21444, maxCollateralInputs: 22444,
    minCommitteeSize: 23444, committeeTermLimit: 24444, governanceActionValidityPeriod: 25444, governanceActionDeposit: 26444,
    drepDeposit: 27444, drepInactivityPeriod: 28444, refScriptCoinsPerByte: [29444, 30444]
};
const serRoundTrip = conwayUpdate(serRoundTripValues);

const sparse = updateWith(u => u.set_minfee_a(bn(0)));
const thresholdUpdate = updateWith(u => {
    u.set_pool_voting_thresholds(poolThresholds([1, 11], [2, 12], [3, 13], [4, 14], [5, 15]));
    u.set_drep_voting_thresholds(drepThresholds([1, 21], [2, 22], [3, 23], [4, 24], [5, 25], [6, 26], [7, 27], [8, 28], [9, 29], [10, 30]));
});
const executionUpdate = updateWith(u => {
    u.set_ada_per_utxo_byte(bn(4310));
    u.set_execution_costs(CSL.ExUnitPrices.new(ui(577, 10000), ui(721, 10000000)));
    u.set_max_tx_ex_units(CSL.ExUnits.new(bn(14000000), bn('10000000000'))); u.set_max_block_ex_units(CSL.ExUnits.new(bn(62000000), bn('20000000000')));
    u.set_max_value_size(5000); u.set_collateral_percentage(150); u.set_max_collateral_inputs(3);
    u.set_min_committee_size(7); u.set_committee_term_limit(146); u.set_governance_action_validity_period(6);
    u.set_governance_action_deposit(bn('100000000000')); u.set_drep_deposit(bn(500000000)); u.set_drep_inactivity_period(20);
    u.set_ref_script_coins_per_byte(ui(15, 1));
});
const allThirty = conwayUpdate({ ...serRoundTripValues, minFeeA: 0, keyDeposit: 0, refScriptCoinsPerByte: [0, 1] });
const zeroes = updateWith(u => {
    for (const f of ['minfee_a', 'minfee_b', 'key_deposit', 'pool_deposit', 'min_pool_cost', 'ada_per_utxo_byte', 'governance_action_deposit', 'drep_deposit']) u['set_' + f](bn(0));
    for (const f of ['max_block_body_size', 'max_tx_size', 'max_block_header_size', 'max_epoch', 'n_opt', 'max_value_size', 'collateral_percentage',
        'max_collateral_inputs', 'min_committee_size', 'committee_term_limit', 'governance_action_validity_period', 'drep_inactivity_period']) u['set_' + f](0);
    for (const f of ['pool_pledge_influence', 'expansion_rate', 'treasury_growth_rate', 'ref_script_coins_per_byte']) u['set_' + f](ui(0, 1));
    u.set_cost_models(CSL.Costmdls.new());
    u.set_execution_costs(CSL.ExUnitPrices.new(ui(0, 1), ui(0, 1)));
    u.set_max_tx_ex_units(CSL.ExUnits.new(bn(0), bn(0))); u.set_max_block_ex_units(CSL.ExUnits.new(bn(0), bn(0)));
    u.set_pool_voting_thresholds(poolThresholds(...Array(5).fill([0, 1]))); u.set_drep_voting_thresholds(drepThresholds(...Array(10).fill([0, 1])));
});
const proposalBody = (u, fee, anchor) => bodyWith(fee, proposalsOf(proposal(paramChange(u, actionId(7, 3), fakeScriptHash(4)), fakeRewardAddress(1), '100000000000', anchor)));
const editedAnchor = anchorOf('https://example.com/constitution-b.json', 2);
const parameters = {
    sparseMinFeeZero: { update: updateCase(sparse), ...bodyCase(bodyWith(170000, proposalsOf(proposal(paramChange(sparse), fakeRewardAddress(1), '100000000000'))), 170001) },
    protocol_param_update_ser_round_trip: updateCase(serRoundTrip),
    fake_full_protocol_param_update: updateCase(fakeFullConwayUpdate()),
    pool_voting_thresholds_ser_round_trip: fakePoolThresholds().to_hex(),
    drep_voting_thresholds_ser_round_trip: fakeDRepThresholds().to_hex(),
    thresholdOrder: { update: updateCase(thresholdUpdate), ...bodyCase(bodyWith(170000, proposalsOf(proposal(paramChange(thresholdUpdate), fakeRewardAddress(1), '100000000000'))), 170001) },
    executionGovernance: { update: updateCase(executionUpdate), ...bodyCase(bodyWith(170000, proposalsOf(proposal(paramChange(executionUpdate), fakeRewardAddress(1), '100000000000'))), 170001) },
    zeroes: { update: updateCase(zeroes), ...bodyCase(bodyWith(170000, proposalsOf(proposal(paramChange(zeroes), fakeRewardAddress(1), '100000000000'))), 170001) },
    allThirty: { update: updateCase(allThirty), original: bodyCase(proposalBody(allThirty, 170000), 170000), edited: bodyCase(proposalBody(allThirty, 170000, editedAnchor), 170000),
        editedAnchor: anchorFields(editedAnchor) }
};
const ppuVariant = input => { const r = outcome(() => CSL.ProtocolParamUpdate.from_hex(input)); return r === 'rejected' ? { input, csl: 'rejected' } : { input, csl: r.to_hex(), fields: ppuFields(r) }; };
const tagged = (n, d) => 'd81e82' + n + d;
const updateVariants = {
    key12Decentralization: ppuVariant('a10c' + tagged('01', '02')),
    key13ExtraEntropy: ppuVariant('a10d8100'),
    key14ProtocolVersion: ppuVariant('a10e820102'),
    key15MinUtxo: ppuVariant('a10f01'),
    key34Unknown: ppuVariant('a1182201'),
    duplicateKey: ppuVariant('a200010002'),
    empty: ppuVariant('a0'),
    indefiniteMap: ppuVariant('bf0001ff'),
    coinMax: ppuVariant('a1001bffffffffffffffff'),
    coinNegative: ppuVariant('a10020'),
    headerSizeU16Max: ppuVariant('a10419ffff'),
    headerSizeAboveU16: ppuVariant('a1041a00010000'),
    txSizeU32Max: ppuVariant('a1031affffffff'),
    txSizeAboveU32: ppuVariant('a1031b0000000100000000'),
    nOptAboveU16: ppuVariant('a1081a00010000'),
    epochAboveU32: ppuVariant('a1071b0000000100000000'),
    pledgeAboveOne: ppuVariant('a109' + tagged('03', '02')),
    pledgeZeroDenominator: ppuVariant('a109' + tagged('01', '00')),
    expansionAboveOne: ppuVariant('a10a' + tagged('03', '02')),
    expansionZeroDenominator: ppuVariant('a10a' + tagged('00', '00')),
    expansionUntagged: ppuVariant('a10a820102'),
    expansionTag31: ppuVariant('a10ad81f820102'),
    expansionThreeItems: ppuVariant('a10ad81e83010203'),
    expansionUnreduced: ppuVariant('a10a' + tagged('02', '04')),
    pricesOneItem: ppuVariant('a11381' + tagged('01', '02')),
    exUnitsAboveInt64: ppuVariant('a114821b800000000000000001'),
    exUnitsInt64Max: ppuVariant('a114821b7fffffffffffffff01'),
    exUnitsOneItem: ppuVariant('a1148101'),
    poolThresholdsFour: ppuVariant('a1181984' + tagged('01', '02').repeat(4)),
    poolThresholdsSix: ppuVariant('a1181986' + tagged('01', '02').repeat(6)),
    poolThresholdAboveOne: ppuVariant('a1181985' + tagged('03', '02') + tagged('01', '02').repeat(4)),
    drepThresholdsNine: ppuVariant('a1181a89' + tagged('01', '02').repeat(9)),
    drepThresholdsEleven: ppuVariant('a1181a8b' + tagged('01', '02').repeat(11)),
    collateralAboveU16: ppuVariant('a1171a00010000'),
    committeeSizeAboveU16: ppuVariant('a1181b1a00010000'),
    refScriptAboveOne: ppuVariant('a11821' + tagged('0f', '01')),
    adaPerUtxoByte: ppuVariant('a1111910d6')
};
const conwayProposal = ppu => proposalCase(wrap('8400f6' + ppu + 'f6'));
const proposalUpdateVariants = Object.fromEntries(Object.entries({
    key12: 'a10c' + tagged('01', '02'), key13: 'a10d8100', key14: 'a10e820102', key15: 'a10f01', key34: 'a1182201', duplicate: 'a200010002',
    poolThresholdsFour: 'a1181984' + tagged('01', '02').repeat(4), drepThresholdsEleven: 'a1181a8b' + tagged('01', '02').repeat(11),
    pricesOneItem: 'a11381' + tagged('01', '02'), exUnitsOneItem: 'a1148101', sparseZero: 'a10000'
}).map(([k, v]) => [k, conwayProposal(v)]));

// Ticket 14: cost models (#176 COST-* rows). Values come from a fixed LCG standing in for QuickCheck's generated Int values.
let seed = 0x5eedn;
const nextInt64 = () => { seed = (seed * 6364136223846793005n + 1442695040888963407n) & 0xffffffffffffffffn; return BigInt.asIntN(64, seed); };
const valuesOf = n => Array.from({ length: n }, nextInt64);
const cborUInt = (major, n) => {
    n = BigInt(n);
    const m = major << 5;
    if (n < 24n) return Buffer.from([m | Number(n)]);
    if (n < 0x100n) return Buffer.from([m | 24, Number(n)]);
    if (n < 0x10000n) { const b = Buffer.alloc(3); b[0] = m | 25; b.writeUInt16BE(Number(n), 1); return b; }
    if (n < 0x100000000n) { const b = Buffer.alloc(5); b[0] = m | 26; b.writeUInt32BE(Number(n), 1); return b; }
    const b = Buffer.alloc(9); b[0] = m | 27; b.writeBigUInt64BE(n, 1); return b;
};
const cborInt = n => n < 0n ? cborUInt(1, -1n - n) : cborUInt(0, n);
const costModelsHex = entries => Buffer.concat([cborUInt(5, entries.length), ...entries.flatMap(([id, vs]) => [cborUInt(0, id), cborUInt(4, vs.length), ...vs.map(cborInt)])]).toString('hex');
const initCount = { 0: 166, 1: 175, 2: 251, 3: 251 };
const costCase = (row, entries) => {
    const h = costModelsHex(entries);
    const csl = outcome(() => CSL.Costmdls.from_hex(h));
    return { row, hex: h, update: 'a112' + h, models: Object.fromEntries(entries.map(([id, vs]) => [id, vs.map(String)])),
        csl: csl === 'rejected' ? 'rejected' : csl.to_hex() };
};
// TxBuilderConstants is not exported to JS: read plutus_vasil_cost_models' arrays from the pinned Rust source
const vasilCostModels = () => {
    const src = fs.readFileSync(path.join(__dirname, 'ReferenceSources', 'csl-tx_builder_constants.rs'), 'utf8');
    const start = src.indexOf('fn plutus_vasil_cost_models');
    const body = src.slice(start, src.indexOf(' fn ', start + 1));
    const c = CSL.Costmdls.new();
    const re = /Language::new_plutus_(v\d)\(\),\s*&CostModel::(?:try_)?from\(vec!\[([^\]]*)\]/g;
    let m, n = 0;
    while ((m = re.exec(body))) { c.insert(CSL.Language['new_plutus_' + m[1]](), costModel(m[2].split(',').map(x => x.trim()).filter(Boolean))); n++; }
    if (n !== 2) throw new Error('Expected the V1 and V2 vasil cost models');
    return c;
};
const costModels = {
    valid: [0, 1, 2, 3].map(l => costCase('COST-VALID', [[l, valuesOf(initCount[l])]])),
    short: [0, 1, 2, 3].flatMap(l => [0, 1, initCount[l] - 1].map(n => costCase('COST-SHORT', [[l, valuesOf(n)]]))),
    unknown: [[4, 0], [4, 1], [128, 5], [255, 12]].map(([id, n]) => costCase('COST-UNKNOWN', [[id, valuesOf(n)]])),
    update: {
        row: 'COST-UPDATE',
        original: costCase('COST-UPDATE', [[0, valuesOf(166)], [1, valuesOf(175)], [200, valuesOf(3)], [201, valuesOf(2)]]),
        update: costCase('COST-UPDATE', [[1, valuesOf(4)], [2, valuesOf(251)], [201, valuesOf(1)], [255, valuesOf(2)]])
    },
    i64: costCase('COST-I64', [[255, [-9223372036854775808n, -1n, 0n, 9223372036854775807n]]]),
    extended: costCase('COST-EXTENDED', [[255, Array.from({ length: 300 }, (_, i) => BigInt(i))]]),
    edit: costCase('COST-EDIT', [[255, [-1n, 0n, 9223372036854775807n]]]),
    test_cost_model: (() => { const c = fakeCostModels(); return { hex: c.to_hex(), models: costModelsText(c) }; })(),
    test_cost_model_roundtrip: (() => { const c = vasilCostModels(); return { hex: c.to_hex(), models: costModelsText(c), reencoded: CSL.Costmdls.from_hex(c.to_hex()).to_hex() }; })(),
    test_language_roundtrip: [0, 1, 2, 3].map(x => ({ id: x, csl: outcome(() => CSL.Language.from_bytes(Buffer.from([x])).kind()) }))
};
costModels.update.expected = Object.fromEntries(Object.entries({ ...costModels.update.original.models, ...costModels.update.update.models }).sort((a, b) => a[0] - b[0]));
for (const c of [costModels.i64, costModels.extended, costModels.edit]) if (c.csl !== 'rejected') throw new Error('CSL now accepts ' + c.row);

// Ticket 15 stable coverage bindings (PPU-C-*), one per Conway key; chain evidence is tracked separately
const conwayKeys = [[0, 'MinFeeA'], [1, 'MinFeeB'], [2, 'MaxBlockBodySize'], [3, 'MaxTxSize'], [4, 'MaxBlockHeaderSize'], [5, 'KeyDeposit'], [6, 'PoolDeposit'],
    [7, 'MaxEpoch'], [8, 'NOpt'], [9, 'PoolPledgeInfluence'], [10, 'ExpansionRate'], [11, 'TreasuryGrowthRate'], [16, 'MinPoolCost'], [17, 'AdaPerUtxoByte'],
    [18, 'CostModels'], [19, 'ExecutionCosts'], [20, 'MaxTxExUnits'], [21, 'MaxBlockExUnits'], [22, 'MaxValueSize'], [23, 'CollateralPercentage'],
    [24, 'MaxCollateralInputs'], [25, 'PoolVotingThresholds'], [26, 'DRepVotingThresholds'], [27, 'MinCommitteeSize'], [28, 'CommitteeTermLimit'],
    [29, 'GovernanceActionValidityPeriod'], [30, 'GovernanceActionDeposit'], [31, 'DRepDeposit'], [32, 'DRepInactivityPeriod'], [33, 'RefScriptCoinsPerByte']];
const coverage = conwayKeys.map(([key, property]) => ({
    id: 'PPU-C-' + String(key).padStart(2, '0'), key, property,
    sparseAbsent: { fixture: key === 0 ? 'parameters.thresholdOrder' : 'parameters.sparseMinFeeZero', test: key === 0 ? 'ThresholdOrderAndRationalBounds' : 'SparseMinFeeZeroIsNotAbsent' },
    explicitZero: { fixture: 'parameters.zeroes', test: 'ExplicitZeroForEveryConwayField' },
    nonzero: { fixture: 'parameters.protocol_param_update_ser_round_trip', test: 'ProtocolParamUpdateSerRoundTripConwayPort' },
    bodyEdit: { fixture: 'parameters.allThirty', test: 'AllThirtyFieldsRetainValuesAfterAnchorEdit' },
    chainEvidence: 'none'
}));
for (const c of coverage) {
    if (parameters.zeroes.update.fields[c.property] === null) throw new Error('No explicit zero for ' + c.id);
    if (parameters.protocol_param_update_ser_round_trip.fields[c.property] === null) throw new Error('No nonzero value for ' + c.id);
    if (parameters.sparseMinFeeZero.update.fields[c.property] !== null && c.key !== 0) throw new Error('Not absent: ' + c.id);
}

const files = dir => fs.existsSync(path.join(__dirname, dir)) ? fs.readdirSync(path.join(__dirname, dir)).map(x => path.join(dir, x).replace(/\\/g, '/')) : [];
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, runDate: new Date().toISOString(),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    ledgerCommit: 'eac9a8b9b21c07f33a5191bd4294648b2303fc40',
    wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    scope: 'Distributed CSL17 controls for body key 20, the seven governance actions and the Conway parameter update. No upstream Rust suite, ledger execution, chain acquisition or signing.',
    fakeBaseAddresses: Object.fromEntries([2].map(i => [i, fakeBaseAddress(i).to_hex()])),
    fakeRewardAddresses: Object.fromEntries([1, 2, 3].map(i => [i, hex(fakeRewardAddress(i).to_address().to_bytes())])),
    bodies, actions, unadaptedTreasury, proposals, ordering, sets, actionVariants,
    parameters, updateVariants, proposalUpdateVariants, costModels, coverage,
    artifacts: Object.fromEntries([...files('ReferenceSources'), ...files('Notices')].map(x => [x, sha(fs.readFileSync(path.join(__dirname, x)))])),
    generatorSha256: sha(fs.readFileSync(__filename))
}, null, 2) + '\n');
console.log('Executed CSL17 governance proposal and parameter-update controls.');
