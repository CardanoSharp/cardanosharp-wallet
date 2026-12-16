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
const rejects = (label, fn) => { if (outcome(fn) !== 'rejected') throw new Error('Expected CSL rejection: ' + label); };

// fakes.rs helpers translated through CSL's public API
const root = CSL.Bip32PrivateKey.from_bip39_entropy(Buffer.from('0ccb74f36b7da1649a8144675522d4d8097c6412', 'hex'), Buffer.alloc(0));
const account = root.derive(0x80000000 + 1852).derive(0x80000000 + 1815).derive(0x80000000);
const stake = CSL.Credential.from_keyhash(account.derive(2).derive(0).to_public().to_raw_key().hash());
const fakeBaseAddress = i => CSL.BaseAddress.new(0, CSL.Credential.from_keyhash(account.derive(0).derive(i).to_public().to_raw_key().hash()), stake).to_address();
const fakeBytes32 = x => Buffer.from([x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4]);
const fakeKeyHash = x => CSL.Ed25519KeyHash.from_bytes(fakeBytes32(x).subarray(0, 28));
const fakePolicyId = x => CSL.ScriptHash.from_bytes(Buffer.alloc(28, x));
const fakeAssetName = x => CSL.AssetName.new(Buffer.alloc(32, x));
const fakeTxInput = (x, i = 0) => CSL.TransactionInput.new(CSL.TransactionHash.from_bytes(Buffer.alloc(32, x)), i);
const fakeTxOutput = x => CSL.TransactionOutput.new(fakeBaseAddress(x), CSL.Value.new(bn(1000000)));
const fakeVkeyNumbered = x => CSL.Vkey.new(CSL.PublicKey.from_bytes(Buffer.alloc(32, x)));
const fakeSignature = x => CSL.Ed25519Signature.from_bytes(Buffer.alloc(64, x));
const fakeVkeyWitness = x => CSL.Vkeywitness.new(fakeVkeyNumbered(x), fakeSignature(x));
const fakeBootstrapWitness = (x, attributes = Buffer.alloc(32, x)) => CSL.BootstrapWitness.new(fakeVkeyNumbered(x), fakeSignature(x), Buffer.alloc(32, x), attributes);
const rewardAddress = (network, x) => CSL.RewardAddress.new(network, CSL.Credential.from_keyhash(fakeKeyHash(x)));
const inputsOf = (...xs) => { const s = CSL.TransactionInputs.new(); for (const x of xs) s.add(x); return s; };
const outputsOf = (...xs) => { const s = CSL.TransactionOutputs.new(); for (const x of xs) s.add(x); return s; };
const keyHashesOf = (...xs) => { const s = CSL.Ed25519KeyHashes.new(); for (const x of xs) s.add(x); return s; };
const mintOf = (...entries) => {
    const mint = CSL.Mint.new();
    for (const [policy, assets] of entries) {
        const ma = CSL.MintAssets.new();
        for (const [name, amount] of assets) ma.insert(CSL.AssetName.new(name), CSL.Int.from_str(String(amount)));
        mint.insert(policy, ma);
    }
    return mint;
};

const optionalFields = ['ttl_bignum', 'certs', 'withdrawals', 'update', 'auxiliary_data_hash', 'validity_start_interval_bignum', 'mint',
    'script_data_hash', 'collateral', 'required_signers', 'network_id', 'collateral_return', 'total_collateral', 'reference_inputs',
    'voting_procedures', 'voting_proposals', 'current_treasury_value', 'donation'];
const setterFor = f => f === 'ttl_bignum' ? 'set_ttl' : 'set_' + f;
function withFee(body, fee) {
    const copy = CSL.TransactionBody.new_tx_body(body.inputs(), body.outputs(), bn(fee));
    for (const f of optionalFields) { const v = body[f](); if (v !== undefined) copy[setterFor(f)](v); }
    return copy;
}
function decodedFields(body) {
    const list = (s, f) => { if (!s) return null; const r = []; for (let i = 0; i < s.len(); i++) r.push(f(s.get(i))); return r; };
    const withdrawals = body.withdrawals();
    const mint = body.mint();
    let mintEntries = null;
    if (mint) {
        mintEntries = [];
        const keys = mint.keys();
        for (let i = 0; i < keys.len(); i++) {
            const policy = keys.get(i);
            const assets = mint.get(policy).get(0);
            const names = assets.keys();
            mintEntries.push([policy.to_hex(), list(names, n => [hex(n.name()), assets.get(n).to_str()])]);
        }
    }
    return {
        withdrawals: withdrawals ? list(withdrawals.keys(), k => [hex(k.to_address().to_bytes()), withdrawals.get(k).to_str()]) : null,
        validityIntervalStart: body.validity_start_interval_bignum()?.to_str() ?? null,
        mint: mintEntries,
        collateral: list(body.collateral(), x => x.to_hex()),
        requiredSigners: list(body.required_signers(), x => x.to_hex()),
        networkId: body.network_id() ? body.network_id().kind() : null,
        collateralReturn: body.collateral_return()?.to_hex() ?? null,
        totalCollateral: body.total_collateral()?.to_str() ?? null,
        referenceInputs: list(body.reference_inputs(), x => x.to_hex()),
        currentTreasuryValue: body.current_treasury_value()?.to_str() ?? null,
        donation: body.donation()?.to_str() ?? null
    };
}
const bodyCase = (body, editedFee) => {
    const edited = withFee(body, editedFee);
    if (CSL.TransactionBody.from_bytes(body.to_bytes()).to_hex() !== body.to_hex()) throw new Error('Body round trip');
    return { body: body.to_hex(), bodyHash: bodyHash(body.to_hex()), fields: decodedFields(body), editedFee: String(editedFee), editedBody: edited.to_hex(), editedBodyHash: bodyHash(edited.to_hex()) };
};
const decodeCase = (input, editedFee = 1) => {
    const r = outcome(() => CSL.TransactionBody.from_hex(input));
    if (r === 'rejected') return { input, csl: 'rejected' };
    return { input, csl: r.to_hex(), fields: decodedFields(r), inputHash: bodyHash(input), editedFee: String(editedFee), editedBody: withFee(r, editedFee).to_hex() };
};

// First failing test of 03: a withdrawal above UInt32 through a fee edit
const largeWithdrawal = CSL.Withdrawals.new();
largeWithdrawal.insert(rewardAddress(0, 9), bn('4294967301'));
const withdrawalBody = CSL.TransactionBody.new_tx_body(CSL.TransactionInputs.new(), CSL.TransactionOutputs.new(), bn(170000));
withdrawalBody.set_withdrawals(largeWithdrawal);

// SRC-BODY transaction_round_trip_test at the fields v6 now owns
const fullBody = CSL.TransactionBody.new_tx_body(inputsOf(fakeTxInput(1)), outputsOf(CSL.TransactionOutput.new(fakeBaseAddress(2), CSL.Value.new(bn(1000001)))), bn(1000002));
const fullWithdrawals = CSL.Withdrawals.new();
fullWithdrawals.insert(rewardAddress(CSL.NetworkInfo.testnet_preprod().network_id(), 9), bn(1000010));
fullBody.set_ttl(bn(1000003));
fullBody.set_withdrawals(fullWithdrawals);
fullBody.set_update(CSL.Update.new(CSL.ProposedProtocolParameterUpdates.new(), 1));
fullBody.set_validity_start_interval_bignum(bn(1000004));
fullBody.set_mint(mintOf([fakePolicyId(3), [[Buffer.alloc(32, 4), 1000003]]]));
fullBody.set_reference_inputs(inputsOf(fakeTxInput(7)));
fullBody.set_collateral(inputsOf(fakeTxInput(6)));
fullBody.set_required_signers(keyHashesOf(fakeKeyHash(5)));
fullBody.set_network_id(CSL.NetworkId.testnet());
fullBody.set_collateral_return(CSL.TransactionOutput.new(fakeBaseAddress(4), CSL.Value.new(bn(1000005))));
fullBody.set_total_collateral(bn(1000006));
fullBody.set_donation(bn(1000007));
fullBody.set_current_treasury_value(bn(1000008));

// SRC-BODY test_tx_body_roundtrip, now complete
const roundtripBody = CSL.TransactionBody.new(inputsOf(fakeTxInput(0)), outputsOf(fakeTxOutput(1)), bn(1234567), 12345678);
roundtripBody.set_collateral_return(fakeTxOutput(2));
roundtripBody.set_total_collateral(bn(1234));

// Derived: insertion order, signed mint bounds, mainnet network, zero treasury, collateral return with payloads
const orderedWithdrawals = CSL.Withdrawals.new();
orderedWithdrawals.insert(rewardAddress(1, 10), bn('18446744073709551615'));
orderedWithdrawals.insert(rewardAddress(0, 9), bn(1));
const orderedBody = CSL.TransactionBody.new_tx_body(inputsOf(fakeTxInput(1)), CSL.TransactionOutputs.new(), bn(0));
orderedBody.set_withdrawals(orderedWithdrawals);
orderedBody.set_mint(mintOf(
    [fakePolicyId(3), [[Buffer.from('0101', 'hex'), '9223372036854775807'], [Buffer.from('02', 'hex'), '-9223372036854775808'], [Buffer.alloc(0), -1]]],
    [fakePolicyId(2), [[Buffer.alloc(32, 4), 1]]]));
orderedBody.set_validity_start_interval_bignum(bn('18446744073709551615'));
orderedBody.set_collateral(inputsOf(fakeTxInput(9, 1), fakeTxInput(8, 0)));
orderedBody.set_required_signers(keyHashesOf(fakeKeyHash(7), fakeKeyHash(6)));
orderedBody.set_reference_inputs(inputsOf(fakeTxInput(5), fakeTxInput(4, 3)));
orderedBody.set_network_id(CSL.NetworkId.mainnet());
const payloadReturn = CSL.TransactionOutput.from_hex('a300581d60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc011a00493e00028201d818439f01ff');
orderedBody.set_collateral_return(payloadReturn);
orderedBody.set_total_collateral(bn(0));
orderedBody.set_current_treasury_value(bn(0));
orderedBody.set_donation(bn(1));

const bodies = {
    withdrawalAboveUInt32: { account: hex(rewardAddress(0, 9).to_address().to_bytes()), amount: '4294967301', ...bodyCase(withdrawalBody, 170001) },
    transaction_round_trip_test: bodyCase(fullBody, 1000009),
    test_tx_body_roundtrip: bodyCase(roundtripBody, 1234568),
    ordered: bodyCase(orderedBody, 2)
};

// Wire variants around the body fields: CSL's outcome for each, v6 decides from the ledger where they differ
const base = (key, value) => 'a4008001800200' + key + value;
const in1 = '825820' + '01'.repeat(32) + '00', in2 = '825820' + '02'.repeat(32) + '00';
const kh1 = '581c' + fakeKeyHash(1).to_hex(), kh2 = '581c' + fakeKeyHash(2).to_hex();
const account9 = '581d' + hex(rewardAddress(0, 9).to_address().to_bytes()), account10 = '581d' + hex(rewardAddress(1, 10).to_address().to_bytes());
const policy3 = '581c' + '03'.repeat(28), policy2 = '581c' + '02'.repeat(28);
const sets = {};
for (const [key, a, b] of [['0d', in1, in2], ['0e', kh1, kh2], ['12', in1, in2]]) {
    sets[key] = {
        tagged: decodeCase(base(key, 'd9010282' + a + b)),
        untagged: decodeCase(base(key, '82' + a + b)),
        indefiniteUntagged: decodeCase(base(key, '9f' + a + b + 'ff')),
        indefiniteTagged: decodeCase(base(key, 'd901029f' + a + b + 'ff')),
        emptyTagged: decodeCase(base(key, 'd9010280')),
        emptyUntagged: decodeCase(base(key, '80')),
        duplicateTagged: decodeCase(base(key, 'd9010282' + a + a)),
        duplicateUntagged: decodeCase(base(key, '83' + a + b + a)),
        tag259: decodeCase(base(key, 'd9010382' + a + b))
    };
}
const variants = {
    withdrawalsInWireOrder: decodeCase(base('05', 'a2' + account10 + '01' + account9 + '02')),
    withdrawalsIndefinite: decodeCase(base('05', 'bf' + account9 + '1b0000000100000005' + 'ff')),
    withdrawalsEmpty: decodeCase(base('05', 'a0')),
    withdrawalsDuplicate: decodeCase(base('05', 'a2' + account9 + '01' + account9 + '02')),
    withdrawalsEnterpriseKey: decodeCase(base('05', 'a1581d60' + fakeKeyHash(9).to_hex() + '01')),
    withdrawalsShortKey: decodeCase(base('05', 'a1581ce0' + fakeKeyHash(9).to_hex().slice(2) + '01')),
    withdrawalsReservedNetwork: decodeCase(base('05', 'a1581de2' + fakeKeyHash(9).to_hex() + '01')),
    withdrawalsScriptReservedNetwork: decodeCase(base('05', 'a1581dff' + fakeKeyHash(9).to_hex() + '01')),
    withdrawalsNegative: decodeCase(base('05', 'a1' + account9 + '20')),
    mintWireOrder: decodeCase(base('09', 'a2' + policy3 + 'a2420101' + '01' + '4102' + '20' + policy2 + 'a1' + '40' + '3b7fffffffffffffff')),
    mintInt64Max: decodeCase(base('09', 'a1' + policy3 + 'a1' + '40' + '1b7fffffffffffffff')),
    mintIndefinite: decodeCase(base('09', 'bf' + policy3 + 'bf' + '40' + '01' + 'ff' + 'ff')),
    mintZero: decodeCase(base('09', 'a1' + policy3 + 'a1' + '40' + '00')),
    mintEmpty: decodeCase(base('09', 'a0')),
    mintEmptyAssets: decodeCase(base('09', 'a1' + policy3 + 'a0')),
    mintDuplicatePolicy: decodeCase(base('09', 'a2' + policy3 + 'a1' + '40' + '01' + policy3 + 'a1' + '41' + '01' + '02')),
    mintDuplicateAsset: decodeCase(base('09', 'a1' + policy3 + 'a2' + '40' + '01' + '40' + '02')),
    mintAboveInt64: decodeCase(base('09', 'a1' + policy3 + 'a1' + '40' + '1b8000000000000000')),
    mintBelowInt64: decodeCase(base('09', 'a1' + policy3 + 'a1' + '40' + '3b8000000000000000')),
    mintShortPolicy: decodeCase(base('09', 'a1' + '581b' + '03'.repeat(27) + 'a1' + '40' + '01')),
    mintLongAssetName: decodeCase(base('09', 'a1' + policy3 + 'a1' + '5821' + '04'.repeat(33) + '01')),
    validityStartMax: decodeCase(base('08', '1bffffffffffffffff')),
    networkIdMainnet: decodeCase(base('0f', '01')),
    networkIdTwo: decodeCase(base('0f', '02')),
    collateralReturnMap: decodeCase(base('10', 'a300581d60a1c146c212acfe02048afbf8d2e5e9c806165934d9935c696f85c3dc011a00493e00028201d818439f01ff')),
    totalCollateralZero: decodeCase(base('11', '00')),
    treasuryZero: decodeCase(base('15', '00')),
    treasuryMax: decodeCase(base('15', '1bffffffffffffffff')),
    donationOne: decodeCase(base('16', '01')),
    donationZero: decodeCase(base('16', '00')),
    donationNegative: decodeCase(base('16', '20'))
};

// SRC-SET-FORMS: fresh sets carry tag 258; an untagged decode re-encodes tagged
const setForms = {};
for (const [name, make] of Object.entries({
    transaction_inputs_set_always_should_be_with_tag: () => inputsOf(fakeTxInput(1), fakeTxInput(2), fakeTxInput(3)),
    ed25519keyhashes_set_always_should_be_with_tag: () => keyHashesOf(fakeKeyHash(1), fakeKeyHash(2), fakeKeyHash(3))
})) {
    const set = make();
    const type = set.constructor;
    if (!set.to_hex().startsWith('d90102') || type.from_bytes(set.to_bytes()).to_hex() !== set.to_hex()) throw new Error(name);
    const untagged = set.to_hex().replace(/^d90102/, '');
    const fromUntagged = type.from_hex(untagged);
    setForms[name] = { set: set.to_hex(), untagged, untaggedReencoded: fromUntagged.to_hex() };
}

// SRC-WITNESS and SRC-SET-FORMS for witnesses
const witnessSetHex = (configure) => { const ws = CSL.TransactionWitnessSet.new(); configure(ws); return ws.to_hex(); };
const vkeys = CSL.Vkeywitnesses.new();
for (const x of [1, 2, 3]) vkeys.add(fakeVkeyWitness(x));
const bootstraps = CSL.BootstrapWitnesses.new();
for (const x of [1, 2, 3]) bootstraps.add(fakeBootstrapWitness(x));
for (const [label, set, type] of [['vkey', vkeys, CSL.Vkeywitnesses], ['bootstrap', bootstraps, CSL.BootstrapWitnesses]]) {
    if (!set.to_hex().startsWith('d90102') || type.from_bytes(set.to_bytes()).to_hex() !== set.to_hex()) throw new Error(label);
}
const untaggedOf = h => h.replace(/^d90102/, '');
const witnesses = {
    vkey_witnesses_round_trip: { set: vkeys.to_hex(), witnessSet: witnessSetHex(ws => ws.set_vkeys(vkeys)) },
    boostrap_witnesses_round_trip: { set: bootstraps.to_hex(), witnessSet: witnessSetHex(ws => ws.set_bootstraps(bootstraps)) },
    vkeywitnesses_set_always_should_be_with_tag: { untagged: untaggedOf(vkeys.to_hex()), untaggedReencoded: CSL.Vkeywitnesses.from_hex(untaggedOf(vkeys.to_hex())).to_hex() },
    bootstrap_witnesses_set_always_should_be_with_tag: { untagged: untaggedOf(bootstraps.to_hex()), untaggedReencoded: CSL.BootstrapWitnesses.from_hex(untaggedOf(bootstraps.to_hex())).to_hex() }
};

// Bootstrap witnesses with Byron attributes: Icarus (empty map) and Daedalus (derivation path payload)
const attributes = { icarus: 'a0', daedalus: 'a101581e581c' + 'ab'.repeat(28) };
const bootstrapAttributes = {};
for (const [name, attrs] of Object.entries(attributes)) {
    const set = CSL.BootstrapWitnesses.new();
    const witness = fakeBootstrapWitness(7, Buffer.from(attrs, 'hex'));
    set.add(witness);
    const ws = witnessSetHex(w => w.set_bootstraps(set));
    const decoded = CSL.TransactionWitnessSet.from_hex(ws).bootstraps().get(0);
    bootstrapAttributes[name] = {
        witnessSet: ws, witness: witness.to_hex(), publicKey: decoded.vkey().public_key().to_hex(), signature: decoded.signature().to_hex(),
        chainCode: hex(decoded.chain_code()), attributes: hex(decoded.attributes())
    };
}

// test_witness_set_roundtrip with a fixed vkey (the source draws a random one)
const script = Buffer.from('4e4d01000033222220051200120011', 'hex');
const v1 = CSL.PlutusScript.from_bytes(script), v2 = CSL.PlutusScript.from_bytes_v2(script), v3 = CSL.PlutusScript.from_bytes_v3(script);
const scriptsOf = list => { const s = CSL.PlutusScripts.new(); for (const x of list) s.add(x); return s; };
const witnessSetRoundtrip = [[], [v1], [v2], [v3], [v1, v2], [v1, v2, v3]].map(list => {
    const ws = CSL.TransactionWitnessSet.new();
    const one = CSL.Vkeywitnesses.new();
    one.add(CSL.Vkeywitness.new(fakeVkeyNumbered(9), fakeSignature(1)));
    ws.set_vkeys(one);
    const redeemers = CSL.Redeemers.new();
    redeemers.add(CSL.Redeemer.new(CSL.RedeemerTag.new_spend(), bn(12), CSL.PlutusData.new_integer(CSL.BigInt.one()), CSL.ExUnits.new(bn(123), bn(456))));
    ws.set_redeemers(redeemers);
    const data = CSL.PlutusList.new();
    data.add(CSL.PlutusData.new_integer(CSL.BigInt.one()));
    ws.set_plutus_data(data);
    ws.set_plutus_scripts(scriptsOf(list));
    if (CSL.TransactionWitnessSet.from_bytes(ws.to_bytes()).to_hex() !== ws.to_hex()) throw new Error('test_witness_set_roundtrip');
    return { languages: list.map(s => s.language_version().kind()), witnessSet: ws.to_hex() };
});

// Witness-set wire variants
const vk1 = fakeVkeyWitness(1).to_hex(), vk2 = fakeVkeyWitness(2).to_hex(), bw1 = fakeBootstrapWitness(1).to_hex();
const witnessCase = input => { const r = outcome(() => CSL.TransactionWitnessSet.from_hex(input)); return r === 'rejected' ? { input, csl: 'rejected' } : { input, csl: r.to_hex() }; };
const witnessVariants = {
    vkeysDuplicateTagged: witnessCase('a100d9010283' + vk1 + vk1 + vk2),
    vkeysDuplicateUntagged: witnessCase('a10083' + vk1 + vk2 + vk1),
    bootstrapsDuplicateTagged: witnessCase('a102d9010282' + bw1 + bw1),
    bootstrapsDuplicateUntagged: witnessCase('a10282' + bw1 + bw1),
    vkeysIndefinite: witnessCase('a1009f' + vk1 + vk2 + 'ff'),
    vkeysEmptyUntagged: witnessCase('a10080'),
    vkeysEmptyTagged: witnessCase('a100d9010280'),
    bootstrapsEmptyUntagged: witnessCase('a10280'),
    bootstrapsEmptyTagged: witnessCase('a102d9010280'),
    vkeysTag259: witnessCase('a100d9010381' + vk1),
    bootstrapsTag259: witnessCase('a102d9010381' + bw1),
    unknownKey8: witnessCase('a10880'),
    duplicateKey: witnessCase('a20081' + vk1 + '0081' + vk2),
    vkeyShortKey: witnessCase('a1008182581f' + '01'.repeat(31) + '5840' + '01'.repeat(64)),
    vkeyShortSignature: witnessCase('a1008182' + '5820' + '01'.repeat(32) + '583f' + '01'.repeat(63)),
    vkeyThreeItems: witnessCase('a1008183' + '5820' + '01'.repeat(32) + '5840' + '01'.repeat(64) + '00'),
    bootstrapShortChainCode: witnessCase('a1028184' + '5820' + '01'.repeat(32) + '5840' + '01'.repeat(64) + '581f' + '01'.repeat(31) + '41a0'),
    bootstrapThreeItems: witnessCase('a1028183' + '5820' + '01'.repeat(32) + '5840' + '01'.repeat(64) + '5820' + '01'.repeat(32)),
    emptySet: witnessCase('a0')
};

// Envelopes
const foundation = path.join(__dirname, '..', 'Foundation');
const h14 = fs.readFileSync(path.join(foundation, 'chain-h14.tx.cbor'));
const h14Tx = CSL.Transaction.from_bytes(h14);
const h14Fixed = CSL.FixedTransaction.from_bytes(h14);
const freshBody = CSL.TransactionBody.from_hex(bodies.transaction_round_trip_test.body);
const freshWitnesses = CSL.TransactionWitnessSet.new();
freshWitnesses.set_vkeys(vkeys);
freshWitnesses.set_bootstraps(bootstraps);
const metadata = CSL.GeneralTransactionMetadata.new();
metadata.insert(bn(674), CSL.TransactionMetadatum.new_text('v6'));
const auxiliary = CSL.AuxiliaryData.new();
auxiliary.set_metadata(metadata);
const aux = auxiliary.to_hex();
const freshTx = CSL.Transaction.new(freshBody, freshWitnesses, auxiliary);
freshTx.set_is_valid(false);
const nullAuxTx = CSL.Transaction.new(CSL.TransactionBody.from_hex(bodies.test_tx_body_roundtrip.body), CSL.TransactionWitnessSet.new());
const envelopeCase = input => {
    const tx = outcome(() => CSL.Transaction.from_hex(input));
    if (tx === 'rejected') return { input, csl: 'rejected' };
    const fixed = CSL.FixedTransaction.from_hex(input);
    return { input, csl: tx.to_hex(), cslFixed: fixed.to_hex(), isValid: tx.is_valid(), auxiliaryData: tx.auxiliary_data()?.to_hex() ?? null, transactionHash: fixed.transaction_hash().to_hex() };
};
const shelleyBody = bodies.test_tx_body_roundtrip.body;
const envelopes = {
    chainH14: {
        sha256: sha(h14), bodyHash: h14Fixed.transaction_hash().to_hex(), isValid: h14Tx.is_valid(), auxiliaryData: h14Tx.auxiliary_data()?.to_hex() ?? null,
        vkeys: (() => { const r = []; const w = h14Tx.witness_set().vkeys(); for (let i = 0; i < w.len(); i++) r.push(w.get(i).to_hex()); return r; })(),
        witnessSet: h14Tx.witness_set().to_hex(), cslFixed: h14Fixed.to_hex(), cslFresh: h14Tx.to_hex()
    },
    freshInvalidWithAuxiliary: { body: freshBody.to_hex(), witnessSet: freshWitnesses.to_hex(), auxiliaryData: aux, transaction: freshTx.to_hex(), transactionHash: bodyHash(freshBody.to_hex()) },
    freshNullAuxiliary: { transaction: nullAuxTx.to_hex() },
    threeItemWithAuxiliary: envelopeCase('83' + shelleyBody + 'a0' + aux),
    threeItemNull: envelopeCase('83' + shelleyBody + 'a0' + 'f6'),
    fourItemInvalidNull: envelopeCase('84' + shelleyBody + 'a0' + 'f4' + 'f6'),
    indefiniteFourItem: envelopeCase('9f' + shelleyBody + 'a0' + 'f5' + 'f6' + 'ff'),
    twoItems: envelopeCase('82' + shelleyBody + 'a0'),
    fiveItems: envelopeCase('85' + shelleyBody + 'a0' + 'f5' + 'f6' + 'f6'),
    fourItemNullValidity: envelopeCase('84' + shelleyBody + 'a0' + 'f6' + 'f6'),
    threeItemBoolean: envelopeCase('83' + shelleyBody + 'a0' + 'f5'),
    auxiliaryInteger: envelopeCase('84' + shelleyBody + 'a0' + 'f5' + '01'),
    auxiliaryTag259: envelopeCase('84' + shelleyBody + 'a0' + 'f5' + 'd90103a0'),
    auxiliaryShelleyMa: envelopeCase('84' + shelleyBody + 'a0' + 'f5' + '82a080')
};

const files = dir => fs.readdirSync(path.join(__dirname, dir)).map(x => path.join(dir, x).replace(/\\/g, '/'));
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, runDate: new Date().toISOString(),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    ledgerCommit: 'eac9a8b9b21c07f33a5191bd4294648b2303fc40',
    wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    scope: 'Distributed CSL17 controls for body keys 5, 8, 9, 13-18, 21, 22, transaction envelopes and key/bootstrap witnesses. No upstream Rust suite, ledger execution, chain acquisition or signing.',
    fakeBaseAddresses: Object.fromEntries([1, 2, 4].map(i => [i, fakeBaseAddress(i).to_hex()])),
    bodies, sets, variants, setForms, witnesses, bootstrapAttributes, witnessSetRoundtrip, witnessVariants, envelopes,
    inputs: { '../Foundation/chain-h14.tx.cbor': sha(h14) },
    artifacts: Object.fromEntries([...files('ReferenceSources'), ...files('Notices')].map(x => [x, sha(fs.readFileSync(path.join(__dirname, x)))])),
    generatorSha256: sha(fs.readFileSync(__filename))
}, null, 2) + '\n');
console.log('Executed CSL17 body-field, witness and envelope controls.');
