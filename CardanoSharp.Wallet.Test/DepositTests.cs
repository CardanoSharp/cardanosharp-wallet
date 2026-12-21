using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardanoSharp.Wallet.Cbor;
using CardanoSharp.Wallet.Models.Keys;
using CardanoSharp.Wallet.Models.Ledger;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CardanoSharp.Wallet.Test;

public partial class CompletionTests
{
    private static readonly Credential StakeKey = new Credential.KeyHash(Repeat(1, 28));

    [Fact]
    public void RecordedRefundOverridesCurrentDeposit()
    {
        var ctx = new CompletionContext(Parameters, Context.Resolved,
            stakeDeposits: new Dictionary<Credential, ulong> { [StakeKey] = 3_000_000 });
        var tx = Payment().DeregisterStake(StakeKey).Complete(ctx);
        Assert.Equal(new Certificate.Deregistration(StakeKey, 3_000_000), tx.Body.Value.Certificates.Single().Value);
        Assert.Equal(13_000_000UL, tx.Body.Value.Fee + tx.Body.Value.Outputs.Single().Value.Coin);
        AssertSizedFor(tx, ctx, 2);
    }

    [Theory]
    [InlineData("stake", 2_000_000)]
    [InlineData("legacy", 2_000_000)]
    [InlineData("stakePool", 2_000_000)]
    [InlineData("vote", 2_000_000)]
    [InlineData("both", 2_000_000)]
    [InlineData("drep", 500_000_000)]
    [InlineData("lifecycle", 0)]
    [InlineData("pool", 500_000_000)]
    [InlineData("knownPool", 500_000_000)]
    [InlineData("known", 2_000_000)]
    public void CertificateBalanceMatchesReference(string name, int net)
    {
        var row = JObject.Parse(File.ReadAllText(Fixture("deposits.json")))[name];
        var bytes = Convert.FromHexString((string)row["body"]);
        var reference = TransactionBody.FromBytes(bytes);
        Assert.Equal(bytes, reference.ToBytes());
        Assert.Equal((string)row["id"], new Transaction(reference, new TransactionWitnessSet().ToRaw()).Id.ToString());
        var certs = reference.Value.Certificates.Select(x => x.Value).ToArray();
        var builder = Payment().SetFee(1_000_000);
        var key = new Credential.KeyHash(new Bytes(System.Text.Encoding.ASCII.GetBytes("1".PadLeft(28, '0'))));
        switch (name)
        {
            case "stake": builder.RegisterStake(key); break;
            case "legacy": builder.RegisterStakeLegacy(key); break;
            case "stakePool": builder.RegisterStakeAndDelegate(key, ((Certificate.StakeRegistrationDelegation)certs[0]).Pool); break;
            case "vote": builder.RegisterVoteAndDelegate(key, new DRep.AlwaysAbstain()); break;
            case "both":
                var combined = (Certificate.StakeVoteRegistrationDelegation)certs[0];
                builder.RegisterStakeAndVote(key, combined.Pool, combined.DRep); break;
            case "known": builder.RegisterStake(((Certificate.Registration)certs[0]).Credential, 2_000_000); break;
            case "knownPool":
            case "pool": builder.RegisterPool(((Certificate.PoolRegistration)certs[0]).Parameters); break;
            default:
                var reg = (Certificate.DRepRegistration)certs[0];
                builder.RegisterDRep(reg.Credential, anchor: reg.Anchor);
                if (name == "lifecycle") builder.UpdateDRep(reg.Credential).DeregisterDRep(reg.Credential, 500_000_000);
                break;
        }
        var funds = new[] { new Utxo(Input, new TransactionOutput(AddressAt(2), 600_000_000)) };
        var ctx = new CompletionContext(Parameters, funds, registeredPools: Array.Empty<Bytes>());
        var tx = builder.Complete(ctx);
        Assert.Equal(certs, tx.Body.Value.Certificates.Select(x => x.Value));
        Assert.Equal(600_000_000UL, tx.Body.Value.Outputs.Single().Value.Coin + tx.Body.Value.Fee + (ulong)net);
        Assert.Equal(bytes, tx.Body.ToBytes());
        Assert.Equal(net, (int)row["deposit"] - (int)row["refund"]);
        if (row["keys"] != null)
        {
            var signed = row["keys"].Aggregate(tx, (current, key) => current.Sign(PrivateKey.FromHex((string)key)));
            Assert.Equal(Convert.FromHexString((string)row["signed"]), signed.ToBytes());
        }
    }

    [Fact]
    public void RefundAndDepositConflictsFailBeforeBalancing()
    {
        var state = new Dictionary<Credential, ulong> { [StakeKey] = 3_000_000 };
        var ctx = new CompletionContext(Parameters, Context.Resolved, stakeDeposits: state, dRepDeposits: state);
        void Reject(TransactionBuilder builder, CompletionContext context, string reason) =>
            Assert.Contains(reason, Assert.Throws<InvalidOperationException>(() => builder.Complete(context)).Message,
                StringComparison.OrdinalIgnoreCase);
        Reject(Payment().RegisterStake(StakeKey, 1), Context, "deposit");
        Reject(Payment().RegisterDRep(StakeKey, 2), Context, "deposit");
        Reject(Payment().RegisterDRep(StakeKey), Context, "ADA");
        Reject(Payment().RegisterStake(StakeKey), ctx, "already");
        Reject(Payment().DeregisterStake(StakeKey, 2_000_000), ctx, "refund");
        Reject(Payment().DeregisterDRep(StakeKey, 1), ctx, "refund");
        Reject(Payment().DeregisterStake(StakeKey), Context, "recorded");
        Reject(Payment().DeregisterDRep(StakeKey, 3_000_000), Context, "recorded");
        Reject(Payment().RegisterStake(StakeKey).RegisterStake(StakeKey), Context, "duplicate");
        var tx = Payment().DeregisterStakeLegacy(StakeKey).DeregisterDRep(StakeKey).Complete(ctx);
        Assert.Equal(16_000_000UL, tx.Body.Value.Fee + tx.Body.Value.Outputs.Single().Value.Coin);
        AssertSizedFor(tx, ctx, 2);
    }

    [Fact]
    public void TxRegisterStakeChargesOnlyNewPools()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fees", "vectors.json");
        var row = JObject.Parse(File.ReadAllText(file))["historical"].Single(x => (string)x["name"] == "tx_register_stake");
        var original = Transaction.FromBytes(Convert.FromHexString((string)row["hex"]));
        Assert.Equal((string)row["hash"], original.Value.Id.ToString());
        var cert = original.Value.Body.Value.Certificates.Single();
        var pool = Assert.IsType<Certificate.PoolRegistration>(cert.Value).Parameters;
        var builder = Payment().AddCertificate(cert.Value);
        Assert.Contains("pool", Assert.Throws<InvalidOperationException>(() => builder.Complete(Context)).Message);
        var ctx = new CompletionContext(Parameters, Context.Resolved, registeredPools: new[] { pool.Operator });
        var existing = builder.Complete(ctx);
        Assert.Equal(10_000_000UL, existing.Body.Value.Outputs.Single().Value.Coin + existing.Body.Value.Fee);
        AssertSizedFor(existing, ctx, 3);
        var wallet = new[] { new Utxo(new TransactionInput(Repeat(3,32),0), new TransactionOutput(AddressAt(2), 500_000_000)) };
        var fresh = builder.Complete(new CompletionContext(Parameters, Context.Resolved, wallet, registeredPools: Array.Empty<Bytes>()));
        Assert.Equal(2, fresh.Body.Value.Inputs.Count);
        Assert.Equal(cert.ToBytes(), fresh.Body.Value.Certificates.Single().ToBytes());
        Assert.Equal(10_000_000UL, fresh.Body.Value.Outputs.Single().Value.Coin + fresh.Body.Value.Fee);
    }

    [Theory]
    [InlineData("stake")]
    [InlineData("committee")]
    [InlineData("pool")]
    public void CompletePinnedCertificateVectors(string group)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Certificates", "execution.json");
        var row = JObject.Parse(File.ReadAllText(file))["bodies"][group];
        var original = TransactionBody.FromBytes(Convert.FromHexString((string)row["body"]));
        Assert.Equal((string)row["hash"], new Transaction(original, new TransactionWitnessSet().ToRaw()).Id.ToString());
        var p = Parameters;
        var config = new ProtocolParameters(p.Version, p.Fees, p.CostModels, p.CoinsPerUtxoByte,
            p.MaxTxSize, p.MaxValueSize, p.MaxTxExUnits, 150, 3, 100, 100, 100, 1);
        foreach (var item in original.Value.Certificates)
        {
            var builder = Payment().AddCertificate(item.Value);
            if (item.Value is Certificate.CommitteeColdResign { Cold: Credential.ScriptHash })
            {
                Assert.Throws<NotSupportedException>(() => builder.Complete(Context));
                continue;
            }
            var recorded = new Dictionary<Credential, ulong>();
            var delta = item.Value switch
            {
                Certificate.Registration or Certificate.StakeRegistration or Certificate.StakeRegistrationDelegation
                    or Certificate.VoteRegistrationDelegation or Certificate.StakeVoteRegistrationDelegation
                    or Certificate.DRepRegistration or Certificate.PoolRegistration => -100,
                Certificate.StakeDeregistration or Certificate.Deregistration or Certificate.DRepDeregistration => 100,
                _ => 0
            };
            if (item.Value is Certificate.StakeDeregistration legacy) recorded.Add(legacy.Credential, 100);
            if (item.Value is Certificate.Deregistration stake) recorded.Add(stake.Credential, 100);
            if (item.Value is Certificate.DRepDeregistration rep) recorded.Add(rep.Credential, 100);
            var ctx = new CompletionContext(config, Context.Resolved, stakeDeposits: recorded,
                dRepDeposits: recorded, registeredPools: Array.Empty<Bytes>());
            var tx = builder.Complete(ctx);
            Assert.Equal(item.ToBytes(), tx.Body.Value.Certificates.Single().ToBytes());
            Assert.Equal((ulong)(10_000_000 + delta), tx.Body.Value.Outputs.Single().Value.Coin + tx.Body.Value.Fee);
            Assert.Single(tx.Sign(PrivateKey.FromHex((string)Data["signingKey"])).WitnessSet.Value.VKeyWitnesses);
        }
    }

}
