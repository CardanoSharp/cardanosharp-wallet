using CardanoSharp.Wallet.Encoding;
using CardanoSharp.Wallet.Enums;
using CardanoSharp.Wallet.Extensions;
using CardanoSharp.Wallet.Extensions.Models;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using CardanoSharp.Wallet.Utilities;

namespace CardanoSharp.Wallet.Models.Addresses
{
    public class Address
        : IEqualityComparer<Address>,
            IEquatable<Address>,
            IEquatable<string>,
            IEquatable<byte[]>
    {
        private readonly byte[] _bytes;
        private string _address;
        public AddressType AddressType { get; }
        public NetworkType NetworkType { get; }

        public Address() { }

        public Address(byte[] address) : this((byte[])address.Clone(), null) { }

        public Address(string prefix, byte[] address) : this((byte[])address.Clone(), prefix) { }

        private Address(byte[] ownedBytes, string? prefix)
        {
            _bytes = ownedBytes;
            AddressType = GetAddressType();
            NetworkType = GetNetworkType();
            Prefix = prefix ?? AddressUtility.GetPrefix(AddressType, NetworkType);
            _address = Bech32.Encode(_bytes, Prefix);
        }

        public static Address FromBytes(byte[] bytes)
        {
            if (bytes is null) throw new ArgumentNullException(nameof(bytes));
            var copy = (byte[])bytes.Clone();
            if (copy.Length > 0 && copy[0] >> 4 == 8) return new Address(copy, ByronEncoding.Parse(copy));
            Validate(copy);
            var tail = (copy[0] & 0x0F) == 0 ? "_test" : "";
            var head = (copy[0] >> 4) >= 0x0E ? "stake" : "addr";
            return new Address(copy, head + tail);
        }

        private Address(byte[] bytes, (byte[] Attributes, uint Magic) byron)
        {
            _bytes = bytes;
            _address = ByronEncoding.Encode(bytes);
            ByronAttributes = byron.Attributes;
            AddressType = AddressType.Byron;
            NetworkType = byron.Magic == 764824073 ? NetworkType.Mainnet : NetworkType.Testnet;
            Prefix = "";
        }

        internal byte[]? ByronAttributes { get; }

        public static Address FromBase58(string base58)
        {
            var bytes = ByronEncoding.Decode(base58);
            return new Address(bytes, ByronEncoding.Parse(bytes));
        }

        public static Address FromHex(string hex) => FromBytes(StrictEncoding.ParseHex(hex, "Address"));

        public static Address FromBech32(string bech32)
        {
            var bytes = StrictEncoding.DecodeBech32(bech32, "Address", out var prefix);
            Validate(bytes);
            return new Address(bytes, prefix);
        }

        private static void Validate(byte[] bytes)
        {
            if (bytes.Length == 0) throw new FormatException("Address must contain bytes.");
            const int hash = 28;
            var type = bytes[0] >> 4;
            switch (type)
            {
                case <= 0x03:
                    RequireLength(bytes, 1 + 2 * hash);
                    break;
                case 0x04:
                case 0x05:
                    if (bytes.Length < 1 + hash + 3) throw new FormatException("Pointer address is too short.");
                    var offset = 1 + hash;
                    for (var i = 0; i < 3; i++)
                    {
                        while (true)
                        {
                            if (offset >= bytes.Length) throw new FormatException("Pointer address ends inside a pointer value.");
                            if ((bytes[offset++] & 0x80) == 0) break;
                        }
                    }
                    if (offset != bytes.Length) throw new FormatException("Pointer address has trailing bytes.");
                    break;
                case 0x06:
                case 0x07:
                case 0x0E:
                case 0x0F:
                    RequireLength(bytes, 1 + hash);
                    break;
                case 0x08:
                    throw new FormatException("Use bytes or base58 for Byron addresses.");
                default:
                    throw new FormatException($"Address header type {type} is not a Shelley address type.");
            }
        }

        private static void RequireLength(byte[] bytes, int length)
        {
            if (bytes.Length != length)
                throw new FormatException($"Address with header 0x{bytes[0]:x2} must be {length} bytes, not {bytes.Length}.");
        }

        public int NetworkId => AddressType == AddressType.Byron ? (NetworkType == NetworkType.Mainnet ? 1 : 0) :
            _bytes is { Length: > 0 } ? _bytes[0] & 0x0F : throw new InvalidOperationException("Address has no bytes.");

        public Address(string address)
        {
            if (string.IsNullOrWhiteSpace(address))
                throw new ArgumentNullException(nameof(address));

            _address = address;
            try
            {
                _bytes = Bech32.Decode(_address, out byte witVer, out string prefix);
                Prefix = prefix;
                WitnessVersion = witVer;
                AddressType = GetAddressType();
                NetworkType = GetNetworkType();
            }
            catch
            {
                _bytes = null!;
                NetworkType = NetworkType.Unknown;
            }
        }

        /// <summary>
        /// Returns <see cref="AddressType"/> as defined in https://github.com/cardano-foundation/CIPs/blob/master/CIP-0019/CIP-0019.md
        /// </summary>
        /// <returns>
        ///     <para><see cref="AddressType.Base"/> if AddressType header is 0x01</para>
        ///     <para><see cref="AddressType.Enterprise"/> if AddressType header is 0x06</para>
        ///     <para>otherwise <see cref="AddressType.Base"/></para>
        /// </returns>
        /// <returns></returns>
        private AddressType GetAddressType()
        {
            return (_bytes[0] >> 4) switch
            {
                0x00 => AddressType.Base,
                0x01 => AddressType.Script,
                0x02 => AddressType.BaseWithScriptDelegation,
                0x03 => AddressType.ScriptWithScriptDelegation,
                0x04 => AddressType.BaseWithPtrDelegation,
                0x05 => AddressType.ScriptWithPtrDelegation,
                0x06 => AddressType.Enterprise,
                0x07 => AddressType.EnterpriseScript,
                0x0e => AddressType.Stake,
                0x0f => AddressType.ScriptStake,
                _ => AddressType.Base
            };
        }

        /// <summary>
        /// Returns <see cref="NetworkType"/> as defined in https://github.com/cardano-foundation/CIPs/blob/master/CIP-0019/CIP-0019.md
        /// </summary>
        /// <returns>
        ///     <para><see cref="NetworkType.Testnet"/> if Metwork header is 0x00</para>
        ///     <para><see cref="NetworkType.Mainnet"/> if Network header is 0x01</para>
        /// </returns>
        /// <exception cref="InvalidOperationException">If LSB is </exception>"
        private NetworkType GetNetworkType()
        {
            return (_bytes[0] & 0x0f) switch
            {
                0x00 => NetworkType.Testnet,
                0x01 => NetworkType.Mainnet,
                _ => NetworkType.Unknown,
            };
        }

        public string Prefix { get; set; }
        public byte WitnessVersion { get; set; }

        internal bool MatchesSigningKey(byte[] publicKey) =>
            AddressType is AddressType.Base or AddressType.BaseWithScriptDelegation or AddressType.BaseWithPtrDelegation
                or AddressType.Enterprise or AddressType.Stake &&
            this.GetPublicKeyHash().SequenceEqual(HashUtility.Blake2b224(publicKey));

        public bool Equals(string other)
        {
            return _address.Equals(other);
        }

        public bool Equals(byte[] other)
        {
            return _bytes != null && _bytes.SequenceEqual(other);
        }

        public bool Equals(Address? other) =>
            ReferenceEquals(this, other) || (other?._bytes != null && Equals(other._bytes));

        public byte[] GetBytes()
        {
            return _bytes == null ? null! : (byte[])_bytes.Clone();
        }

        public override string ToString()
        {
            return _address;
        }

        public string ToStringHex()
        {
            return _bytes.ToStringHex();
        }

        public override bool Equals(object? obj) => obj is Address other && Equals(other);

        public bool Equals(Address? x, Address? y) => object.Equals(x, y);

        public int GetHashCode(Address obj) => obj.GetHashCode();

        public override int GetHashCode()
        {
            if (_bytes == null) return RuntimeHelpers.GetHashCode(this);
            unchecked
            {
                var hash = 17;
                foreach (var b in _bytes) hash = hash * 31 + b;
                return hash;
            }
        }
    }
}
