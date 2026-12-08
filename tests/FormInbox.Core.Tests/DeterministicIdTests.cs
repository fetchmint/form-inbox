using FormInbox.Core;

namespace FormInbox.Core.Tests;

public class DeterministicIdTests
{
    [Fact]
    public void Matches_the_RFC_4122_dns_example()
    {
        var dns = Guid.Parse("6ba7b810-9dad-11d1-80b4-00c04fd430c8");
        Assert.Equal(Guid.Parse("2ed6657d-e927-568b-95e1-2665a8aea6a2"), DeterministicId.Create(dns, "www.example.com"));
    }

    [Fact]
    public void Submission_file_and_copy_ids_differ_and_are_stable()
    {
        var id = Guid.NewGuid();
        Assert.Equal(DeterministicId.ForSubmissionFile(id, 0), DeterministicId.ForSubmissionFile(id, 0));
        Assert.NotEqual(DeterministicId.ForSubmissionFile(id, 0), DeterministicId.ForCopiedFile(id, 0));
        Assert.NotEqual(DeterministicId.ForSubmissionFile(id, 0), DeterministicId.ForSubmissionFile(id, 1));
    }
}
