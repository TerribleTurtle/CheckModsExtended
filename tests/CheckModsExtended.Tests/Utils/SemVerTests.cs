using CheckModsExtended.Utils;
using SemanticVersioning;

namespace CheckModsExtended.Tests.Utils;

/// <summary>
/// Tests for <see cref="SemVer"/>, the central version-parsing helper used in place of exception-driven parsing.
/// </summary>
public sealed class SemVerTests
{
    [Fact]
    public void Tryparse_returns_version_for_valid_input_standard()
    {
        var result = SemVer.TryParse("1.2.3", "test");
        Assert.True(result.IsT0);
        Assert.Equal("1.2.3", result.AsT0.ToString());
    }

    [Fact]
    public void Tryparse_returns_version_for_valid_input_minor()
    {
        var result = SemVer.TryParse("0.0.1", "test");
        Assert.True(result.IsT0);
        Assert.Equal("0.0.1", result.AsT0.ToString());
    }

    [Fact]
    public void Tryparse_returns_version_for_valid_input_prerelease()
    {
        var result = SemVer.TryParse("1.0.0-beta.1", "test");
        Assert.True(result.IsT0);
        Assert.Equal("1.0.0-beta.1", result.AsT0.ToString());
    }

    [Fact]
    public void Tryparse_returns_error_for_missing_or_invalid_input_null()
    {
        Assert.True(SemVer.TryParse(null, "test").IsT1);
    }

    [Fact]
    public void Tryparse_returns_error_for_missing_or_invalid_input_empty()
    {
        Assert.True(SemVer.TryParse("", "test").IsT1);
    }

    [Fact]
    public void Tryparse_returns_error_for_missing_or_invalid_input_whitespace()
    {
        Assert.True(SemVer.TryParse("   ", "test").IsT1);
    }

    [Fact]
    public void Tryparse_returns_error_for_missing_or_invalid_input_text()
    {
        Assert.True(SemVer.TryParse("not-a-version", "test").IsT1);
    }

    [Fact]
    public void Tryparse_returns_error_for_missing_or_invalid_input_abc()
    {
        Assert.True(SemVer.TryParse("abc", "test").IsT1);
    }

    [Fact]
    public void Satisfiesrange_evaluates_constraint_gte_true()
    {
        Assert.True(SemVer.SatisfiesRange(">=1.0.0", new SemanticVersioning.Version("1.2.3")));
    }

    [Fact]
    public void Satisfiesrange_evaluates_constraint_tilde_true()
    {
        Assert.True(SemVer.SatisfiesRange("~1.2.0", new SemanticVersioning.Version("1.2.5")));
    }

    [Fact]
    public void Satisfiesrange_evaluates_constraint_tilde_false()
    {
        Assert.False(SemVer.SatisfiesRange("~1.2.0", new SemanticVersioning.Version("1.3.0")));
    }

    [Fact]
    public void Satisfiesrange_evaluates_constraint_gte_false()
    {
        Assert.False(SemVer.SatisfiesRange(">=2.0.0", new SemanticVersioning.Version("1.9.9")));
    }

    [Fact]
    public void Satisfiesrange_evaluates_prerelease_version_against_release_constraint()
    {
        var prerelease = new SemanticVersioning.Version("4.1.0-rc1");
        Assert.True(SemVer.SatisfiesRange("~4.1.0", prerelease));
        Assert.False(SemVer.SatisfiesRange("~4.0.0", prerelease));
    }

    [Fact]
    public void Satisfiesrange_with_parsed_range_evaluates_prerelease_version()
    {
        var prerelease = new SemanticVersioning.Version("4.1.0-rc1");
        var matchingRange = SemanticVersioning.Range.Parse("~4.1.0");
        var nonMatchingRange = SemanticVersioning.Range.Parse("~4.0.0");
        Assert.True(SemVer.SatisfiesRange(matchingRange, prerelease));
        Assert.False(SemVer.SatisfiesRange(nonMatchingRange, prerelease));
    }

    [Fact]
    public void Satisfiesrange_returns_false_for_missing_constraint_null()
    {
        Assert.False(SemVer.SatisfiesRange((string?)null, new SemanticVersioning.Version("1.0.0")));
    }

    [Fact]
    public void Satisfiesrange_returns_false_for_missing_constraint_empty()
    {
        Assert.False(SemVer.SatisfiesRange("", new SemanticVersioning.Version("1.0.0")));
    }

    [Fact]
    public void Satisfiesrange_returns_false_for_invalid_constraint_text()
    {
        Assert.False(SemVer.SatisfiesRange("not-a-version", new SemanticVersioning.Version("1.0.0")));
    }

    [Fact]
    public void Normalizeforapiquery_returns_empty_string_for_null_or_whitespace()
    {
        Assert.Equal(string.Empty, SemVer.NormalizeForApiQuery(null));
        Assert.Equal(string.Empty, SemVer.NormalizeForApiQuery(""));
        Assert.Equal(string.Empty, SemVer.NormalizeForApiQuery("   "));
    }

    [Fact]
    public void Normalizeforapiquery_normalizes_two_part_version()
    {
        Assert.Equal("1.0.0", SemVer.NormalizeForApiQuery("1.0"));
        Assert.Equal("2.5.0", SemVer.NormalizeForApiQuery("v2.5"));
    }

    [Fact]
    public void Normalizeforapiquery_normalizes_four_part_version()
    {
        Assert.Equal("1.0.4", SemVer.NormalizeForApiQuery("1.0.4.0"));
        Assert.Equal("1.0.4", SemVer.NormalizeForApiQuery("1.0.4.1"));
        Assert.Equal("2.1.0", SemVer.NormalizeForApiQuery("v2.1.0.0"));
    }

    [Fact]
    public void Normalizeforapiquery_preserves_valid_semver()
    {
        Assert.Equal("1.2.3", SemVer.NormalizeForApiQuery("1.2.3"));
        Assert.Equal("1.2.3", SemVer.NormalizeForApiQuery("v1.2.3"));
        Assert.Equal("1.0.0-beta.1", SemVer.NormalizeForApiQuery("1.0.0-beta.1"));
    }

    [Fact]
    public void Normalizeforapiquery_normalizes_single_integer_version()
    {
        Assert.Equal("1.0.0", SemVer.NormalizeForApiQuery("1"));
        Assert.Equal("2.0.0", SemVer.NormalizeForApiQuery("v2"));
    }

    [Fact]
    public void Parseordefault_parses_two_part_four_part_v_prefixed_and_single_integer_versions()
    {
        Assert.Equal(new SemanticVersioning.Version(1, 2, 0), SemVer.ParseOrDefault("1.2"));
        Assert.Equal(new SemanticVersioning.Version(1, 0, 4), SemVer.ParseOrDefault("1.0.4.0"));
        Assert.Equal(new SemanticVersioning.Version(1, 2, 3), SemVer.ParseOrDefault("v1.2.3"));
        Assert.Equal(new SemanticVersioning.Version(2, 0, 0), SemVer.ParseOrDefault("2"));
        Assert.Equal(new SemanticVersioning.Version(3, 0, 0), SemVer.ParseOrDefault("v3"));
        Assert.Equal(new SemanticVersioning.Version(0, 0, 0), SemVer.ParseOrDefault(null));
        Assert.Equal(new SemanticVersioning.Version(0, 0, 0), SemVer.ParseOrDefault("invalid"));
    }

    [Fact]
    public void Compareversions_treats_nonzero_fourth_segment_as_newer_than_three_part()
    {
        Assert.True(SemVer.CompareVersions("1.0.4.1", "1.0.4") > 0);
        Assert.Equal(0, SemVer.CompareVersions("1.0.4.0", "1.0.4"));
        Assert.True(SemVer.CompareVersions("1.0.3.9", "1.0.4") < 0);
    }

    [Fact]
    public void Areversionsequivalent_handles_surrounding_whitespace_and_single_integer_parity()
    {
        Assert.True(SemVer.AreVersionsEquivalent(" v1.0.0 ", "1.0.0"));
        Assert.True(SemVer.AreVersionsEquivalent(" 1.2.3 ", "1.2.3"));
        Assert.True(SemVer.AreVersionsEquivalent("1", "1.0.0"));
        Assert.True(SemVer.AreVersionsEquivalent(" v2 ", "2.0.0"));
        Assert.False(SemVer.AreVersionsEquivalent("1.0.0.1", "1.0.0.2"));
    }
}
