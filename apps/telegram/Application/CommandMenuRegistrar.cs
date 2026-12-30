using Microsoft.Extensions.Logging;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Localization;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Registers the bot's slash-command menu with Telegram (<c>setMyCommands</c>) at
/// startup — once per language scope so each locale sees localized descriptions.
/// </summary>
public sealed class CommandMenuRegistrar(
    ITelegramTransport transport,
    ITelegramFeatureFacade flags,
    ILogger<CommandMenuRegistrar> logger)
{
    private static readonly (string? LanguageCode, LanguageTag Language)[] Scopes =
    [
        (null, LanguageTag.English),
        (TelegramLanguages.WireValue(LanguageTag.Arabic).Value, LanguageTag.Arabic),
        (TelegramLanguages.WireValue(LanguageTag.English).Value, LanguageTag.English),
    ];

    public async Task RegisterAsync(CancellationToken cancellationToken)
    {
        foreach (var (languageCode, language) in Scopes)
        {
            var copy = BuiltInTelegramCopyPacks.Resolve(language);
            var savedQueriesOn = flags.AreSavedQueriesEnabled.Value;
            var specs = TelegramBotCommands.Catalog
                .Where(info => savedQueriesOn || info.Command != TelegramBotCommand.Filter)
                .Select(info => new BotCommandSpec(info.WireName.Value, copy.CommandDescription(info.Command)))
                .ToArray();

            var result = await transport.SetMyCommandsAsync(specs, languageCode, cancellationToken);
            if (result.Success)
            {
                logger.LogInformation(
                    "Registered {Count} bot commands for scope {Scope}", specs.Length, languageCode ?? "default");
            }
            else
            {
                logger.LogWarning(
                    "setMyCommands failed for scope {Scope}: {Error}", languageCode ?? "default", result.Error?.Code.Value);
            }
        }
    }
}
