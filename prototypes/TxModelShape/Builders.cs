namespace TxModelShape;

// Keeps v5's fluent builder style (Create / AddX / SetX / Build) over the immutable model.
// ToBuilder() seeds a builder from a decoded value; Build() returns a value with no original
// bytes, so the edited body is re-encoded and the untouched parts keep theirs.
public sealed class TransactionBodyBuilder
{
    private TransactionBody _body;
    private readonly List<TransactionInput> _inputs;
    private readonly List<TransactionOutput> _outputs;
    private readonly List<Certificate> _certs;
    private readonly List<ProposalProcedure> _proposals;
    private readonly Dictionary<Voter, Dictionary<GovActionId, VotingProcedure>> _votes;

    public static TransactionBodyBuilder Create => new(new TransactionBody());

    internal TransactionBodyBuilder(TransactionBody seed)
    {
        _body = seed;
        _inputs = [.. seed.Inputs];
        _outputs = [.. seed.Outputs];
        _certs = [.. seed.Certificates ?? []];
        _proposals = [.. seed.ProposalProcedures ?? []];
        _votes = seed.VotingProcedures?.Votes.ToDictionary(v => v.Key, v => v.Value.ToDictionary(a => a.Key, a => a.Value)) ?? [];
    }

    public TransactionBodyBuilder AddInput(string txId, uint index) { _inputs.Add(new(Bytes.FromHex(txId), index)); return this; }
    public TransactionBodyBuilder AddOutput(Bytes address, ulong coin) { _outputs.Add(new(address, new Value(coin))); return this; }
    public TransactionBodyBuilder SetFee(ulong fee) { _body = _body with { Fee = fee }; return this; }
    public TransactionBodyBuilder SetTtl(ulong slot) { _body = _body with { Ttl = slot }; return this; }
    public TransactionBodyBuilder AddCertificate(Certificate cert) { _certs.Add(cert); return this; }
    public TransactionBodyBuilder AddProposal(ProposalProcedure proposal) { _proposals.Add(proposal); return this; }

    public TransactionBodyBuilder AddVote(Voter voter, GovActionId action, Vote vote, Anchor? anchor = null)
    {
        if (!_votes.TryGetValue(voter, out var byAction)) _votes[voter] = byAction = [];
        byAction[action] = new VotingProcedure(vote, anchor);
        return this;
    }

    public TransactionBody Build() => _body with
    {
        Inputs = _inputs.ToArray(),
        Outputs = _outputs.ToArray(),
        Certificates = _certs.Count == 0 ? null : _certs.ToArray(),
        ProposalProcedures = _proposals.Count == 0 ? null : _proposals.ToArray(),
        VotingProcedures = _votes.Count == 0 ? null
            : new VotingProcedures(_votes.ToDictionary(v => v.Key, v => (IReadOnlyDictionary<GovActionId, VotingProcedure>)v.Value)),
    };
}

public sealed class TransactionWitnessSetBuilder
{
    private TransactionWitnessSet _ws;
    private readonly List<VKeyWitness> _vkeys;

    internal TransactionWitnessSetBuilder(TransactionWitnessSet seed) { _ws = seed; _vkeys = [.. seed.VKeyWitnesses ?? []]; }

    public TransactionWitnessSetBuilder AddVKeyWitness(Bytes vkey, Bytes signature) { _vkeys.Add(new(vkey, signature)); return this; }

    public TransactionWitnessSet Build() => _ws with { VKeyWitnesses = _vkeys.Count == 0 ? null : _vkeys.ToArray() };
}
