const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const CSL = require(process.argv[2]);
const pkg = require(path.join(process.argv[2], 'package.json'));
if (pkg.version !== '17.0.0') throw new Error('Expected CSL 17.0.0');
const bn = x => CSL.BigNum.from_str(String(x));
const sha = x => crypto.createHash('sha256').update(x).digest('hex');
const hex = x => Buffer.from(x).toString('hex');
const same = (label, actual, expected) => { if (actual !== expected) throw new Error(`${label}: ${actual} !== ${expected}`); return actual; };
const rejects = (label, fn) => { try { fn(); } catch { return true; } throw new Error('Expected CSL rejection: ' + label); };
const harden = i => (0x80000000 + i) >>> 0;
const keyHash = (b, n = 28) => CSL.Ed25519KeyHash.from_bytes(Buffer.alloc(n, b));
const scriptHash = b => CSL.ScriptHash.from_bytes(Buffer.alloc(28, b));
const fakeBytes32 = x => Buffer.from([x, 239, 181, 120, 142, 135, 19, 200, 68, 223, 211, 43, 46, 145, 222, 30, 48, 159, 239, 255, 213, 85, 248, 39, 204, 158, 225, 100, 1, 2, 3, 4]);
const fakeKeyHash = x => CSL.Ed25519KeyHash.from_bytes(fakeBytes32(x).subarray(0, 28));
const keyCred = h => CSL.Credential.from_keyhash(h);
const describe = a => ({ hex: a.to_hex(), bech32: a.to_bech32(undefined), kind: a.kind(), networkId: a.network_id() });

// address.rs serialize_consistency tests
const consistency = {};
const add = (name, a) => { same(name + ' roundtrip', CSL.Address.from_bytes(a.to_bytes()).to_hex(), a.to_hex()); consistency[name] = { hex: a.to_hex(), networkId: a.network_id(), decodedNetworkId: CSL.Address.from_bytes(a.to_bytes()).network_id() }; };
add('base_serialize_consistency', CSL.BaseAddress.new(5, keyCred(keyHash(23)), CSL.Credential.from_scripthash(scriptHash(42))).to_address());
add('ptr_serialize_consistency', CSL.PointerAddress.new(25, keyCred(keyHash(23)), CSL.Pointer.new_pointer(bn(2354556573), bn(127), bn(0))).to_address());
add('enterprise_serialize_consistency', CSL.EnterpriseAddress.new(64, keyCred(keyHash(23))).to_address());
add('reward_serialize_consistency', CSL.RewardAddress.new(9, CSL.Credential.from_scripthash(scriptHash(127))).to_address());

// address.rs addresses_network_id (Byron and MalformedAddress cases recorded separately)
const networkIds = {
    base: describe(CSL.BaseAddress.new(1, keyCred(fakeKeyHash(1)), keyCred(fakeKeyHash(2))).to_address()),
    pointer: describe(CSL.PointerAddress.new(2, keyCred(fakeKeyHash(3)), CSL.Pointer.new_pointer(bn(1), bn(2), bn(3))).to_address()),
    enterprise: describe(CSL.EnterpriseAddress.new(3, keyCred(fakeKeyHash(4))).to_address()),
    reward: describe(CSL.RewardAddress.new(4, keyCred(fakeKeyHash(5))).to_address())
};
same('byron network id', CSL.ByronAddress.from_base58('Ae2tdPwUPEZ6r6zbg4ibhFrNnyKHg7SYuPSfDpjKxgvwFX9LquRep7gj7FQ').network_id(), 1);
rejects('MalformedAddress [255; 6]', () => CSL.Address.from_bytes(Buffer.alloc(6, 255)));

// CIP-19 vectors (already ported by AddressPrefixRegressionTests) read by CSL
const cip19 = ['addr1qx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer3n0d3vllmyqwsx5wktcd8cc3sq835lu7drv2xwl2wywfgse35a3x',
    'addr1z8phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gten0d3vllmyqwsx5wktcd8cc3sq835lu7drv2xwl2wywfgs9yc0hh',
    'addr1yx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerkr0vd4msrxnuwnccdxlhdjar77j6lg0wypcc9uar5d2shs2z78ve',
    'addr1x8phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gt7r0vd4msrxnuwnccdxlhdjar77j6lg0wypcc9uar5d2shskhj42g',
    'addr1gx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer5pnz75xxcrzqf96k',
    'addr128phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtupnz75xxcrtw79hu',
    'addr1vx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzers66hrl8',
    'addr1w8phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtcyjy7wx',
    'stake1uyehkck0lajq8gr28t9uxnuvgcqrc6070x3k9r8048z8y5gh6ffgw',
    'stake178phkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtcccycj5',
    'addr_test1qz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer3n0d3vllmyqwsx5wktcd8cc3sq835lu7drv2xwl2wywfgs68faae',
    'addr_test1zrphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gten0d3vllmyqwsx5wktcd8cc3sq835lu7drv2xwl2wywfgsxj90mg',
    'addr_test1yz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerkr0vd4msrxnuwnccdxlhdjar77j6lg0wypcc9uar5d2shsf5r8qx',
    'addr_test1xrphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gt7r0vd4msrxnuwnccdxlhdjar77j6lg0wypcc9uar5d2shs4p04xh',
    'addr_test1gz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer5pnz75xxcrdw5vky',
    'addr_test12rphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtupnz75xxcryqrvmw',
    'addr_test1vz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzerspjrlsz',
    'addr_test1wrphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtcl6szpr',
    'stake_test1uqehkck0lajq8gr28t9uxnuvgcqrc6070x3k9r8048z8y5gssrtvn',
    'stake_test17rphkx6acpnf78fuvxn0mkew3l0fd058hzquvz7w36x4gtcljw6kf'];
const cip19Addresses = Object.fromEntries(cip19.map(b => { const a = CSL.Address.from_bech32(b); same(b, a.to_bech32(undefined), b); return [b, describe(a)]; }));

// address.rs malformed_addres_deserialisation_errors, plus byte-level malformations
rejects('malformed_addres_deserialisation_errors', () => CSL.Address.from_bech32('addr1q9d66zzs27kppmx8qc8h43q7m4hkxp5d39377lvxefvxd8j7eukjsdqc5c97t2zg5guqadepqqx6rc9m7wtnxy6tajjvk4a0kze4ljyuvvrpexg5up2sqxj33363v35gtew'));
const base = Buffer.from(consistency.base_serialize_consistency.hex, 'hex');
const ptr = Buffer.from(networkIds.pointer.hex, 'hex');
const malformedBytes = {
    empty: '',
    baseShort: hex(base.subarray(0, 56)),
    baseLong: hex(Buffer.concat([base, Buffer.from([0])])),
    enterpriseShort: hex(Buffer.concat([Buffer.from([0x61]), Buffer.alloc(27, 1)])),
    enterpriseLong: hex(Buffer.concat([Buffer.from([0x61]), Buffer.alloc(29, 1)])),
    rewardShort: hex(Buffer.concat([Buffer.from([0xe1]), Buffer.alloc(27, 1)])),
    rewardLong: hex(Buffer.concat([Buffer.from([0xe1]), Buffer.alloc(29, 1)])),
    pointerTrailing: hex(Buffer.concat([ptr, Buffer.from([0])])),
    pointerTruncated: hex(ptr.subarray(0, ptr.length - 1)),
    pointerUnterminated: hex(Buffer.concat([ptr.subarray(0, 29), Buffer.from([0x81, 0x82, 0x83])])),
    header9: hex(Buffer.concat([Buffer.from([0x91]), Buffer.alloc(28, 1)])),
    headerA: hex(Buffer.concat([Buffer.from([0xa1]), Buffer.alloc(28, 1)])),
    headerD: hex(Buffer.concat([Buffer.from([0xd1]), Buffer.alloc(28, 1)])),
    malformedAddress: hex(Buffer.alloc(6, 255))
};
for (const [k, v] of Object.entries(malformedBytes)) rejects(k, () => CSL.Address.from_bytes(Buffer.from(v, 'hex')));

// address.rs bip32 tests
const fromEntropy = h => CSL.Bip32PrivateKey.from_bip39_entropy(Buffer.from(h, 'hex'), Buffer.alloc(0));
const entropy12 = 'df9ed25ed146bf43336a5d7cf7395994';
const entropy15 = '0ccb74f36b7da1649a8144675522d4d8097c6412';
const entropy24 = '4e828f9a67ddcff0e6391ad4f26ddb7579f59ba14b6dd4baf63dcfdb9d2420da';
const derive = (root, purpose, account, role, index) => root.derive(harden(purpose)).derive(harden(1815)).derive(harden(account)).derive(role).derive(index);
const pub = k => { const p = k.to_public(); return { key: hex(p.to_raw_key().as_bytes()), chaincode: hex(p.chaincode()), keyHash: p.to_raw_key().hash().to_hex() }; };
const baseOf = (net, s, t) => CSL.BaseAddress.new(net, keyCred(s.to_public().to_raw_key().hash()), keyCred(t.to_public().to_raw_key().hash())).to_address().to_bech32(undefined);
const r12 = fromEntropy(entropy12), r15 = fromEntropy(entropy15), r24 = fromEntropy(entropy24);
const bip32 = {
    bip32_12_base: {
        spend: pub(derive(r12, 1852, 0, 0, 0)), stake: pub(derive(r12, 1852, 0, 2, 0)),
        testnet: same('bip32_12_base 0', baseOf(0, derive(r12, 1852, 0, 0, 0), derive(r12, 1852, 0, 2, 0)), 'addr_test1qz2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer3jcu5d8ps7zex2k2xt3uqxgjqnnj83ws8lhrn648jjxtwq2ytjqp'),
        mainnet: same('bip32_12_base 1', baseOf(1, derive(r12, 1852, 0, 0, 0), derive(r12, 1852, 0, 2, 0)), 'addr1qx2fxv2umyhttkxyxp8x0dlpdt3k6cwng5pxj3jhsydzer3jcu5d8ps7zex2k2xt3uqxgjqnnj83ws8lhrn648jjxtwqfjkjv7')
    },
    bip32_15_byron: {
        key: pub(derive(r15, 44, 0, 0, 0)),
        base58: same('bip32_15_byron', CSL.ByronAddress.icarus_from_key(derive(r15, 44, 0, 0, 0).to_public(), CSL.NetworkInfo.mainnet().protocol_magic()).to_base58(), 'Ae2tdPwUPEZHtBmjZBF4YpMkK9tMSPTE2ADEZTPN97saNkhG78TvXdp3GDk'),
        byronBytes: hex(CSL.ByronAddress.from_base58('Ae2tdPwUPEZHtBmjZBF4YpMkK9tMSPTE2ADEZTPN97saNkhG78TvXdp3GDk').to_bytes())
    },
    bip32_24_base_multisig_hd_derivation: {
        spend: pub(derive(r24, 1854, 0, 0, 0)), stake: pub(derive(r24, 1854, 0, 2, 0)),
        testnet: same('bip32_24_multisig 0', baseOf(0, derive(r24, 1854, 0, 0, 0), derive(r24, 1854, 0, 2, 0)), 'addr_test1qz8fg2e9yn0ga6sav0760cxmx0antql96mfuhqgzcc5swugw2jqqlugnx9qjep9xvcx40z0zfyep55r2t3lav5smyjrs96cusg'),
        mainnet: same('bip32_24_multisig 1', baseOf(1, derive(r24, 1854, 0, 0, 0), derive(r24, 1854, 0, 2, 0)), 'addr1qx8fg2e9yn0ga6sav0760cxmx0antql96mfuhqgzcc5swugw2jqqlugnx9qjep9xvcx40z0zfyep55r2t3lav5smyjrsxv9uuh')
    }
};

// crypto.rs xprv_128_test, chaincode_gen, private_key_from_bech32 (fixed keys stand in for generated ones)
const xprv = {
    root: same('xprv root', hex(r15.as_bytes()), 'b8f2bece9bdfe2b0282f5bad705562ac996efb6af96b648f4445ec44f47ad95c10e3d72f26ed075422a36ed8585c745a0e1150bcceba2357d058636991f38a3791e248de509c070d812ab2fda57860ac876bc489192c1ef4ce253c197ee219a4'),
    xprv128: same('xprv128', hex(r15.to_128_xprv()), 'b8f2bece9bdfe2b0282f5bad705562ac996efb6af96b648f4445ec44f47ad95c10e3d72f26ed075422a36ed8585c745a0e1150bcceba2357d058636991f38a37cf76399a210de8720e9fa894e45e41e29ab525e30bc402801c076250d1585bcd91e248de509c070d812ab2fda57860ac876bc489192c1ef4ce253c197ee219a4'),
    rootBech32: r15.to_bech32(),
    chaincode: same('chaincode', hex(r15.chaincode()), '91e248de509c070d812ab2fda57860ac876bc489192c1ef4ce253c197ee219a4'),
    publicChaincode: same('public chaincode', hex(r15.to_public().chaincode()), '91e248de509c070d812ab2fda57860ac876bc489192c1ef4ce253c197ee219a4'),
    rootPublicKey: hex(r15.to_public().to_raw_key().as_bytes())
};
same('from_128_xprv', CSL.Bip32PrivateKey.from_128_xprv(r15.to_128_xprv()).to_bech32(), r15.to_bech32());
xprv.mismatchedPublicKeyAccepted = hex(CSL.Bip32PrivateKey.from_128_xprv(Buffer.concat([r15.to_128_xprv().subarray(0, 64), Buffer.alloc(32, 1), r15.chaincode()])).as_bytes()) === xprv.root;
const normal = CSL.PrivateKey.from_normal_bytes(Buffer.alloc(32, 7));
const extended = derive(r12, 1852, 0, 0, 0).to_raw_key();
const privateKeys = {
    normal: { hex: hex(normal.as_bytes()), bech32: normal.to_bech32(), publicKey: hex(normal.to_public().as_bytes()) },
    extended: { hex: hex(extended.as_bytes()), bech32: extended.to_bech32(), publicKey: hex(extended.to_public().as_bytes()) }
};
same('normal from_bech32', hex(CSL.PrivateKey.from_bech32(normal.to_bech32()).as_bytes()), privateKeys.normal.hex);
same('extended from_bech32', hex(CSL.PrivateKey.from_bech32(extended.to_bech32()).as_bytes()), privateKeys.extended.hex);
rejects('qwe', () => CSL.PrivateKey.from_bech32('qwe'));

// CIP-105 vectors: CSL derivation reproduces vectors 1 and 2 (entropy known); script hashes for all four
const cipDir = path.join(__dirname, 'ReferenceSources');
const vectors = {};
for (const n of [1, 2, 3, 4]) {
    const text = fs.readFileSync(path.join(cipDir, `cip-0105-test-vector-${n}.md`), 'utf8');
    const hexes = [...text.matchAll(/^Hex: `([0-9a-f]+)`/gm)].map(m => m[1]);
    const bechs = [...text.matchAll(/^Bech32: `([0-9a-z_]+)`/gm)].map(m => m[1]);
    if (hexes.length !== 33 || bechs.length !== 33) throw new Error('CIP-105 vector shape ' + n);
    const v = { mnemonic: text.match(/\*\*Mnemonic:\*\* `([a-z ]+)`/)[1], account: parseInt(text.match(/\*\*Account index:\*\* `0x([0-9a-f]+)`/)[1], 16) - 0x80000000 };
    ['drep', 'cc_cold', 'cc_hot'].forEach((role, i) => {
        const h = hexes.slice(i * 11, i * 11 + 11), b = bechs.slice(i * 11, i * 11 + 11);
        same(`v${n} ${role} vkh equal`, h[4], h[5]);
        const vkh = CSL.Ed25519KeyHash.from_hex(h[5]);
        same(`v${n} ${role} legacy bech32`, vkh.to_bech32(role), b[4]);
        same(`v${n} ${role} vkh bech32`, vkh.to_bech32(role + '_vkh'), b[5]);
        const s1 = CSL.NativeScript.new_script_all(CSL.ScriptAll.new((() => { const s = CSL.NativeScripts.new(); s.add(CSL.NativeScript.new_script_pubkey(CSL.ScriptPubkey.new(vkh))); s.add(CSL.NativeScript.new_timelock_start(CSL.TimelockStart.new_timelockstart(bn(5001)))); return s; })()));
        const inner = CSL.NativeScripts.new(); inner.add(CSL.NativeScript.new_timelock_start(CSL.TimelockStart.new_timelockstart(bn(5001)))); inner.add(CSL.NativeScript.new_timelock_expiry(CSL.TimelockExpiry.new_timelockexpiry(bn(6001))));
        const s2list = CSL.NativeScripts.new(); s2list.add(CSL.NativeScript.new_script_pubkey(CSL.ScriptPubkey.new(vkh))); s2list.add(CSL.NativeScript.new_script_all(CSL.ScriptAll.new(inner)));
        const s2 = CSL.NativeScript.new_script_any(CSL.ScriptAny.new(s2list));
        same(`v${n} ${role} script1`, s1.hash().to_hex(), h[7]);
        same(`v${n} ${role} script2`, s2.hash().to_hex(), h[9]);
        same(`v${n} ${role} script1 legacy bech32`, s1.hash().to_bech32(role + '_script'), b[7]);
        same(`v${n} ${role} script2 legacy bech32`, s2.hash().to_bech32(role + '_script'), b[9]);
        const roleIndex = { drep: 3, cc_cold: 4, cc_hot: 5 }[role];
        const root = n <= 2 ? r12 : null;
        if (root) {
            const k = derive(root, 1852, v.account, roleIndex, 0);
            same(`v${n} ${role} sk`, hex(k.to_raw_key().as_bytes()), h[0]);
            same(`v${n} ${role} vk`, hex(k.to_public().to_raw_key().as_bytes()), h[1]);
            same(`v${n} ${role} xsk`, hex(k.to_raw_key().as_bytes()) + hex(k.chaincode()), h[2]);
            same(`v${n} ${role} xvk`, hex(k.to_public().as_bytes()), h[3]);
            same(`v${n} ${role} hash`, k.to_public().to_raw_key().hash().to_hex(), h[5]);
        }
    });
    vectors['test-vector-' + n] = { ...v, cslDerivationChecked: n <= 2, cslScriptHashesChecked: true, cslLegacyAndVkhBech32Checked: true };
}

const files = dir => fs.readdirSync(path.join(__dirname, dir)).map(x => path.join(dir, x).replace(/\\/g, '/'));
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify({
    package: pkg.name, version: pkg.version, runDate: new Date().toISOString(),
    sourceCommit: '6b4253814f1831fee06cda2718fd47174960ace1',
    cipsCommit: '6424b4fd8c76e61b78feb303182a7aa61453e78d',
    cardanoApiCommit: '970abf91912c4d1c0f286ae8f6b19056afb64799',
    cardanoKeysCommit: '0250d3608196116e3ab935a783267026c1ec090f',
    wasmSha256: sha(fs.readFileSync(path.join(process.argv[2], 'cardano_serialization_lib_bg.wasm'))),
    scope: 'Distributed CSL17 controls for SRC-ADDRESS-KEY ports and CIP-105 cross-checks. No upstream Rust or Haskell suite, chain, ledger or signing execution. CIP-129 has no CSL oracle.',
    consistency, networkIds, cip19Addresses, malformedBytes, bip32, xprv, privateKeys, cip105: vectors,
    artifacts: Object.fromEntries([...files('ReferenceSources'), ...files('Notices')].map(x => [x, sha(fs.readFileSync(path.join(__dirname, x)))])),
    generatorSha256: sha(fs.readFileSync(__filename))
}, null, 2) + '\n');
console.log('Executed CSL17 key and address controls.');
