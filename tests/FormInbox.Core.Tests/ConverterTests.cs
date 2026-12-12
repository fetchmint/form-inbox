using FormInbox.Core.Engine;
using FormInbox.Core.Rules;

namespace FormInbox.Core.Tests;

public class ConverterTests
{
    private readonly FakeOrg _org = new();

    private Guid AddSubmission(int status = SubmissionStatus.New)
    {
        var input = Rules.KayakSubmission();
        _org.Submissions[input.Id] = new StoredSubmission
        {
            Id = input.Id, Status = status, RowVersion = "1", WebFormId = Guid.NewGuid(), Locale = "nl-BE",
            Source = SubmissionSource.Direct, PayloadJson = input.Payload.ToJson(),
        };
        _org.Rules.Add(Rules.Row(Rules.Kayak()));
        return input.Id;
    }

    [Fact]
    public void Converts_once_and_a_second_call_changes_nothing()
    {
        var id = AddSubmission();
        var converter = new SubmissionConverter(_org, _org);
        var user = Guid.NewGuid();

        var first = converter.Convert(id, null, manual: false, user, DateTime.UtcNow);
        var second = converter.Convert(id, null, manual: true, user, DateTime.UtcNow);

        Assert.Equal(SubmissionStatus.Converted, first.Status);
        Assert.Equal("Created contact Jan Peeters and created kayak rental Peeters; attachments are being copied.", first.Outcome);
        Assert.Equal(user, first.ConvertedBy);
        Assert.NotNull(first.ContactId);
        Assert.False(second.Changed);
        Assert.Equal(SubmissionStatus.Converted, second.Status);
        Assert.Equal(2, _org.Created.Count);
    }

    [Theory]
    [InlineData(AlsoMatch.Phone, "phone")]
    [InlineData(AlsoMatch.LastName, "last_name")]
    public void Missing_second_match_field_leaves_the_booking_for_review(string alsoMatch, string field)
    {
        var id = AddSubmission();
        _org.AddContact("jan@example.be", "Jan", "Peeters", phone: "123");
        var rule = Rules.Kayak();
        rule.Contact!.AlsoMatch = alsoMatch;
        rule.Contact.PhoneField = "phone";
        _org.Rules[0] = Rules.Row(rule);
        _org.Submissions[id].PayloadJson = Rules.KayakSubmission(f => f[field] = ["  "]).Payload.ToJson();

        var result = new SubmissionConverter(_org, _org).Convert(id, null, false, Guid.NewGuid(), DateTime.UtcNow);

        Assert.Equal(SubmissionStatus.NeedsAttention, result.Status);
        Assert.Contains(field, result.Outcome);
        Assert.Null(result.ContactId);
        Assert.Empty(_org.Created);
    }

    [Fact]
    public void Losing_the_claim_writes_nothing()
    {
        var id = AddSubmission();
        var stale = new StoredSubmission { Id = id, Status = SubmissionStatus.New, RowVersion = "0" };
        var store = new StaleStore(_org, stale);

        Assert.Throws<InvalidOperationException>(() => new SubmissionConverter(_org, store).Convert(id, null, false, Guid.NewGuid(), DateTime.UtcNow));
        Assert.Empty(_org.Created);
    }

    [Theory]
    [InlineData(SubmissionStatus.Receiving)]
    [InlineData(SubmissionStatus.Spam)]
    [InlineData(SubmissionStatus.Converted)]
    public void Only_new_needs_attention_and_failed_can_be_claimed(int status)
    {
        var id = AddSubmission(status);
        var result = new SubmissionConverter(_org, _org).Convert(id, null, true, Guid.NewGuid(), DateTime.UtcNow);
        Assert.False(result.Changed);
        Assert.Empty(_org.Created);
    }

    [Fact]
    public void A_write_failure_propagates_so_the_transaction_rolls_back()
    {
        var id = AddSubmission();
        _org.FailCreate = table => table == "kyk_kayakrental" ? new InvalidOperationException("refused") : null;

        Assert.Throws<InvalidOperationException>(() => new SubmissionConverter(_org, _org).Convert(id, null, false, Guid.NewGuid(), DateTime.UtcNow));
        Assert.False(_org.Completed.ContainsKey(id));
    }

    private sealed class StaleStore(FakeOrg org, StoredSubmission stale) : ISubmissionStore
    {
        public StoredSubmission? Load(Guid submissionId) => stale;
        public void Claim(StoredSubmission submission) => org.Claim(submission);
        public IReadOnlyList<RuleRow> LoadRules(Guid webFormId) => org.LoadRules(webFormId);
        public void Complete(Guid submissionId, ConversionResult result) => org.Complete(submissionId, result);
    }
}

public class StatusTransitionTests
{
    [Theory]
    [InlineData(SubmissionStatus.Converted, SubmissionStatus.New, false)]       // Process again on a stale form
    [InlineData(SubmissionStatus.Converted, SubmissionStatus.Spam, false)]
    [InlineData(SubmissionStatus.Failed, SubmissionStatus.Converted, false)]    // only ConvertSubmission converts
    [InlineData(SubmissionStatus.New, SubmissionStatus.Converting, false)]
    [InlineData(SubmissionStatus.Receiving, SubmissionStatus.New, true)]        // relay
    [InlineData(SubmissionStatus.New, SubmissionStatus.Failed, true)]           // async plug-in after a rollback
    [InlineData(SubmissionStatus.NeedsAttention, SubmissionStatus.New, true)]   // Process again
    [InlineData(SubmissionStatus.Spam, SubmissionStatus.New, true)]
    [InlineData(SubmissionStatus.New, SubmissionStatus.Spam, true)]             // Mark as spam
    public void People_and_the_relay_can_only_make_safe_changes(int from, int to, bool allowed)
    {
        Assert.Equal(allowed, SubmissionStatus.CanChange(from, to, byConverter: false));
    }

    [Fact]
    public void Only_the_converter_claims_and_finishes()
    {
        Assert.True(SubmissionStatus.CanChange(SubmissionStatus.Failed, SubmissionStatus.Converting, byConverter: true));
        Assert.True(SubmissionStatus.CanChange(SubmissionStatus.Converting, SubmissionStatus.Converted, byConverter: true));
        Assert.False(SubmissionStatus.CanChange(SubmissionStatus.Converted, SubmissionStatus.Converting, byConverter: true));
        Assert.False(SubmissionStatus.CanChange(SubmissionStatus.Spam, SubmissionStatus.Converting, byConverter: true));
    }
}
