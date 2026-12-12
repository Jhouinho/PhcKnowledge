using PhcKnowledgeScanner.Abstractions.Inventory;

namespace PhcKnowledgeScanner.Tests;

public class TableIdentityTests
{
    [Fact]
    public void Qualify_and_display_preserve_dbo_short_form()
    {
        Assert.Equal("dbo.bo", TableIdentity.Qualify("dbo", "bo"));
        Assert.Equal("bo", TableIdentity.Display("dbo", "bo"));
        Assert.Equal("archive.bo", TableIdentity.Display("archive", "bo"));
    }

    [Fact]
    public void TryResolveShortName_prefers_dbo_over_homonyms()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["archive.bo"] = "archive",
            ["dbo.bo"] = "dbo"
        };

        Assert.True(TableIdentity.TryResolveShortName(map, "bo", out var value));
        Assert.Equal("dbo", value);
    }

    [Fact]
    public void TryResolveShortName_fails_when_multiple_non_dbo_homonyms()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["a.bo"] = "a",
            ["b.bo"] = "b"
        };

        Assert.False(TableIdentity.TryResolveShortName(map, "bo", out _));
    }

    [Fact]
    public void TryFromRecord_reads_schema_from_object_id()
    {
        var record = new TechnicalObjectRecord(
            "table:archive.bo",
            ObjectKind.Table,
            "bo",
            "archive",
            null,
            "test",
            null,
            null,
            DateTimeOffset.UtcNow);

        Assert.True(TableIdentity.TryFromRecord(record, out var schema, out var table));
        Assert.Equal("archive", schema);
        Assert.Equal("bo", table);
    }
}
