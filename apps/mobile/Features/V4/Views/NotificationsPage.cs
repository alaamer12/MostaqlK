using MostaqlK.Features.Design;
using MostaqlK.Features.Chrome;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;
using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>notifications.html</c> parity: <c>.ntf-bar</c> back header with a mark-all-read action and a
/// <c>.settings-group</c> of tone-tinted notification rows. Content mirrors the mockup's fixed
/// ITEMS fixture (the same list the HTML renders) until a real notification feed exists.
/// </summary>
public sealed class NotificationsPage : ContentPage
{
    private sealed record Item(FaGlyph Icon, string Tone, string Title, string Body, string Time, bool Unread);

    private static readonly Item[] Items =
    [
        new(FaGlyph.Briefcase, "brand", "مشروع جديد على مستقل", "تصميم موقع تعليمي تفاعلي — ميزانية 2,500 – 5,500 $ · قبل 3 دقائق", "الآن", true),
        new(FaGlyph.TriangleExclamation, "warn", "فشل إثراء مشروع", "تعذر جلب بيانات العميل لمشروع «أتمتة تحسين السير الذاتية» — اضغط لإعادة المحاولة", "منذ 12 د", true),
        new(FaGlyph.CircleCheck, "positive", "تم العثور على مشروع مطابق", "ترجمة 12 مقالًا طبيًا — مؤشر 88 · نسبة ترشيح عالية", "منذ 40 د", true),
        new(FaGlyph.Bolt, "brand", "تنبيه فحص سريع", "5 مشاريع جديدة على Upwork منذ آخر دورة فحص", "منذ ساعتين", false),
        new(FaGlyph.ChartLine, "positive", "ملخص يومي", "اكتُشف 17 مشروعًا اليوم عبر 4 منصات — 3 منها فوق مؤشر 75", "أمس", false),
        new(FaGlyph.ShieldHalved, "warn", "تنبيه حماية", "اقترب حساب مستقل من حد الطلبات — خُفّضت الوتيرة تلقائيًا إلى 30/د", "أمس", false),
    ];

    private readonly VerticalStackLayout _list = new() { Spacing = 0 };
    private readonly Label _readAllLabel;
    private readonly View _emptyCard;
    private ScrollView? _listScroll;

    public NotificationsPage()
    {
        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);

        _readAllLabel = new Label
        {
            Text = "تحديد الكل كمقروء",
            FontFamily = V4.FontExtraBold,
            FontSize = 12,
            TextColor = V4.BrandInk,
            VerticalOptions = LayoutOptions.Center,
        };
        var readAll = new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(6, 4),
            Content = _readAllLabel,
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => MarkAllRead();
        readAll.GestureRecognizers.Add(tap);

        var bar = new MobileBackBar { Title = "التنبيهات", Trailing = readAll };

        // .ntf-body renders ONE .settings-group card holding every .ntf-item row; rows carry a
        // full-width border-bottom except the last (.settings-row:last-child { border-bottom: 0 }).
        for (var i = 0; i < Items.Length; i++)
        {
            var row = new VerticalStackLayout { Spacing = 0 };
            row.Children.Add(BuildRow(Items[i]));
            if (i < Items.Length - 1)
            {
                row.Children.Add(new BoxView { HeightRequest = 1, Color = V4.Line });
            }
            _list.Children.Add(row);
        }

        var group = V4Kit.Card();
        group.StrokeShape = new RoundRectangle { CornerRadius = 16 };
        group.Content = _list;

        _emptyCard = BuildEmptyCard();
        _emptyCard.IsVisible = false;

        _listScroll = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14, 12, 14, 20),
                Children = { group },
            },
        };
        // .ntf-body flex column: .ntf-empty card flexes to fill the region.
        var body = new Grid { Children = { _listScroll, _emptyCard } };

        Content = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) },
            Children = { bar, body },
        };
        Grid.SetRow(body, 1);

        if (MobileStartupNavigation.ParityState is "empty" or "notifications-empty")
        {
            ShowEmpty();
        }
    }

    private View BuildRow(Item item)
    {
        var (bg, fg) = item.Tone switch
        {
            "positive" => (V4.Soft(V4.Positive, 0.14), V4.Positive),
            "warn" => (V4.Soft(V4.Warn, 0.16), V4.Warn),
            "danger" => (V4.Soft(V4.Danger, 0.14), V4.Danger),
            _ => (V4.BrandSoft, V4.BrandInk),
        };

        var iconBox = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            BackgroundColor = bg,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            Content = new FaIcon { Icon = item.Icon, FontSize = 14, TextColor = fg },
        };

        // .ntf-item.read .ntf-unread { visibility: hidden } — keeps the column space.
        var unreadDot = new BoxView
        {
            WidthRequest = 8,
            HeightRequest = 8,
            CornerRadius = 4,
            Color = V4.Brand,
            Opacity = item.Unread ? 1 : 0,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center,
        };

        var main = new VerticalStackLayout
        {
            Spacing = 0,
            Children =
            {
                new Label { Text = item.Title, FontFamily = V4.FontExtraBold, FontSize = 13, TextColor = V4.Ink1 },
                new Label { Text = item.Body, FontFamily = V4.FontRegular, FontSize = 11.5, TextColor = V4.Ink2, LineHeight = 1.65, Margin = new Thickness(0, 2, 0, 0), LineBreakMode = LineBreakMode.WordWrap },
                new Label { Text = item.Time, FontFamily = V4.FontBold, FontSize = 10.5, TextColor = V4.Ink3, Margin = new Thickness(0, 5, 0, 0) },
            },
        };

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 11,
            Padding = new Thickness(13, 12),
            Children = { iconBox, main, unreadDot },
        };
        Grid.SetColumn(main, 1);
        Grid.SetColumn(unreadDot, 2);

        var row = new ContentView { Content = rowGrid, Opacity = item.Unread ? 1 : 0.62 };
        var rowTap = new TapGestureRecognizer();
        rowTap.Tapped += (_, _) => MarkRead(row, unreadDot);
        row.GestureRecognizers.Add(rowTap);
        return row;
    }

    /// <summary><c>.ntf-empty</c> — 76px dashed-border bell-slash circle + title/body, no CTA.</summary>
    private View BuildEmptyCard()
    {
        var card = V4Kit.Card();
        card.Padding = new Thickness(20, 40);
        card.Content = new VerticalStackLayout
        {
            Spacing = 10,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                new Border
                {
                    WidthRequest = 76,
                    HeightRequest = 76,
                    BackgroundColor = V4.BrandSoft,
                    Stroke = V4.Line,
                    StrokeThickness = 2,
                    StrokeShape = new RoundRectangle { CornerRadius = 999 },
                    HorizontalOptions = LayoutOptions.Center,
                    Content = new FaIcon { Icon = FaGlyph.BellSlash, FontSize = 28, TextColor = V4.BrandInk },
                },
                new Label { Text = "لا توجد تنبيهات", FontFamily = V4.FontBlack, FontSize = 16, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) },
                new Label
                {
                    Text = "ستظهر هنا الإشعارات فورًا عند اكتشاف مشاريع جديدة أو تعذر إثراء بياناتها.",
                    FontFamily = V4.FontRegular,
                    FontSize = 12.5,
                    TextColor = V4.Ink2,
                    LineHeight = 1.8,
                    MaxLines = 3,
                    WidthRequest = 250,
                    HorizontalTextAlignment = TextAlignment.Center,
                },
            },
        };
        return card;
    }

    private void MarkRead(ContentView row, BoxView dot)
    {
        if (row.Opacity < 1)
        {
            return;
        }

        row.Opacity = 0.62;
        dot.Opacity = 0;
        _ = Task.Delay(1400).ContinueWith(_ =>
        {
            MainThread.BeginInvokeOnMainThread(() => _readAllLabel.Text = "تحديد الكل كمقروء");
        });
    }

    private void MarkAllRead()
    {
        // Mockup markAllRead(): every row flips to .read (opacity .62, dot hidden) and the
        // action label flashes «تم» — the list itself stays visible. Rows are now wrapped in
        // a per-item VerticalStackLayout (row + hairline), so unwrap one level.
        foreach (var child in _list.Children)
        {
            var row = child is VerticalStackLayout wrap && wrap.Children.Count > 0
                ? wrap.Children[0] as ContentView
                : child as ContentView;
            if (row?.Content is Grid g && row.Opacity > 0.62)
            {
                row.Opacity = 0.62;
                foreach (var gc in g.Children)
                {
                    if (gc is BoxView dot)
                    {
                        dot.Opacity = 0;
                    }
                }
            }
        }

        _readAllLabel.Text = "تم";
        _ = Task.Delay(1400).ContinueWith(_ =>
        {
            MainThread.BeginInvokeOnMainThread(() => _readAllLabel.Text = "تحديد الكل كمقروء");
        });
    }

    private void ShowEmpty()
    {
        if (_listScroll is not null)
        {
            _listScroll.IsVisible = false;
        }

        _emptyCard.IsVisible = true;
    }
}
