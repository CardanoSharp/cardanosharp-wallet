using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Models.Addresses;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public abstract partial record PlutusData
    {
        public static PlutusBytes FromText(string text, System.Text.Encoding encoding) =>
            Bytes((encoding ?? throw new ArgumentNullException(nameof(encoding))).GetBytes(text));

        public static PlutusConstr FromCredential(Credential credential)
        {
            if (credential == null) throw new ArgumentNullException(nameof(credential));
            return Constr(credential.Kind, new PlutusBytes(credential.Hash));
        }

        public Credential AsCredential()
        {
            if (this is not PlutusConstr { Alternative: <= 1, Fields: { Count: 1 } } c ||
                c.Fields[0] is not PlutusBytes b || b.Value.Length != 28)
                throw new FormatException("Expected a key or script credential with one 28-byte hash.");
            return c.Alternative == 0 ? new Credential.KeyHash(b.Value) : new Credential.ScriptHash(b.Value);
        }

        public static PlutusConstr FromAddress(Address address)
        {
            if (address == null) throw new ArgumentNullException(nameof(address));
            var bytes = address.GetBytes();
            Address.FromBytes(bytes);
            var kind = bytes[0] >> 4;
            if (kind > 7) throw new ArgumentException("Expected a payment address.", nameof(address));
            PlutusConstr Hash(int offset, int type) => Constr((ulong)(type & 1), Bytes(bytes.Skip(offset).Take(28).ToArray()));

            var offset = 29;
            PlutusInteger Next()
            {
                ulong n = 0;
                byte digit;
                do
                {
                    digit = bytes[offset++];
                    if (n > ulong.MaxValue >> 7) throw new FormatException("Pointer exceeds uint64.");
                    n = (n << 7) | (uint)(digit & 127);
                } while (digit >= 128);
                return Integer(n);
            }

            var stake = kind switch
            {
                <= 3 => Some(Constr(0, Hash(29, kind >> 1))),
                <= 5 => Some(Constr(1, Next(), Next(), Next())),
                _ => None()
            };
            return Constr(0, Hash(1, kind), stake);
        }

        public Address AsAddress(int networkId)
        {
            if (networkId < 0 || networkId > 15) throw new ArgumentOutOfRangeException(nameof(networkId));
            if (this is not PlutusConstr { Alternative: 0, Fields: { Count: 2 } } address)
                throw new FormatException("Expected address constructor 0 with payment and optional stake.");
            var payment = address.Fields[0].AsCredential();
            var bytes = new List<byte> { (byte)(networkId | ((int)payment.Kind << 4)) };
            bytes.AddRange(payment.Hash.ToArray());
            if (address.Fields[1] is PlutusConstr { Alternative: 1, Fields: { Count: 0 } })
                bytes[0] |= 0x60;
            else if (address.Fields[1] is PlutusConstr { Alternative: 0, Fields: { Count: 1 } } some)
            {
                switch (some.Fields[0])
                {
                    case PlutusConstr { Alternative: 0, Fields: { Count: 1 } } hash:
                        var stake = hash.Fields[0].AsCredential();
                        bytes[0] |= (byte)(stake.Kind << 5);
                        bytes.AddRange(stake.Hash.ToArray());
                        break;
                    case PlutusConstr { Alternative: 1, Fields: { Count: 3 } } pointer:
                        bytes[0] |= 0x40;
                        foreach (var part in pointer.Fields)
                        {
                            if (part is not PlutusInteger i || i.Value < 0 || i.Value > ulong.MaxValue)
                                throw new FormatException("Expected unsigned pointer components.");
                            WriteComponent(bytes, (ulong)i.Value, 0);
                        }
                        break;
                    default: throw new FormatException("Expected a staking hash or pointer.");
                }
            }
            else throw new FormatException("Expected Some(stake) or None.");
            return Address.FromBytes(bytes.ToArray());
        }

        private static void WriteComponent(List<byte> bytes, ulong value, int flag)
        {
            if (value >= 128) WriteComponent(bytes, value >> 7, 128);
            bytes.Add((byte)(flag | (int)(value & 127)));
        }
    }
}
