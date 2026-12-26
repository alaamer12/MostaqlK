using Microsoft.Extensions.Logging;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Telegram.Core;
using MostaqlK.Telegram.FeatureFlags;
using MostaqlK.Telegram.Ports;
using MostaqlK.Types.Brands;

namespace MostaqlK.Telegram.Application;

/// <summary>
/// Registers the bot's slash-command menu with Telegram (<c>setMyCommands</c>) at
/// startup — once per language scope so each locale sees localized descriptions.
/// The default scope (null language code) serves English as the fallback for
/// every locale without a dedicated scope. Names come from
/// <see cref="TelegramBotCommands.Catalog"/> and descriptions from the copy packs,
/// so the menu can never drift from what <see cref="TelegramBotCommands.Parse"/>
/// accepts. Failures are logged per scope and never abort startup — the menu is
/// cosmetic; commands keep working without it.
/// </summary>
public sealed class CommandMenuRegistrar(
    ITelegramTransport transport,
    IFeatureFlagEvaluator flags,
    ILogger<CommandMenuRegistrar> logger)
{
    /// <summary>Language scopes to register, in order: default fallback, then each supported locale.</summary>
    private static readonly (string? LanguageCode, LanguageTag Language)[] Scopes =
    [
        (null, LanguageTag.English),
        (TelegramLanguages.WireValue(LanguageTag.Arabic), LanguageTag.Arabic),
        (TelegramLanguages.WireValue(LanguageTag.English), LanguageTag.English),
    ];

    public async Task RegisterAsync(CancellationToken cancellationToken)
    {
        foreach (var (languageCode, language) in Scopes)
        {
            var copy = BuiltInTelegramCopyPacks.Resolve(language);
            // /filter is flag-gated: never advertise a command the parser maps to Unknown.
            var savedQueriesOn = flags.IsEnabled(TelegramFlags.RelTelegramSavedQueries).Value;
            var specs = TelegramBotCommands.Catalog
                .Where(info => savedQueriesOn || info.Command != TelegramBotCommand.Filter)
                .Select(info => new BotCommandSpec(info.WireName, copy.CommandDescription(info.Command)))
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
