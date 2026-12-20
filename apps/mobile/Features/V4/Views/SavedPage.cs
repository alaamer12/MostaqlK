using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using MostaqlK.Core.Formatting;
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
    private readonly VerticalStackLayout _list = new() { Spacing = 10 };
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
            FontFamily = V4.FontBold,
            FontSize = 12,
            TextColor = V4.BrandInk,
            VerticalOptions = LayoutOptions.Center,
        };
        var countBadge = new Border
        {
            BackgroundColor = V4.BrandSoft,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(9, 3),
            Content = _count,
        };
        var bar = new MobileBackBar { Title = "المحفوظات", Trailing = countBadge };

        _emptyCard = BuildEmptyCard();
        var body = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14, 10, 14, 24),
                Spacing = 10,
                Children = { _emptyCard, _list },
            },
        };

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
                _list.Children.Add(V4Kit.ProjectCard(model, onTap: null));
            }
            _emptyCard.IsVisible = _list.Children.Count == 0;
            _list.IsVisible = _list.Children.Count > 0;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedPage.Load"), ex);
        }
    }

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

    private View BuildEmptyCard()
    {
        var card = V4Kit.Card();
        card.Padding = new Thickness(20);
        card.Content = new VerticalStackLayout
        {
            Spacing = 10,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                new FaIcon { Icon = FaGlyph.Bookmark, FontSize = 30, TextColor = V4.Ink3 },
                new Label { Text = "لا توجد عناصر محفوظة", FontFamily = V4.FontBold, FontSize = 16, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center },
                new Label
                {
                    Text = "اضغط أيقونة الحفظ على أي مشروع ليظهر هنا.",
                    FontFamily = V4.FontRegular,
                    FontSize = 12.5,
                    TextColor = V4.Ink3,
                    HorizontalTextAlignment = TextAlignment.Center,
                },
            },
        };
        return card;
    }
}
