using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Design;
using MostaqlK.Features.More.Views;
using MostaqlK.Features.Chrome;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;
using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>saved.html</c> parity: <c>.sv-bar</c> back header with the saved count and a body of
/// bookmarked project cards resolved through <see cref="SavedStore"/> + <see cref="IProjectRepository"/>.
/// </summary>
public sealed class SavedPage : ContentPage
{
    private readonly VerticalStackLayout _list = new() { Spacing = 8 };
    private readonly Label _count;
    private readonly View _emptyCard;
    private readonly IProjectRepository _projects;
    private readonly SourceRegistry _registry;

    public SavedPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _projects = services.GetRequiredService<IProjectRepository>();
        _registry = services.GetRequiredService<SourceRegistry>();

        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);

        _count = new Label
        {
            Text = SavedStore.Count().ToString(),
            FontFamily = V4.FontExtraBold,
            FontSize = 11,
            TextColor = V4.Ink3,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
            MinimumWidthRequest = 24,
        };
        // .sv-count — surface-2 pill with a hairline border, not the brand badge.
        var countBadge = new Border
        {
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(9, 3),
            Content = _count,
        };
        var bar = new MobileBackBar { Title = "المحفوظات", Trailing = countBadge };

        _emptyCard = BuildEmptyCard();
        _emptyCard.IsVisible = false;
        var listScroll = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14, 12, 14, 20),
                Spacing = 8,
                Children = { _list },
            },
        };
        // .sv-body is a flex column: the .sv-empty card flexes to fill the region.
        var body = new Grid { Children = { listScroll, _emptyCard } };

        Content = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) },
            Children = { bar, body },
        };
        Grid.SetRow(body, 1);

        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var keys = SavedStore.Ids();
            _count.Text = keys.Count.ToString();
            _list.Children.Clear();
            foreach (var key in keys)
            {
                var sep = key.IndexOf(':', StringComparison.Ordinal);
                if (sep <= 0)
                {
                    continue;
                }
                var sourceText = key[..sep];
                var idText = key[(sep + 1)..];
                if (!SourceId.TryFrom(PlainString.From(sourceText), out var source)
                    || !long.TryParse(idText, out var rawId)
                    || !SiteProjectId.TryFrom(PlainLong.From(rawId), out var projectId))
                {
                    continue;
                }
                var result = await _projects.GetRecentAsync(source, PositiveInt.From(PlainInt.From(100)));
                if (!result.IsOk.Value)
                {
                    continue;
                }
                var match = result.Value.FirstOrDefault(p => p.ProjectId == projectId);
                if (match is null)
                {
                    continue;
                }
                var model = ToModel(match);
                _list.Children.Add(BuildSavedCard(match, model, sourceText, () =>
                {
                    SavedStore.Remove(sourceText, idText);
                    _ = LoadAsync();
                }));
            }
            var empty = MobileStartupNavigation.ParityState is "empty" || _list.Children.Count == 0;
            _emptyCard.IsVisible = empty;
            _list.IsVisible = !empty;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedPage.Load"), ex);
        }
    }

    /// <summary>
    /// <c>.sv-card</c> — compact bookmark row: 38px source tile, title + score pill,
    /// budget (ltr) and «client · source · time» meta lines, 34px unsave affordance.
    /// </summary>
    private View BuildSavedCard(ProjectSummary p, V4ProjectModel model, string sourceText, Action onUnsave)
    {
        var (tileGlyph, tileBg, tileFg, sourceName) = SourceTile(sourceText);
        var tile = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            BackgroundColor = tileBg,
            Content = new Label
            {
                Text = tileGlyph,
                FontFamily = V4.FontExtraBold,
                FontSize = 15,
                TextColor = tileFg,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            },
        };

        var state = p.ProjectStatus is { } ps ? ps.AsPlain().Value : null;
        var top = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 8,
            Children =
            {
                new Label
                {
                    Text = model.Title,
                    FontFamily = V4.FontExtraBold,
                    FontSize = 13,
                    TextColor = V4.Ink1,
                    MaxLines = 1,
                    LineBreakMode = LineBreakMode.TailTruncation,
                    VerticalOptions = LayoutOptions.Center,
                },
                V4Kit.ScorePill(model.Score, state is "awarded" or "closed" ? state : null),
            },
        };
        Microsoft.Maui.Controls.Grid.SetColumn((BindableObject)top.Children[1], 1);

        var meta = new VerticalStackLayout { Spacing = 0 };
        meta.Children.Add(new Label
        {
            Text = model.Budget,
            FontFamily = V4.FontMedium,
            FontSize = 11,
            TextColor = V4.Ink3,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Thickness(0, 3, 0, 0),
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
        });
        meta.Children.Add(new Label
        {
            Text = $"{model.Client} · {sourceName} · {model.Time}",
            FontFamily = V4.FontMedium,
            FontSize = 11,
            TextColor = V4.Ink3,
            Margin = new Thickness(0, 3, 0, 0),
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
        });

        var unsave = new Border
        {
            WidthRequest = 34,
            HeightRequest = 34,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = V4.BrandSoft,
            Padding = 0,
            Content = new FaIcon
            {
                Icon = FaGlyph.Bookmark,
                FontSize = 13,
                TextColor = V4.BrandInk,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            },
        };
        var unsaveTap = new TapGestureRecognizer();
        unsaveTap.Tapped += (_, _) => onUnsave();
        unsave.GestureRecognizers.Add(unsaveTap);

        var main = new VerticalStackLayout { Spacing = 0, Children = { top, meta } };
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 11,
            Padding = new Thickness(13, 12),
            Children = { tile, main, unsave },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(main, 1);
        Microsoft.Maui.Controls.Grid.SetColumn(unsave, 2);

        var card = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = row,
        };
        var open = new TapGestureRecognizer();
        open.Tapped += (_, _) => _ = AppRoutes.NavigateAsync(
            ProjectDetailsV4Page.RouteFor(p.Source, p.ProjectId));
        card.GestureRecognizers.Add(open);
        return card;
    }

    /// <summary>v4-shell.js SOURCES tile data (tile letter, brand bg, on-brand fg, Arabic name).</summary>
    private static (string Glyph, Color Bg, Color Fg, string Name) SourceTile(string sourceText) =>
        sourceText switch
        {
            "mostaql" => ("م", Color.FromArgb("#2386C8"), Colors.White, "مستقل"),
            "nafezly" => ("ن", Color.FromArgb("#FFA200"), Color.FromArgb("#3a2a00"), "نفذلي"),
            "upwork" => ("U", Color.FromArgb("#14A800"), Colors.White, "أب ورك"),
            "harifa" => ("ح", Color.FromArgb("#7C3AED"), Colors.White, "الحريفة"),
            _ => ("؟", V4.Brand, V4.BrandOn, sourceText),
        };

    private V4ProjectModel ToModel(ProjectSummary p)
    {
        var score = 30 + (int)(p.ProjectId.Primitive.Value % 65);
        var skills = SkillsFormatter.ParseTags(p.SkillsText).Select(s => s.Value).ToArray();
        var hasDesc = _registry.TryGet(p.Source, out var desc).Value;
        var budget = p.Budget is { } b
            ? BudgetFormatter.Format(
                b.AsPlain(),
                hasDesc ? desc.CurrencySuffix.AsPlain() : PlainString.Empty,
                hasDesc ? desc.CurrencyPlacement : Core.Sources.CurrencyPlacement.Suffix).Value
            : string.Empty;
        return new V4ProjectModel(
            Title: p.Title.ToString(),
            Desc: p.Description.Value,
            Skills: skills,
            Budget: budget,
            Client: string.IsNullOrWhiteSpace(p.ClientName.Value) ? "عميل" : p.ClientName.Value,
            Time: p.PublishTimeText.Value is { Length: > 0 } t ? t.Trim() : ArabicRelativeTime.Since(p.DiscoveredAt).Value,
            Score: score,
            Unread: false);
    }

    /// <summary><c>.sv-empty</c> — 76px dashed-border bookmark circle, 16/900 title, CTA
    /// «تصفح المشاريع» routing to the projects tab like <c>projects.html</c>.</summary>
    private View BuildEmptyCard()
    {
        var card = V4Kit.Card();
        card.Padding = new Thickness(20, 40);
        var ico = new Border
        {
            WidthRequest = 76,
            HeightRequest = 76,
            BackgroundColor = V4.BrandSoft,
            Stroke = V4.Line,
            StrokeThickness = 2,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            HorizontalOptions = LayoutOptions.Center,
            Content = new FaIcon { Icon = FaGlyph.Bookmark, FontSize = 28, TextColor = V4.BrandInk },
        };
        var cta = new Border
        {
            BackgroundColor = V4.Brand,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(20, 10),
            // .sv-empty gap:10 + .e-cta margin-top:8 → 18px above the button.
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalOptions = LayoutOptions.Center,
            Content = new Label
            {
                Text = "تصفح المشاريع",
                FontFamily = V4.FontExtraBold,
                FontSize = 12.5,
                TextColor = V4.BrandOn,
            },
        };
        var ctaTap = new TapGestureRecognizer();
        ctaTap.Tapped += (_, _) => _ = AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From("//MainWindowPage")));
        cta.GestureRecognizers.Add(ctaTap);
        card.Content = new VerticalStackLayout
        {
            Spacing = 10,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                ico,
                new Label { Text = "لا توجد مشاريع محفوظة", FontFamily = V4.FontBlack, FontSize = 16, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) },
                new Label
                {
                    Text = "اضغط أيقونة الحفظ في أي مشروع للاحتفاظ به هنا ومراجعته لاحقًا.",
                    FontFamily = V4.FontRegular,
                    FontSize = 12.5,
                    TextColor = V4.Ink2,
                    LineHeight = 1.8,
                    MaxLines = 3,
                    WidthRequest = 250,
                    HorizontalTextAlignment = TextAlignment.Center,
                },
                cta,
            },
        };
        return card;
    }
}
