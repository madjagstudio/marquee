namespace Marquee.Providers.Hardware.Tests;

public class GpuDriverVersionsTests
{
    [Fact]
    public void Normalization_keeps_Windows_versions_and_matches_identity_not_name()
    {
        var result = GpuDriverVersions.Normalize([
            new(" adapter-b ", "Same GPU", " 32.0.23034.4 "),
            new("adapter-a", "Same GPU", "1"),
            new("ADAPTER-A", "Duplicate", "1"),
        ]);

        Assert.Equal(2, result.Count);
        Assert.Equal("adapter-a", result[0].AdapterId);
        Assert.Equal("adapter-b", result[1].AdapterId);
        Assert.Equal("32.0.23034.4", result[1].Version);
    }

    [Fact]
    public void Missing_identity_or_version_is_ignored_but_a_name_is_optional()
    {
        var result = GpuDriverVersions.Normalize([
            new(null, "GPU", "1"), new(" ", "GPU", "1"),
            new("a", "GPU", null), new("b", "GPU", " \t"),
            new("c", null, "2"),
        ]);

        Assert.Equal(new GpuDriverVersion("c", "", "2"), Assert.Single(result));
    }

    [Fact]
    public void Contradictory_versions_discard_only_that_adapter_regardless_of_row_order()
    {
        GpuDriverVersions.Row[] rows = [
            new("a", "GPU", "1"), new(" A ", "GPU", "2"),
            new("a", "GPU", "1"), new("b", "GPU", "9"),
        ];

        Assert.Equal(new GpuDriverVersion("b", "GPU", "9"), Assert.Single(GpuDriverVersions.Normalize(rows)));
        Assert.Equal(GpuDriverVersions.Normalize(rows), GpuDriverVersions.Normalize(rows.Reverse()));
        Assert.Empty(GpuDriverVersions.Normalize([]));
    }
}
