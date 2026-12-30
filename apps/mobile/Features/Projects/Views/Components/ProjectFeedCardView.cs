using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.UI.Controls;
using MostaqlK.UI.Design;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.Features.Projects.Views.Components;

/// <summary>
/// Virtualized project feed row for <see cref="ProjectsPage"/>. Built as a flat single-<see cref="Grid"/>
/// inside a <see cref="PressableRow"/> wrapped in a <see cref="SwipeView"/> for trailing bookmark
/// and mark-read actions. Colors resolve exclusively via dynamic theme and brand resources so
/// recycled containers repaint automatically on theme flips and source morphs without per-cell
/// static event subscriptions.
/// </summary>
public sealed class ProjectFeedCardView : ContentView
{
    private readonly Action<ProjectCardViewModel> _onOpen;
    private readonly Action<ProjectCardViewModel> _onToggleBookmark;
    private readonly Action<ProjectCardViewModel> _onMarkRead;
    private readonly SavedProjectsStore? _savedStore;

    private readonly SwipeView _swipeView;
    private readonly FaIcon _swipeBookmarkIcon;
    private readonly Label _swipeBookmarkLabel;
    private readonly FaIcon _readIcon;
    private readonly Label _readLabel;
    private readonly PressableRow _row;
    private readonly Grid _surface;
    private readonly Grid _contentGrid;
    private readonly VerticalStackLayout _provisionalPanel;
    private readonly NewRibbonBadge _ribbon;
    private readonly Label _titleLabel;
    private readonly Border _scorePill;
    private readonly Label _scoreLabel;
    private readonly Border _statePill;
    private readonly FaIcon _stateIcon;
    private readonly Label _stateLabel;
    private readonly Label _descLabel;
    private readonly HorizontalStackLayout _skillsStrip;
    private readonly Border _skillChip1;
    private readonly Label _skillLabel1;
    private readonly Border _skillChip2;
    private readonly Label _skillLabel2;
    private readonly Border _skillChip3;
    private readonly Label _skillLabel3;
    private readonly Label _factsLabel;
    private readonly Label _budgetLabel;
    private readonly Label _metaLabel;
    private readonly Border _statusChip;
    private readonly Label _statusChipLabel;
    private readonly FaIcon _bookmarkIcon;
    private readonly PressableRow _brokenRow;
    private readonly Label _brokenLabel;

    private ProjectCardViewModel? _boundCard;

    public ProjectFeedCardView(
        Action<ProjectCardViewModel> onOpen,
        Action<ProjectCardViewModel> onToggleBookmark,
        Action<ProjectCardViewModel> onMarkRead)
    {
        ArgumentNullException.ThrowIfNull(onOpen);
        ArgumentNullException.ThrowIfNull(onToggleBookmark);
        ArgumentNullException.ThrowIfNull(onMarkRead);

        _onOpen = onOpen;
        _onToggleBookmark = onToggleBookmark;
        _onMarkRead = onMarkRead;
        _savedStore = IPlatformApplication.Current?.Services.GetService<SavedProjectsStore>();

        FlowDirection = FlowDirection.RightToLeft;

        // --- Trailing swipe actions (Bookmark + Mark Read) ---
        _swipeBookmarkIcon = new FaIcon
        {
            Icon = FaGlyph.Bookmark,
            Regular = true,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
        };
        _swipeBookmarkIcon.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        _swipeBookmarkLabel = new Label
        {
            Text = "حفظ",
            FontFamily = "TajawalBold",
            FontSize = 11,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        _swipeBookmarkLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var bookmarkAction = new SwipeItemView
        {
            WidthRequest = 78,
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children = { _swipeBookmarkIcon, _swipeBookmarkLabel },
            },
        };
        bookmarkAction.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
        bookmarkAction.Invoked += (_, _) =>
        {
            CloseSwipeView();
            if (_boundCard is { } card)
            {
                _onToggleBookmark(card);
                RefreshBookmarkVisual(card);
            }
        };
        SemanticProperties.SetDescription(bookmarkAction, "حفظ المشروع أو إزالته من المحفوظات");

        _readIcon = new FaIcon
        {
            Icon = FaGlyph.CheckDouble,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
        };
        _readIcon.SetDynamicResource(Label.TextColorProperty, "Positive");

        _readLabel = new Label
        {
            Text = "مقروء",
            FontFamily = "TajawalBold",
            FontSize = 11,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        _readLabel.SetDynamicResource(Label.TextColorProperty, "Positive");

        var markReadAction = new SwipeItemView
        {
            WidthRequest = 78,
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children = { _readIcon, _readLabel },
            },
        };
        markReadAction.SetDynamicResource(VisualElement.BackgroundColorProperty, "PositiveSoft");
        markReadAction.Invoked += (_, _) =>
        {
            CloseSwipeView();
            if (_boundCard is { } card)
            {
                _onMarkRead(card);
            }
        };
        SemanticProperties.SetDescription(markReadAction, "تحديد المشروع كمقروء");

        // --- Row content: flat single Grid inside PressableRow ---
        _titleLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 14.5,
            LineHeight = 1.4,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalOptions = LayoutOptions.Start,
        };
        _titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        _scoreLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 11,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };
        _scorePill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(9, 3),
            MinimumWidthRequest = 34,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            IsVisible = false,
            Content = _scoreLabel,
        };

        _stateIcon = new FaIcon
        {
            FontSize = 10,
            VerticalOptions = LayoutOptions.Center,
        };

        _stateLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 10.5,
            VerticalTextAlignment = TextAlignment.Center,
        };
        _statePill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(8, 3),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            IsVisible = false,
            Content = new HorizontalStackLayout
            {
                Spacing = 4,
                VerticalOptions = LayoutOptions.Center,
                Children = { _stateIcon, _stateLabel },
            },
        };

        var badgesStack = new HorizontalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Children = { _scorePill, _statePill },
        };

        _descLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 12.5,
            LineHeight = 1.45,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
            IsVisible = false,
        };
        _descLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");

        (_skillChip1, _skillLabel1) = BuildSkillChip();
        (_skillChip2, _skillLabel2) = BuildSkillChip();
        (_skillChip3, _skillLabel3) = BuildSkillChip();
        _skillsStrip = new HorizontalStackLayout
        {
            Spacing = 6,
            IsVisible = false,
            Children = { _skillChip1, _skillChip2, _skillChip3 },
        };

        _factsLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 11.5,
            LineHeight = 1.4,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
            IsVisible = false,
        };
        _factsLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _budgetLabel = new Label
        {
            FontFamily = "TajawalBlack",
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.NoWrap,
        };
        _budgetLabel.SetDynamicResource(Label.TextColorProperty, "Positive");

        _metaLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        _metaLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        _statusChipLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 10.5,
            VerticalOptions = LayoutOptions.Center,
        };
        _statusChipLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");

        _statusChip = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Padding = new Thickness(7, 2),
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false,
            Content = _statusChipLabel,
        };
        _statusChip.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        _statusChip.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");

        _bookmarkIcon = new FaIcon
        {
            Icon = FaGlyph.BookmarkCheck,
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false,
        };
        _bookmarkIcon.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var trailingMeta = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.End,
            Children = { _statusChip, _bookmarkIcon },
        };

        var footerGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 10,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { _budgetLabel, _metaLabel, trailingMeta },
        };
        Grid.SetColumn(_budgetLabel, 0);
        Grid.SetColumn(_metaLabel, 1);
        Grid.SetColumn(trailingMeta, 2);

        _brokenLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 12.5,
            IsVisible = false,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        _brokenLabel.SetDynamicResource(Label.TextColorProperty, "Danger");

        _brokenRow = new PressableRow
        {
            IsCard = false,
            Padding = new Thickness(0),
            StrokeThickness = 0,
            MinimumHeightRequest = 44,
            Content = _brokenLabel,
            IsVisible = false,
        };
        _brokenRow.Tapped += (_, _) =>
        {
            if (_boundCard is { } card)
            {
                card.RetryCommand.Execute(null);
            }
        };
        SemanticProperties.SetDescription(_brokenRow, "إعادة محاولة تحميل المشروع");

        _contentGrid = new Grid
        {
            Padding = new Thickness(16, 13, 16, 12),
            RowSpacing = 6,
            ColumnSpacing = 10,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            },
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            Children = { _titleLabel, badgesStack, _descLabel, _skillsStrip, _factsLabel, footerGrid, _brokenRow },
        };
        Grid.SetRow(_titleLabel, 0);
        Grid.SetColumn(_titleLabel, 0);
        Grid.SetRow(badgesStack, 0);
        Grid.SetColumn(badgesStack, 1);
        Grid.SetRow(_descLabel, 1);
        Grid.SetColumnSpan(_descLabel, 2);
        Grid.SetRow(_skillsStrip, 2);
        Grid.SetColumnSpan(_skillsStrip, 2);
        Grid.SetRow(_factsLabel, 3);
        Grid.SetColumnSpan(_factsLabel, 2);
        Grid.SetRow(footerGrid, 4);
        Grid.SetColumnSpan(footerGrid, 2);
        Grid.SetRow(_brokenRow, 1);
        Grid.SetColumnSpan(_brokenRow, 2);

        _provisionalPanel = new VerticalStackLayout
        {
            Spacing = 10,
            Padding = new Thickness(16, 13, 16, 12),
            IsVisible = false,
            Children =
            {
                ScreenStates.Skel(15, 0.85),
                ScreenStates.Skel(12, 0.68),
                ScreenStates.Skel(10, 0.42),
            },
        };
        _provisionalPanel.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");

        _ribbon = new NewRibbonBadge { IsActive = false };

        var hairline = new BoxView
        {
            HeightRequest = 1,
            VerticalOptions = LayoutOptions.End,
            HorizontalOptions = LayoutOptions.Fill,
            InputTransparent = true,
        };
        hairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        _surface = new Grid
        {
            IsClippedToBounds = true,
            Children = { _contentGrid, _provisionalPanel, _ribbon, hairline },
        };

        _row = new PressableRow
        {
            IsCard = false,
            Padding = new Thickness(0),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 0 },
            MinimumHeightRequest = 48,
            DebounceMs = 300,
            Content = _surface,
        };
        _row.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");
        _row.Tapped += (_, _) =>
        {
            if (_boundCard is { } card)
            {
                _onOpen(card);
            }
        };

        var rightItems = new SwipeItems { Mode = SwipeMode.Reveal };
        rightItems.Add(markReadAction);
        rightItems.Add(bookmarkAction);

        _swipeView = new SwipeView
        {
            FlowDirection = FlowDirection.RightToLeft,
            RightItems = rightItems,
            Content = _row,
        };

        Content = _swipeView;
    }

    private void CloseSwipeView() => _swipeView.Close();

    /// <summary>Updates the visual bookmark indicator against <see cref="SavedProjectsStore"/>.</summary>
    public void RefreshBookmarkVisual(ProjectCardViewModel card)
    {
        var saved = _savedStore is not null
            && _savedStore.IsSaved(new SourceProjectId(card.Project.Source, card.Project.ProjectId)).Value;
        _bookmarkIcon.IsVisible = saved;
        _swipeBookmarkIcon.Icon = saved ? FaGlyph.BookmarkCheck : FaGlyph.Bookmark;
        _swipeBookmarkIcon.Regular = !saved;
        _swipeBookmarkLabel.Text = saved ? "إزالة" : "حفظ";
    }

    /// <summary>
    /// Applies a real score pill using dynamic brand/neutral band colors. Pass <c>null</c> when
    /// no computed winnability score is available — fabricated numbers are never rendered.
    /// </summary>
    public void ApplyScore(int? score)
    {
        if (score is not { } value)
        {
            _scorePill.IsVisible = false;
            return;
        }

        _scoreLabel.Text = value.ToString(CultureInfo.InvariantCulture);
        if (value >= 75)
        {
            _scorePill.SetDynamicResource(VisualElement.BackgroundColorProperty, "Brand");
            _scoreLabel.SetDynamicResource(Label.TextColorProperty, "OnBrand");
        }
        else if (value >= 50)
        {
            _scorePill.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
            _scoreLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");
        }
        else
        {
            _scorePill.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
            _scoreLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");
        }

        _scorePill.IsVisible = true;
    }

    protected override void OnBindingContextChanged()
    {
        if (_boundCard is not null)
        {
            _boundCard.PropertyChanged -= OnCardPropertyChanged;
            _boundCard = null;
        }

        base.OnBindingContextChanged();

        if (BindingContext is ProjectCardViewModel card)
        {
            _boundCard = card;
            card.PropertyChanged += OnCardPropertyChanged;
            Bind(card);
        }
    }

    private void OnCardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_boundCard is not { } card)
        {
            return;
        }

        if (e.PropertyName is null or ""
            or nameof(ProjectCardViewModel.Project)
            or nameof(ProjectCardViewModel.Title)
            or nameof(ProjectCardViewModel.Description)
            or nameof(ProjectCardViewModel.Budget)
            or nameof(ProjectCardViewModel.ClientName)
            or nameof(ProjectCardViewModel.ClientMeta)
            or nameof(ProjectCardViewModel.PublishTimeText)
            or nameof(ProjectCardViewModel.ProposalCountText)
            or nameof(ProjectCardViewModel.Delivery)
            or nameof(ProjectCardViewModel.StatusText)
            or nameof(ProjectCardViewModel.IsUnread)
            or nameof(ProjectCardViewModel.IsStale)
            or nameof(ProjectCardViewModel.IsProvisional)
            or nameof(ProjectCardViewModel.IsBroken)
            or nameof(ProjectCardViewModel.BrokenMessage)
            or nameof(ProjectCardViewModel.EnrichmentBadgeText)
            or nameof(ProjectCardViewModel.SkillTags))
        {
            Bind(card);
        }
    }

    private void Bind(ProjectCardViewModel card)
    {
        var isProvisional = card.IsProvisional;
        var isBroken = card.IsBroken;
        var isUnread = card.IsUnread && !isBroken && !isProvisional;

        _provisionalPanel.IsVisible = isProvisional;
        _contentGrid.IsVisible = !isProvisional;

        // Swipe action mirrors the row's read state: unread rows offer "مقروء", read rows
        // offer "غير مقروء" (MarkAsUnreadAsync path on the page).
        if (card.IsUnread)
        {
            _readIcon.Icon = FaGlyph.CheckDouble;
            _readLabel.Text = "مقروء";
            _readIcon.SetDynamicResource(Label.TextColorProperty, "Positive");
            _readLabel.SetDynamicResource(Label.TextColorProperty, "Positive");
        }
        else
        {
            _readIcon.Icon = FaGlyph.Envelope;
            _readLabel.Text = "غير مقروء";
            _readIcon.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            _readLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");
        }

        _row.Opacity = card.IsStale ? 0.72 : 1.0;
        _row.SetDynamicResource(VisualElement.BackgroundColorProperty, isUnread ? "UnreadCardBg" : "SurfaceCard");
        _ribbon.IsActive = isUnread;

        _titleLabel.Text = card.Title;
        _titleLabel.SetDynamicResource(Label.TextColorProperty, isUnread ? "TextPrimary" : "TextSecondaryStrong");
        _titleLabel.FontFamily = isUnread ? "TajawalExtraBold" : "TajawalBold";

        // No fabricated score: WinnabilityEngine currently returns uncomputed sub-scores.
        ApplyScore(null);

        if (isProvisional)
        {
            return;
        }

        if (isBroken)
        {
            _statePill.IsVisible = false;
            _descLabel.IsVisible = false;
            _skillsStrip.IsVisible = false;
            _factsLabel.IsVisible = false;
            _budgetLabel.Text = string.Empty;
            _metaLabel.Text = string.Empty;
            _statusChip.IsVisible = false;
            _bookmarkIcon.IsVisible = false;
            _brokenLabel.Text = string.IsNullOrWhiteSpace(card.BrokenMessage)
                ? "تعذر تحميل بيانات المشروع\nاضغط لإعادة المحاولة"
                : $"{card.BrokenMessage}\nاضغط لإعادة المحاولة";
            _brokenRow.IsVisible = true;
            return;
        }

        _brokenRow.IsVisible = false;

        // Enrichment badge: single ground is EnrichmentBadgeStyle via the card — never
        // hardcoded status copy. Enriched rows stay pill-free (badge noise), Pending/Failed
        // render the honest state.
        if (card.Project.EnrichmentStatus == EnrichmentStatus.Enriched)
        {
            _statePill.IsVisible = false;
        }
        else
        {
            _stateLabel.Text = card.EnrichmentBadgeText;
            _stateIcon.Icon = ToFaGlyph(card.EnrichmentBadgeIcon);
            var badgeFg = Color.FromArgb(card.EnrichmentBadgeForeground);
            _statePill.BackgroundColor = Color.FromArgb(card.EnrichmentBadgeSoftBackground);
            _stateLabel.TextColor = badgeFg;
            _stateIcon.TextColor = badgeFg;
            _statePill.IsVisible = true;
        }

        // Read cards keep a muted 2-line description — presence-by-data, never hidden by state.
        var description = card.Description?.Trim();
        _descLabel.Text = string.IsNullOrEmpty(description) ? string.Empty : description;
        _descLabel.IsVisible = !string.IsNullOrEmpty(description);

        var tags = card.SkillTags;
        if (tags.Count > 0)
        {
            _skillLabel1.Text = tags[0];
            _skillChip1.IsVisible = true;
            if (tags.Count > 1)
            {
                _skillLabel2.Text = tags[1];
                _skillChip2.IsVisible = true;
            }
            else
            {
                _skillChip2.IsVisible = false;
            }

            if (tags.Count > 2)
            {
                _skillLabel3.Text = $"+{tags.Count - 2}";
                _skillChip3.IsVisible = true;
            }
            else
            {
                _skillChip3.IsVisible = false;
            }

            _skillsStrip.IsVisible = true;
        }
        else
        {
            _skillsStrip.IsVisible = false;
        }

        // Compact fact line: delivery (only where the source surfaces it), the source-native
        // proposal count, and the owner meta — all descriptor/VM-driven, never literals.
        var facts = new List<string>(3);
        if (card.ShowsDeliveryFact && card.Project.DeliveryDays is not null)
        {
            facts.Add($"مدة التسليم: {card.Delivery}");
        }

        facts.Add(card.ProposalCountText);
        if (!string.IsNullOrWhiteSpace(card.ClientMeta)
            && !string.Equals(card.ClientMeta, "—", StringComparison.Ordinal))
        {
            facts.Add(card.ClientMeta);
        }

        _factsLabel.Text = string.Join(" · ", facts);
        _factsLabel.IsVisible = facts.Count > 0;

        var budget = card.Budget;
        _budgetLabel.Text = string.IsNullOrWhiteSpace(budget) ? string.Empty : budget;
        _budgetLabel.FlowDirection = card.BudgetIsForeignCurrency ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
        _budgetLabel.IsVisible = !string.IsNullOrWhiteSpace(budget);

        var time = card.PublishTimeText;
        var client = card.ClientName;
        _metaLabel.Text = string.IsNullOrWhiteSpace(time) ? client : $"{client} · {time}";

        if (card.HasStatusText && !string.IsNullOrWhiteSpace(card.StatusText))
        {
            _statusChipLabel.Text = card.StatusText;
            _statusChip.IsVisible = true;
        }
        else
        {
            _statusChip.IsVisible = false;
        }

        RefreshBookmarkVisual(card);
        SemanticProperties.SetDescription(
            _row,
            $"{card.Title}، {client}، {budget}".TrimEnd('،', ' '));
    }

    /// <summary>The card's badge icon is an <see cref="AppIconGlyph"/> (shared glyph set); the mobile
    /// glyph control speaks <see cref="FaGlyph"/>, so the two enrichment states map explicitly.</summary>
    private static FaGlyph ToFaGlyph(AppIconGlyph icon) => icon switch
    {
        AppIconGlyph.CircleCheck => FaGlyph.CircleCheck,
        AppIconGlyph.Clock => FaGlyph.Clock,
        _ => FaGlyph.CircleInfo,
    };

    private static (Border Chip, Label Text) BuildSkillChip()
    {
        var label = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 10.5,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");

        var border = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Padding = new Thickness(8, 3),
            Content = label,
        };
        border.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        border.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return (border, label);
    }
}
