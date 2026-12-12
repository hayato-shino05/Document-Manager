using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Data.Services;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// 実エンジンの中間 tier（name + size）を検証し、テストダブルのスタブが
/// どの tier でも production からずれないことを保証する。
/// </summary>
public sealed class DuplicateReviewTierContractTests : DatabaseTestBase
{
    private readonly DuplicateReviewService _service = null!;

    public DuplicateReviewTierContractTests()
    {
        _service = new DuplicateReviewService(Db, new LocalizationService());
    }

    [Fact]
    public void DetectDuplicates_SameNameAndSize_GroupsWithMiddleTierReason()
    {
        var doc1 = new StudyDocument { Id = 1, Name = "Lecture", FilePath = @"C:\docs\a.pdf", FileSize = 12.5 };
        var doc2 = new StudyDocument { Id = 2, Name = "lecture", FilePath = @"C:\docs\b.pdf", FileSize = 12.5 };
        var doc3 = new StudyDocument { Id = 3, Name = "Lecture", FilePath = @"C:\docs\c.pdf", FileSize = 99 };

        var groups = _service.DetectDuplicates([doc1, doc2, doc3]);

        var group = Assert.Single(groups);
        Assert.Equal(DuplicateMatchReason.SameNameAndSize, group.Reason);
        Assert.Equal(2, group.Candidates.Count);
        Assert.Contains(group.Candidates, d => d.Id == 1);
        Assert.Contains(group.Candidates, d => d.Id == 2);
        Assert.Contains("2", group.MatchDescription);
    }

    [Fact]
    public void DetectDuplicates_NameAndSize_LeavesZeroSizeDocumentsToTheNameTier()
    {
        var doc1 = new StudyDocument { Id = 1, Name = "Plan", FilePath = @"C:\docs\a.pdf", FileSize = 0 };
        var doc2 = new StudyDocument { Id = 2, Name = "Plan", FilePath = @"C:\docs\b.pdf", FileSize = 0 };

        var groups = _service.DetectDuplicates([doc1, doc2]);

        var group = Assert.Single(groups);
        Assert.Equal(DuplicateMatchReason.ExactName, group.Reason);
    }

    [Fact]
    public void StubDuplicateReviewService_MatchesProductionAcrossAllThreeTiers()
    {
        var stub = new StubDuplicateReviewService();
        var scenarios = new (string Label, StudyDocument[] Documents)[]
        {
            ("path", [
                new StudyDocument { Id = 1, Name = "A", FilePath = @"C:\docs\same.pdf" },
                new StudyDocument { Id = 2, Name = "B", FilePath = @"C:\docs\same.pdf" }]),
            ("namesize", [
                new StudyDocument { Id = 3, Name = "Lecture", FilePath = @"C:\docs\a.pdf", FileSize = 4.5 },
                new StudyDocument { Id = 4, Name = "Lecture", FilePath = @"C:\docs\b.pdf", FileSize = 4.5 }]),
            ("name", [
                new StudyDocument { Id = 5, Name = "Plan", FilePath = @"C:\docs\a.pdf", FileSize = 0 },
                new StudyDocument { Id = 6, Name = "Plan", FilePath = @"C:\docs\b.pdf", FileSize = 0 }])
        };

        foreach (var (label, documents) in scenarios)
        {
            var production = Assert.Single(_service.DetectDuplicates(documents));
            var fromStub = Assert.Single(stub.DetectDuplicates(documents));
            Assert.True(production.Reason == fromStub.Reason,
                $"{label}: production={production.Reason}, stub={fromStub.Reason}");
        }
    }
}
