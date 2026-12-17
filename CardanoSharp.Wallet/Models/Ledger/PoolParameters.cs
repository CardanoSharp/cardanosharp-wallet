using System;
using System.Collections.Generic;
using System.Linq;
using CardanoSharp.Wallet.Models.Governance;

namespace CardanoSharp.Wallet.Models.Ledger
{
    public sealed record Ipv4(Bytes Value)
    {
        public Bytes Value { get; } = Value.Length == 4 ? Value : throw new ArgumentException("IPv4 requires four bytes.", nameof(Value));
    }

    public sealed record Ipv6(Bytes Value)
    {
        public Bytes Value { get; } = Value.Length == 16 ? Value : throw new ArgumentException("IPv6 requires four little-endian 32-bit words.", nameof(Value));
    }

    public abstract record Relay
    {
        private Relay() { }
        internal abstract uint Tag { get; }

        public sealed record SingleHostAddr(ushort? Port, Ipv4? Ipv4, Ipv6? Ipv6) : Relay
        {
            internal override uint Tag => 0;
        }

        public sealed record SingleHostName(ushort? Port, string DnsName) : Relay
        {
            internal override uint Tag => 1;
            public string DnsName { get; } = PoolParameters.CheckText(DnsName);
        }

        public sealed record MultiHostName(string DnsName) : Relay
        {
            internal override uint Tag => 2;
            public string DnsName { get; } = PoolParameters.CheckText(DnsName);
        }
    }

    public sealed record PoolMetadata(string Url, Bytes Hash)
    {
        public string Url { get; } = PoolParameters.CheckText(Url);
        public Bytes Hash { get; } = Hash.Length == 32 ? Hash : throw new ArgumentException("Expected a 32-byte metadata hash.", nameof(Hash));
    }

    public sealed record PoolParameters
    {
        public Bytes Operator { get; }
        public Bytes VrfKeyHash { get; }
        public ulong Pledge { get; }
        public ulong Cost { get; }
        public UnitInterval Margin { get; }
        public Bytes RewardAccount { get; }
        public IReadOnlyList<Bytes> Owners { get; }
        public IReadOnlyList<Relay> Relays { get; }
        public PoolMetadata? Metadata { get; }

        public PoolParameters(Bytes operatorHash, Bytes vrfKeyHash, ulong pledge, ulong cost, UnitInterval margin,
            Bytes rewardAccount, IEnumerable<Bytes> owners, IEnumerable<Relay> relays, PoolMetadata? metadata = null)
        {
            if (operatorHash.Length != 28) throw new ArgumentException("Expected a 28-byte operator hash.", nameof(operatorHash));
            if (vrfKeyHash.Length != 32) throw new ArgumentException("Expected a 32-byte VRF hash.", nameof(vrfKeyHash));
            if (!TransactionBody.IsRewardAccount(rewardAccount)) throw new ArgumentException("Invalid pool reward account.", nameof(rewardAccount));
            Operator = operatorHash;
            VrfKeyHash = vrfKeyHash;
            Pledge = pledge;
            Cost = cost;
            Margin = margin ?? throw new ArgumentNullException(nameof(margin));
            RewardAccount = rewardAccount;
            Owners = owners.Distinct().ToList().AsReadOnly();
            Relays = relays.ToList().AsReadOnly();
            if (Owners.Any(x => x.Length != 28)) throw new ArgumentException("Owners require 28-byte hashes.", nameof(owners));
            if (Relays.Any(x => x == null)) throw new ArgumentException("Expected non-null relays.", nameof(relays));
            Metadata = metadata;
        }

        internal static string CheckText(string value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (Anchor.StrictUtf8.GetByteCount(value) > 128) throw new ArgumentException("DNS names and URLs allow at most 128 UTF-8 bytes.", nameof(value));
            return value;
        }

        public bool Equals(PoolParameters? other) => other != null && Operator == other.Operator &&
            VrfKeyHash == other.VrfKeyHash && Pledge == other.Pledge && Cost == other.Cost &&
            Margin == other.Margin && RewardAccount == other.RewardAccount && Metadata == other.Metadata &&
            Owners.SequenceEqual(other.Owners) && Relays.SequenceEqual(other.Relays);

        public override int GetHashCode() => (Operator, VrfKeyHash, Pledge, Cost, Margin, RewardAccount, Metadata).GetHashCode();
    }
}
