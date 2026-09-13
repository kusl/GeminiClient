using GeminiClient.Models;
using Xunit;

namespace GeminiClient.Tests;

public sealed class GeminiModelTests
{
    [Theory]
    [InlineData("models/gemini-2.5-flash", "gemini-2.5-flash")]
    [InlineData("MODELS/gemini-2.5-flash", "gemini-2.5-flash")]
    [InlineData("gemini-2.5-flash", "gemini-2.5-flash")]
    [InlineData("  models/gemini-2.5-flash  ", "gemini-2.5-flash")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(null, "")]
    public void NormalizeIdentifier_StripsPrefix(string? input, string expected) =>
        Assert.Equal(expected, GeminiModel.NormalizeIdentifier(input));

    [Fact]
    public void GetModelIdentifier_UsesNormalizedName() =>
        Assert.Equal("gemini-2.5-pro", new GeminiModel { Name = "models/gemini-2.5-pro" }.GetModelIdentifier());

    [Fact]
    public void GetModelIdentifier_DefaultsToEmpty() =>
        Assert.Equal(string.Empty, new GeminiModel().GetModelIdentifier());
}
