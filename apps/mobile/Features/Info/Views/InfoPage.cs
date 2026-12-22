using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.PlatformComponents;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Info.Views;

/// <summary>
/// Information and legal documents screen supporting <c>?doc=about|terms|privacy|help</c>.
/// Registered platform lists are resolved dynamically from <see cref="SourceRegistry"/> with zero
/// hardcoded platform names or inline hex colors.
/// </summary>
/// <summary>Closed document kinds supported by <see cref="InfoPage"/>.</summary>
public enum InfoDocumentKind
{
    About,
    Terms,
    Privacy,
    Help,
}

[QueryProperty(nameof(Doc), "doc")]
public sealed class InfoPage : ContentPage
{
    private readonly SourceRegistry? _registry;
    private readonly IHapticService? _haptics;
    private readonly VerticalStackLayout _body = new() { Spacing = 14 };
    private readonly MobileBackBar _bar;
    private InfoDocumentKind _docKind = InfoDocumentKind.About;

    public string Doc
    {
        get => _docKind.ToString().ToLowerInvariant();
        set
        {
            var normalized = CanonicalEnum.TryParseOrDefault(
                PlainString.From(value), InfoDocumentKind.About, ignoreCase: PlainBool.True);
            if (_docKind == normalized)
            {
                return;
            }

            _docKind = normalized;
            RenderDoc();
        }
    }

    public InfoPage()
    {
        var services = IPlatformApplication.Current?.Services;
        _registry = services?.GetService<SourceRegistry>();
        _haptics = services?.GetService<IHapticService>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        _bar = new MobileBackBar { Title = "حول التطبيق" };

        var scroll = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14, 14, 14, 24),
                Children = { _body },
            },
        };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { _bar, scroll },
        };
        Grid.SetRow(scroll, 1);

        Content = root;
        RenderDoc();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        RenderDoc();
    }

    private void RenderDoc()
    {
        switch (_docKind)
        {
            case InfoDocumentKind.Terms:
                ShowTerms();
                break;
            case InfoDocumentKind.Privacy:
                ShowPrivacy();
                break;
            case InfoDocumentKind.Help:
                ShowHelp();
                break;
            default:
                ShowAbout();
                break;
        }
    }

    private (int Count, string ListText) GetRegisteredPlatformsSummary()
    {
        if (_registry is null || _registry.All.Count == 0)
        {
            return (0, "المنصات المتصلة");
        }

        var names = _registry.All
            .Select(d => d.DisplayNameAr.Value)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();

        return (names.Count, names.Count > 0 ? string.Join("، ", names) : "المنصات المتصلة");
    }

    private void ShowAbout()
    {
        _bar.Title = "حول التطبيق";
        _body.Children.Clear();

        var (platformCount, platformsList) = GetRegisteredPlatformsSummary();
        var channelTag = ChannelIdentity.IsCanary ? "Canary" : "Stable";

        var logo = new MarkBadge
        {
            WidthRequest = 52,
            HeightRequest = 52,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            Logo = ImageSource.FromFile("app_logo.png"),
            Glyph = "م",
            GlyphFontSize = 22,
            LogoPadding = new Thickness(8),
        };
        logo.SetDynamicResource(BackgroundColorProperty, "Brand");
        logo.GlyphColorResourceKey = "OnBrand";

        var nameLabel = new Label
        {
            Text = ChannelIdentity.BaseAppName,
            FontFamily = "TajawalExtraBold",
            FontSize = 15,
        };
        nameLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var versionLabel = new Label
        {
            Text = $"الإصدار {AppInfo.Current.VersionString} · Mobile · {channelTag}",
            FontFamily = "Tajawal",
            FontSize = 12,
        };
        versionLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var titleBlock = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { nameLabel, versionLabel },
        };

        var heroGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 14,
            Children = { logo, titleBlock },
        };
        Grid.SetColumn(titleBlock, 1);

        var heroCard = BuildCard(new Thickness(18), heroGrid);
        _body.Children.Add(heroCard);

        _body.Children.Add(BuildGroupCard(
        [
            InfoValueRow("المنصات المسجلة", $"{platformCount.ToString(CultureInfo.InvariantCulture)} منصات", "BrandInk"),
            InfoValueRow("المنصات النشطة", platformsList, "TextSecondaryStrong"),
            InfoValueRow("محرك المزامنة", "استعلام دوري + إثراء متوازٍ", "TextSecondaryStrong"),
            InfoValueRow("قناة البناء", channelTag, "TextSecondaryStrong"),
        ]));

        _body.Children.Add(BuildGroupCard(
        [
            BuildDocLinkRow(FaGlyph.FileLines, "الشروط والأحكام", "terms"),
            BuildDocLinkRow(FaGlyph.ShieldHalved, "سياسة الخصوصية", "privacy"),
            BuildDocLinkRow(FaGlyph.CircleQuestion, "المساعدة والدعم", "help"),
        ]));

        _body.Children.Add(BuildMetaLabel($"{ChannelIdentity.BaseAppName} — الإصدار {AppInfo.Current.VersionString} · Mobile"));
    }

    private void ShowTerms()
    {
        _bar.Title = "الشروط والأحكام";
        _body.Children.Clear();

        var (_, platformsList) = GetRegisteredPlatformsSummary();

        var sections = new (string Heading, string[] Paras, string[]? Items)[]
        {
            ("1. مقدمة", [$"تحكم هذه الشروط استخدامك لتطبيق {ChannelIdentity.BaseAppName}، وهو أداة لمتابعة المشاريع المستقلة على المنصات المسجلة ({platformsList})."], null),
            ("2. الترخيص", [$"يمنحك {ChannelIdentity.BaseAppName} ترخيصًا شخصيًا غير حصري وغير قابل للتحويل لاستخدام التطبيق على أجهزتك الخاصة فقط."], null),
            ("3. حدود الخدمة", [],
            [
                "الفحص الدوري هو أداة مساعدة ولا يغني عن المراجعة اليدوية.",
                "قد تتأثر دقة النتائج بقيود المنصات أو انقطاع الاتصال.",
                "يُمنع استخدام التطبيق في أي غرض ينتهك شروط المنصات المتصلة.",
            ]),
            ("4. المحتوى", ["جميع البيانات المعروضة (عناوين المشاريع، الميزانيات، بيانات العملاء) ملك لأصحابها على المنصات الأصلية، ولا يدّعي التطبيق ملكيتها."], null),
            ("5. إخلاء المسؤولية", ["يُقدَّم التطبيق «كما هو» دون أي ضمانات. لا نتحمل مسؤولية أي قرارات مهنية أو مالية تتخذها استنادًا إلى بيانات التطبيق."], null),
            ("6. التعديلات", ["قد نحدّث هذه الشروط من وقت لآخر. استمرار استخدامك للتطبيق بعد التحديث يُعد قبولًا للشروط الجديدة."], null),
        };

        _body.Children.Add(BuildSectionsCard(sections));
        _body.Children.Add(BuildMetaLabel($"آخر تحديث: الإصدار {AppInfo.Current.VersionString}"));
    }

    private void ShowPrivacy()
    {
        _bar.Title = "سياسة الخصوصية";
        _body.Children.Clear();

        var sections = new (string Heading, string[] Paras, string[]? Items)[]
        {
            ("1. البيانات التي نجمعها", [],
            [
                "بيانات الحساب: بيانات تسجيل الدخول للمنصات التي تربطها بنفسك.",
                "بيانات المشاريع: ما تستعلمه المنصات أثناء الفحص الدوري.",
                "إعدادات التطبيق: الثيم، الوتيرة، التفضيلات — محفوظة محليًا على جهازك.",
            ]),
            ("2. كيف نستخدمها", [],
            [
                "عرض المشاريع الجديدة والإشعارات ذات الصلة.",
                "تخصيص الوتيرة والفلاتر حسب سلوكك داخل التطبيق.",
                "تحسين موثوقية الفحص وتقليل الاستهلاك.",
            ]),
            ("3. التخزين المحلي", ["البيانات المفضّلة والإعدادات تُخزَّن على جهازك فقط، ويمكنك حذفها في أي وقت من «المزيد ← مسح البيانات المحلية»."], null),
            ("4. المشاركة مع الغير", ["لا نبيع بياناتك ولا نشاركها مع أطراف ثالثة إلا بقدر ما تفرضه المنصات المتصلة لتقديم الخدمة."], null),
            ("5. أمان البيانات", ["نستخدم اتصالات مشفّرة (HTTPS) ولا نخزّن كلمات مرور المنصات على خوادمنا؛ المصادقة تتم عبر آلية المنصة نفسها."], null),
            ("6. حقوقك", ["يمكنك في أي وقت قطع الاتصال بأي منصة أو مسح كل البيانات المحلية من إعدادات التطبيق."], null),
        };

        _body.Children.Add(BuildSectionsCard(sections));
        _body.Children.Add(BuildMetaLabel($"آخر تحديث: الإصدار {AppInfo.Current.VersionString}"));
    }

    private void ShowHelp()
    {
        _bar.Title = "المساعدة والدعم";
        _body.Children.Clear();

        _body.Children.Add(BuildHelpItem(
            FaGlyph.LayerGroup,
            "كيف أتنقل بين المنصات؟",
            "اضغط على زر المنصة في أعلى الشاشة أو انتقل إلى «المزيد ← المنصات» لاختيار المنصة النشطة."));

        _body.Children.Add(BuildHelpItem(
            FaGlyph.Bell,
            "كيف أتحكم في الإشعارات؟",
            "افتح «المزيد ← التنبيهات والمرفقات» لتفعيل أو إيقاف التنبيهات الفورية وتجميع التنبيهات وتقرير الملخص اليومي."));

        _body.Children.Add(BuildHelpItem(
            FaGlyph.Bookmark,
            "أين أجد المشاريع المحفوظة؟",
            "من «المزيد ← المحفوظات». يمكنك إزالة أي مشروع بالسحب أو بالضغط على أيقونة الحفظ مع إمكانية التراجع فورًا."));

        _body.Children.Add(BuildHelpItem(
            FaGlyph.ShieldHalved,
            "كيف أمسح بياناتي المحلية؟",
            "من «المزيد ← مسح البيانات المحلية» سيُطلب منك التأكيد قبل حذف المشاريع المؤرشفة والمحفوظات من الجهاز."));

        _body.Children.Add(BuildMetaLabel($"{ChannelIdentity.BaseAppName} — مركز المساعدة"));
    }

    private View BuildDocLinkRow(FaGlyph icon, string title, string targetDoc)
    {
        var glyph = new FaIcon
        {
            Icon = icon,
            FontSize = 15,
            WidthRequest = 22,
            VerticalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var label = new Label
        {
            Text = title,
            FontFamily = "TajawalBold",
            FontSize = 13.5,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var chevron = new FaIcon
        {
            Icon = FaGlyph.ChevronLeft,
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
        };
        chevron.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            Children = { glyph, label, chevron },
        };
        Grid.SetColumn(label, 1);
        Grid.SetColumn(chevron, 2);

        var row = new PressableRow
        {
            IsCard = false,
            MinimumHeightRequest = 50,
            Padding = new Thickness(14, 10),
            StrokeShape = new RoundRectangle { CornerRadius = 0 },
            Content = grid,
        };
        row.Tapped += (_, _) =>
        {
            _haptics?.Selection();
            Doc = targetDoc;
        };
        SemanticProperties.SetDescription(row, title);
        return row;
    }

    private static View InfoValueRow(string labelText, string valueText, string valueToken)
    {
        var label = new Label
        {
            Text = labelText,
            FontFamily = "TajawalBold",
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var value = new Label
        {
            Text = valueText,
            FontFamily = "TajawalBold",
            FontSize = 12.5,
            HorizontalTextAlignment = TextAlignment.End,
            LineBreakMode = LineBreakMode.WordWrap,
            VerticalOptions = LayoutOptions.Center,
        };
        value.SetDynamicResource(Label.TextColorProperty, valueToken);

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 12,
            MinimumHeightRequest = 48,
            Padding = new Thickness(14, 10),
            Children = { label, value },
        };
        Grid.SetColumn(value, 1);
        return grid;
    }

    private static View BuildHelpItem(FaGlyph icon, string question, string answer)
    {
        var glyph = new FaIcon
        {
            Icon = icon,
            FontSize = 15,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
        };
        glyph.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var tile = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            VerticalOptions = LayoutOptions.Start,
            Content = glyph,
        };
        tile.SetDynamicResource(BackgroundColorProperty, "BrandSoft");

        var qLabel = new Label
        {
            Text = question,
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
        };
        qLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var aLabel = BuildBodyText(answer);

        var content = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 12,
            Children =
            {
                tile,
                new VerticalStackLayout { Spacing = 4, Children = { qLabel, aLabel } },
            },
        };
        Grid.SetColumn((BindableObject)content.Children[1], 1);

        return BuildCard(new Thickness(14), content);
    }

    private static Border BuildSectionsCard((string Heading, string[] Paras, string[]? Items)[] sections)
    {
        var flow = new VerticalStackLayout { Spacing = 8 };
        foreach (var (heading, paras, items) in sections)
        {
            var headingLabel = new Label
            {
                Text = heading,
                FontFamily = "TajawalExtraBold",
                FontSize = 13.5,
                Margin = new Thickness(0, 4, 0, 0),
            };
            headingLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
            flow.Children.Add(headingLabel);

            foreach (var p in paras)
            {
                flow.Children.Add(BuildBodyText(p));
            }

            if (items is not null)
            {
                var list = new VerticalStackLayout { Spacing = 5, Padding = new Thickness(0, 0, 14, 0) };
                foreach (var item in items)
                {
                    list.Children.Add(BuildBullet(item));
                }

                flow.Children.Add(list);
            }
        }

        return BuildCard(new Thickness(16, 14), flow);
    }

    private static Border BuildGroupCard(IReadOnlyList<View> rows)
    {
        var stack = new VerticalStackLayout { Spacing = 0 };
        for (var i = 0; i < rows.Count; i++)
        {
            stack.Children.Add(rows[i]);
            if (i < rows.Count - 1)
            {
                var divider = new BoxView { HeightRequest = 1 };
                divider.SetDynamicResource(BoxView.ColorProperty, "Hairline");
                stack.Children.Add(divider);
            }
        }

        return BuildCard(0, stack);
    }

    private static Border BuildCard(Thickness padding, View content)
    {
        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = padding,
            Content = content,
        };
        card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
        card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        return card;
    }

    private static Label BuildBullet(string item)
    {
        var label = BuildBodyText(string.Empty);
        var formatted = new FormattedString();
        formatted.Spans.Add(new Span { Text = "• " });

        var colon = item.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0)
        {
            formatted.Spans.Add(new Span { Text = item[..(colon + 1)] + " ", FontFamily = "TajawalBold" });
            formatted.Spans.Add(new Span { Text = item[(colon + 1)..].TrimStart() });
        }
        else
        {
            formatted.Spans.Add(new Span { Text = item });
        }

        label.FormattedText = formatted;
        return label;
    }

    private static Label BuildBodyText(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "Tajawal",
            FontSize = 12.5,
            LineHeight = 1.65,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextSecondaryStrong");
        return label;
    }

    private static Label BuildMetaLabel(string text)
    {
        var label = new Label
        {
            Text = text,
            FontFamily = "Tajawal",
            FontSize = 11,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
        };
        label.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        return label;
    }
}
