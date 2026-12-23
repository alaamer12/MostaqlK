using MostaqlK.Core.Environment;
using MostaqlK.TestSupport.Generators;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Mode matrix, parser aliases, capability table, strict validation, and
/// loopback rules for the shared environment SSOT
/// (<c>packages/MostaqlK.Foundation/Core/Environment/</c>). Ambient-context
/// assertions restore Production afterwards so parallel suites never observe
/// a flipped mode.
/// </summary>
public sealed class EnvironmentModuleTests
{
    [Theory]
    [InlineData("dev", EnvironmentMode.Development)]
    [InlineData("development", EnvironmentMode.Development)]
    [InlineData("local", EnvironmentMode.Development)]
    [InlineData("DEV", EnvironmentMode.Development)]
    [InlineData(" test ", EnvironmentMode.Test)]
    [InlineData("staging", EnvironmentMode.Staging)]
    [InlineData("stage", EnvironmentMode.Staging)]
    [InlineData("prod", EnvironmentMode.Production)]
    [InlineData("production", EnvironmentMode.Production)]
    public void Mode_parser_accepts_aliases_at_the_boundary(string raw, EnvironmentMode expected)
    {
        Assert.True(EnvironmentModeParser.TryParse(raw, out var mode));
        Assert.Equal(expected, mode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("qa")]
    [InlineData("production-like")]
    public void Mode_parser_rejects_unset_empty_and_unknown_values(string? raw)
    {
        Assert.False(EnvironmentModeParser.TryParse(raw, out _));
    }

    [Fact]
    public void Mode_toolchain_mappings_keep_staging_on_production_behavior()
    {
        Assert.Equal("dev", EnvironmentModeParser.ToCanonicalName(EnvironmentMode.Development));
        Assert.Equal("test", EnvironmentModeParser.ToCanonicalName(EnvironmentMode.Test));
        Assert.Equal("staging", EnvironmentModeParser.ToCanonicalName(EnvironmentMode.Staging));
        Assert.Equal("production", EnvironmentModeParser.ToCanonicalName(EnvironmentMode.Production));

        Assert.Equal("Development", EnvironmentModeParser.ToDotNetEnvironmentName(EnvironmentMode.Test));
        Assert.Equal("Staging", EnvironmentModeParser.ToDotNetEnvironmentName(EnvironmentMode.Staging));

        // Node vocabulary has no staging: staging maps to production behavior.
        Assert.Equal("production", EnvironmentModeParser.ToNodeEnvironmentName(EnvironmentMode.Staging));
        Assert.Equal("production", EnvironmentModeParser.ToNodeEnvironmentName(EnvironmentMode.Production));
        Assert.Equal("development", EnvironmentModeParser.ToNodeEnvironmentName(EnvironmentMode.Development));
    }

    [Theory]
    //            prodBeh devShort testMocks seeded rateLimit errDebug wildCors loopback secure
    [InlineData(EnvironmentMode.Development, false, true, true, true, false, true, true, true, false)]
    [InlineData(EnvironmentMode.Test, false, true, true, true, false, true, true, true, false)]
    [InlineData(EnvironmentMode.Staging, true, false, false, true, true, false, false, false, true)]
    [InlineData(EnvironmentMode.Production, true, false, false, false, true, false, false, false, true)]
    public void Capability_matrix_matches_the_recorded_mode_decisions(
        EnvironmentMode mode,
        bool prodBeh, bool devShort, bool testMocks, bool seeded,
        bool rateLimit, bool errDebug, bool wildCors, bool loopback, bool secure)
    {
        var c = EnvironmentCapabilities.For(mode);
        Assert.Equal(prodBeh, c.IsProductionBehavior);
        Assert.Equal(devShort, c.CanUseDevShortcuts);
        Assert.Equal(testMocks, c.CanUseTestMocks);
        Assert.Equal(seeded, c.CanUseLocalSeededData);
        Assert.Equal(rateLimit, c.ShouldRateLimitAuth);
        Assert.Equal(errDebug, c.ShouldExposeErrorDebug);
        Assert.Equal(wildCors, c.AllowLoopbackWildcardCors);
        Assert.Equal(loopback, c.AllowLoopbackOrigins);
        Assert.Equal(secure, c.UseSecureCookies);
    }

    [Fact]
    public void Validator_reports_missing_required_variable_by_name_never_by_value()
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [EnvironmentVariableNames.TelegramBotToken] = null,
            [EnvironmentVariableNames.TelegramApiKey] = "super-secret-value-123",
        };

        var violations = EnvironmentValidator.Validate(values, EnvironmentMode.Production, "telegram");

        var missing = Assert.Single(violations, v => string.Equals(v.Code, EnvironmentViolationCodes.MissingVariable, StringComparison.Ordinal));
        Assert.Contains(EnvironmentVariableNames.TelegramBotToken, missing.Message);
        Assert.DoesNotContain("super-secret-value-123", missing.Message);
    }

    [Fact]
    public void Validator_treats_empty_and_whitespace_as_missing()
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [EnvironmentVariableNames.TelegramBotToken] = "   ",
            [EnvironmentVariableNames.TelegramApiKey] = "k",
        };

        var violations = EnvironmentValidator.Validate(values, EnvironmentMode.Development, "telegram");
        Assert.Contains(violations, v => string.Equals(v.Code, EnvironmentViolationCodes.MissingVariable, StringComparison.Ordinal)
            && v.Message.Contains(EnvironmentVariableNames.TelegramBotToken));
    }

    [Fact]
    public void Validator_forbids_loopback_upstream_in_production_but_not_dev()
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [EnvironmentVariableNames.TelegramBotToken] = "tok",
            [EnvironmentVariableNames.TelegramApiKey] = "key",
            [EnvironmentVariableNames.TelegramPlatformApiUrl] = LoopbackUrlGenerator.Localhost5000,
        };

        var prod = EnvironmentValidator.Validate(values, EnvironmentMode.Production, "telegram");
        Assert.Contains(prod, v => string.Equals(v.Code, EnvironmentViolationCodes.ForbiddenInMode, StringComparison.Ordinal)
            && v.Message.Contains(EnvironmentVariableNames.TelegramPlatformApiUrl));

        var dev = EnvironmentValidator.Validate(values, EnvironmentMode.Development, "telegram");
        Assert.DoesNotContain(dev, v => string.Equals(v.Code, EnvironmentViolationCodes.ForbiddenInMode, StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_ignores_variables_owned_by_other_surfaces()
    {
        // MOSTAQLK_TG_BOT_TOKEN is required for telegram; validating the admin
        // surface must not demand it.
        var violations = EnvironmentValidator.Validate(
            new Dictionary<string, string?>(StringComparer.Ordinal), EnvironmentMode.Production, "admin");
        Assert.DoesNotContain(violations, v => v.Message.Contains("MOSTAQLK_TG_"));
    }

    [Theory]
    [InlineData(LoopbackUrlGenerator.Localhost5000, true)]
    [InlineData(LoopbackUrlGenerator.LoopbackV4, true)]
    [InlineData(LoopbackUrlGenerator.LoopbackV6, true)]
    [InlineData(LoopbackUrlGenerator.Remote, false)]
    [InlineData("not-a-url", false)]
    [InlineData(null, false)]
    public void Loopback_url_detection_covers_ipv4_ipv6_and_names(string? url, bool expected)
    {
        Assert.Equal(expected, EnvironmentLoopback.IsLoopbackUrl(url));
    }

    [Fact]
    public void Align_loopback_prefers_the_requested_spelling()
    {
        Assert.Equal(LoopbackUrlGenerator.LocalhostWithPath,
            EnvironmentLoopback.AlignLoopback(LoopbackUrlGenerator.LoopbackV4WithPath));
        Assert.Equal(LoopbackUrlGenerator.LoopbackV4WithPath,
            EnvironmentLoopback.AlignLoopback(LoopbackUrlGenerator.LocalhostWithPath, "127.0.0.1"));
    }

    [Fact]
    public void Ambient_context_defaults_to_production_and_restores_safely()
    {
        try
        {
            EnvironmentContext.ResetForTests();
            Assert.Equal(EnvironmentMode.Production, EnvironmentContext.Mode);
            Assert.False(EnvironmentShorthands.CanUseDevShortcuts());
            Assert.False(EnvironmentShorthands.CanUseTestMocks());
            Assert.False(EnvironmentShorthands.CanUseLocalSeededData());
            Assert.True(EnvironmentShorthands.ShouldRateLimitAuth());

            EnvironmentContext.Use(EnvironmentMode.Development);
            Assert.True(EnvironmentShorthands.CanUseDevShortcuts());
            Assert.True(EnvironmentShorthands.CanUseTestMocks());
            Assert.True(EnvironmentShorthands.CanUseLocalSeededData());
            Assert.False(EnvironmentShorthands.ShouldRateLimitAuth());
        }
        finally
        {
            EnvironmentContext.ResetForTests();
        }
    }
}
