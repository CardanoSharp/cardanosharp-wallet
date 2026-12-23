const fs = require('node:fs');
const path = require('node:path');
const pkg = path.resolve(process.argv[2]);
const c = require(pkg);
const { version } = require(path.join(pkg, 'package.json'));
if (version !== '17.0.0') throw Error(version);
const { addresses } = require('../Complete/vectors.json');
const key = '581c' + '02'.repeat(28);
const hash = '5820' + '01'.repeat(32);
const input = i => '82' + hash + '0' + i;
const asset = 'a1' + key + 'a1410304';
const addr = '5839' + addresses[1];
const aux = c.AuxiliaryData.from_hex('a11902a1626869');
const auxHash = c.hash_auxiliary_data(aux).to_hex();
const fields = [
  '00' + '81' + input(0),
  '01' + '81a400' + addr + '018201' + asset + '028201d818410503d818458202420607',
  '0207', '0308', '048182008200' + key,
  '075820' + auxHash, '0809', '09' + asset, '0b' + hash,
  '0d81' + input(1), '0e81' + key, '0f00',
  '1082' + addr + '0a', '110b', '1281' + input(2)
];
const body = c.TransactionBody.from_hex('af' + fields.join(''));
const witnesses = c.TransactionWitnessSet.from_hex('a401818200' + key + '0381410105a182000082058201020681420607');
const data = c.PlutusList.new();
data.add(c.PlutusData.from_hex('05'));
witnesses.set_plutus_data(data);
const tx = c.Transaction.new(body, witnesses, aux);
const id = c.FixedTransaction.from_bytes(tx.to_bytes()).transaction_hash().to_hex();
const native = c.NativeScript.from_hex('8200' + key).hash().to_hex();
const v1 = c.PlutusScript.new(Buffer.from([1])).hash().to_hex();
const v2 = c.PlutusScript.new_v2(Buffer.from([6, 7])).hash().to_hex();
const datum = c.hash_plutus_data(data.get(0)).to_hex();
const result = { version, auxHash, native, v1, v2, datum, id, tx: tx.to_hex() };
fs.writeFileSync(path.join(__dirname, 'execution.json'), JSON.stringify(result, null, 2) + '\n');
