using MostaqlK.Core;
using MostaqlK.Telegram.Configuration;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Telegram.Tests;

/// <summary>
/// Ring 3: the environment seam against real temp .env files — parsing rules,
/// process-env precedence, boot validation, and option mapping. No host, no DB.
/// </summary>
public sealed class TelegramEnvironmentTests : IDisposable
{
    private readonly string _dir = Path.Combine(
        Path.GetTempPath(), "mostaqlk-tg-env-" + Guid.NewGuid().ToString("N"));

    public TelegramEnvironmentTests() => Directory.CreateDirectory(_dir);

    [ErrorOutcome(ErrorOutcome.Ignored, Label = "temp-dir-cleanup")]
    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string EnvFile(string contents)
    {
        var path = Path.Combine(_dir, ".env");
        File.WriteAllText(path, contents);
        return path;
    }

    private static Func<string, string?> EnvFrom(IDictionary<string, string?> values) =>
        name => values.TryGetValue(name, out var v) ? v : null;

    private static readonly Dictionary<string, string?> FullEnv =
        new(StringComparer.Ordinal)
        {
            ["MOSTAQLK_TG_BOT_TOKEN"] = "123:abc",
            ["MOSTAQLK_TG_API_KEY"] = "mk_consumer_secret",
            ["MOSTAQLK_TG_PLATFORM_API_URL"] = "https://admin.example.com",
        };

    [Fact]
    public void Load_CompleteEnv_MapsOptions()
    {
        var options = TelegramEnvironment.Load(
            PlainString.From(_dir), EnvFrom(FullEnv), EnvFile(""));

        Assert.Equal("123:abc", options.BotToken);
        Assert.Equal("mk_consumer_secret", options.ApiKey);
        Assert.Equal("https://admin.example.com", options.PlatformApiUrl);
        Assert.Equal(30, options.PollIntervalSeconds);
    }

    [Fact]
    public void Load_MissingRequired_ThrowsWithNamesOnly()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TelegramEnvironment.Load(
                PlainString.From(_dir),
                EnvFrom(new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["MOSTAQLK_TG_BOT_TOKEN"] = "123:abc",
                }),
                EnvFile("")));

        Assert.Contains("MOSTAQLK_TG_API_KEY", ex.Message);
        Assert.DoesNotContain("mk_", ex.Message); // never echoes values
    }

    [Fact]
    public void Load_DotEnvSuppliesValues_ProcessEnvWins()
    {
        var envPath = EnvFile("""
            # comment line
            MOSTAQLK_TG_BOT_TOKEN=from-file-token
            MOSTAQLK_TG_API_KEY="mk_quoted_key"
            MOSTAQLK_TG_PLATFORM_API_URL='https://file.example.com'
            MOSTAQLK_TG_FEED_FILTER=sourceId=mostaql
            """);

        // Process env overrides the file for BOT_TOKEN only.
        var process = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["MOSTAQLK_TG_BOT_TOKEN"] = "from-process-token",
        };

        var options = TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(process), envPath);

        Assert.Equal("from-process-token", options.BotToken);
        Assert.Equal("mk_quoted_key", options.ApiKey);       // quotes stripped
        Assert.Equal("https://file.example.com", options.PlatformApiUrl);
        Assert.Equal("sourceId=mostaql", options.FeedFilter);
    }

    [Fact]
    public void Load_MalformedDotEnvLine_FailsFastWithPath()
    {
        var envPath = EnvFile("""
            MOSTAQLK_TG_BOT_TOKEN=token
            MALFORMED LINE WITHOUT EQUALS
            """);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(FullEnv), envPath));

        Assert.Contains(".env", ex.Message);
        Assert.Contains("KEY=VALUE", ex.Message);
    }

    [Fact]
    public void Load_MissingDotEnvFile_StillLoadsFromProcessEnv()
    {
        var options = TelegramEnvironment.Load(
            PlainString.From(_dir),
            EnvFrom(FullEnv),
            Path.Combine(_dir, "does-not-exist.env"));

        Assert.Equal("mk_consumer_secret", options.ApiKey);
    }

    [Fact]
    public void Load_InvalidPlatformApiUrl_Throws()
    {
        var env = new Dictionary<string, string?>(FullEnv, StringComparer.Ordinal)
        {
            ["MOSTAQLK_TG_PLATFORM_API_URL"] = "not-a-url",
        };

        var ex = Assert.Throws<InvalidOperationException>(() =>
            TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(env), EnvFile("")));
        Assert.Contains("PLATFORM_API_URL", ex.Message);
    }

    [Fact]
    public void Load_Defaults_AppliedWhenUnset()
    {
        var env = new Dictionary<string, string?>(FullEnv, StringComparer.Ordinal);
        env.Remove("MOSTAQLK_TG_PLATFORM_API_URL");

        var options = TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(env), EnvFile(""));

        Assert.Equal("http://localhost:5000", options.PlatformApiUrl);
        Assert.Equal(Path.Combine(_dir, "data"), options.DataRoot);
    }

    [Fact]
    public void Load_BotApiUrl_MapsOptions()
    {
        var env = new Dictionary<string, string?>(FullEnv, StringComparer.Ordinal)
        {
            ["MOSTAQLK_TG_BOT_API_URL"] = "https://botapi.example.com",
        };

        var options = TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(env), EnvFile(""));

        Assert.Equal("https://botapi.example.com", options.BotApiUrl);
    }

    [Fact]
    public void Load_BotApiUrl_Unset_IsNull()
    {
        var options = TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(FullEnv), EnvFile(""));

        Assert.Null(options.BotApiUrl);
    }

    [Fact]
    public void Load_InvalidBotApiUrl_Throws()
    {
        var env = new Dictionary<string, string?>(FullEnv, StringComparer.Ordinal)
        {
            ["MOSTAQLK_TG_BOT_API_URL"] = "not-a-url",
        };

        var ex = Assert.Throws<InvalidOperationException>(() =>
            TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(env), EnvFile("")));
        Assert.Contains("BOT_API_URL", ex.Message);
    }

    [Fact]
    public void Load_LoopbackBotApiUrl_AllowedInDev_ForbiddenInProduction()
    {
        var devEnv = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["MOSTAQLK_ENV"] = "dev",
            ["MOSTAQLK_TG_BOT_TOKEN"] = "123:abc",
            ["MOSTAQLK_TG_API_KEY"] = "mk_consumer_secret",
            ["MOSTAQLK_TG_PLATFORM_API_URL"] = "http://localhost:5000",
            ["MOSTAQLK_TG_BOT_API_URL"] = "http://127.0.0.1:5191",
        };

        var dev = TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(devEnv), EnvFile(""));
        Assert.Equal("http://127.0.0.1:5191", dev.BotApiUrl);

        var prodEnv = new Dictionary<string, string?>(FullEnv, StringComparer.Ordinal)
        {
            ["MOSTAQLK_TG_BOT_API_URL"] = "http://127.0.0.1:5191",
        };

        // EnvironmentValidator raises ENV-004 (EnvironmentConfigException : InvalidOperationException).
        var ex = Assert.ThrowsAny<InvalidOperationException>(() =>
            TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(prodEnv), EnvFile("")));
        Assert.Contains("BOT_API_URL", ex.Message);
        Assert.Contains("loopback", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_NonPositivePollInterval_FallsBackToDefault()
    {
        var env = new Dictionary<string, string?>(FullEnv, StringComparer.Ordinal)
        {
            ["MOSTAQLK_TG_POLL_INTERVAL_SECONDS"] = "-5",
        };

        var options = TelegramEnvironment.Load(PlainString.From(_dir), EnvFrom(env), EnvFile(""));
        Assert.Equal(30, options.PollIntervalSeconds);
    }
}
