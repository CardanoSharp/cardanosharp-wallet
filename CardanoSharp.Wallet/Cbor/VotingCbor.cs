using System;
using System.Collections.Generic;
using System.Formats.Cbor;
using System.Linq;
using CardanoSharp.Wallet.Models.Governance;
using static CardanoSharp.Wallet.Cbor.GovernanceCbor;

namespace CardanoSharp.Wallet.Cbor
{
    internal static class VotingCbor
    {
        internal static VotingProcedures Read(CborReader reader)
        {
            var entries = new List<VotingProcedure>();
            var voters = new HashSet<Voter>();
            reader.ReadStartMap();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                reader.ReadStartArray();
                var tag = reader.ReadUInt64();
                var hash = TransactionBodyCodec.ReadBytes(reader, 28);
                reader.ReadEndArray();
                Voter voter = tag switch
                {
                    0 => new Voter.CommitteeHotKey(hash),
                    1 => new Voter.CommitteeHotScript(hash),
                    2 => new Voter.DRepKey(hash),
                    3 => new Voter.DRepScript(hash),
                    4 => new Voter.StakePool(hash),
                    _ => throw new FormatException("Unknown voter.")
                };
                if (!voters.Add(voter)) throw new FormatException("Duplicate voter.");
                var actions = ReadUniqueMap(reader,
                    r => ReadNullableActionId(r) ?? throw new FormatException("Expected a governance action ID."),
                    ReadVote, "voter actions");
                if (actions.Count == 0) throw new FormatException("A voter must have at least one action.");
                foreach (var action in actions)
                    entries.Add(new VotingProcedure(voter, action.Key, action.Value.Vote, action.Value.Anchor));
            }
            reader.ReadEndMap();
            return new VotingProcedures(entries.ToArray());
        }

        private static (Vote Vote, Anchor? Anchor) ReadVote(CborReader reader)
        {
            reader.ReadStartArray();
            var vote = reader.ReadUInt64();
            if (vote > 2) throw new FormatException("Expected no, yes or abstain.");
            var anchor = ReadNull(reader) ? null : ReadAnchor(reader);
            reader.ReadEndArray();
            return ((Vote)vote, anchor);
        }

        internal static void Write(CborWriter writer, VotingProcedures votes)
        {
            var groups = votes.Entries.GroupBy(entry => entry.Voter).ToList();
            writer.WriteStartMap(groups.Count);
            foreach (var group in groups)
            {
                writer.WriteStartArray(2);
                writer.WriteUInt64(group.Key.Tag);
                writer.WriteByteString(group.Key.Hash.ToArray());
                writer.WriteEndArray();
                writer.WriteStartMap(group.Count());
                foreach (var entry in group)
                {
                    WriteNullableActionId(writer, entry.Action);
                    writer.WriteStartArray(2);
                    writer.WriteUInt64((uint)entry.Vote);
                    if (entry.Anchor == null) writer.WriteNull();
                    else WriteAnchor(writer, entry.Anchor);
                    writer.WriteEndArray();
                }
                writer.WriteEndMap();
            }
            writer.WriteEndMap();
        }
    }
}
