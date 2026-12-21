using MostaqlK.Features.Design;
using MostaqlK.Features.Chrome;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;
using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>info.html</c> parity: <c>.info-bar</c> back header plus the three mockup documents
/// (about / terms / privacy) rendered as <c>.v4-card</c> + <c>.settings-group</c> blocks.
/// </summary>
public sealed class InfoPage : ContentPage
{
    private readonly VerticalStackLayout _body = new() { Spacing = 14 };
    private readonly MobileBackBar _bar;

    public InfoPage()
    {
        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);

        _bar = new MobileBackBar { Title = "حول التطبيق" };
        var scroll = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14),
                Children = { _body },
            },
        };

        Content = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) },
            Children = { _bar, scroll },
        };
        Grid.SetRow(scroll, 1);

        // --parity-state=about|terms|privacy selects the mockup's ?doc= variant.
        if (MobileStartupNavigation.ParityState is "terms" or "privacy")
        {
            ShowDoc(MobileStartupNavigation.ParityState);
        }
        else
        {
            ShowAbout();
        }
    }

    private void ShowAbout()
    {
        _bar.Title = "حول التطبيق";
        _body.Children.Clear();

        var logo = new Border
        {
            WidthRequest = 52,
            HeightRequest = 52,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = V4.Brand,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            Content = new Label
            {
                Text = "M",
                FontFamily = V4.FontExtraBold,
                FontSize = 22,
                TextColor = V4.BrandOn,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            },
        };
        var titleBlock = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "Mostaqlk", FontFamily = V4.FontExtraBold, FontSize = 15, TextColor = V4.Ink1 },
                new Label { Text = "الإصدار 4.0.0 · Mobile · Source-Morph Architecture", FontFamily = V4.FontRegular, FontSize = 12, TextColor = V4.Ink3 },
            },
        };
        var card = V4Kit.Card();
        card.Padding = new Thickness(18);
        card.Content = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 14,
            Children = { logo, titleBlock },
        };
        Grid.SetColumn(titleBlock, 1);
        _body.Children.Add(card);

        // .settings-row value spans: 12.5px weight-700, per-row ink (brand-ink / ink-2).
        Label Val(string text, Color color) => new()
        {
            Text = text,
            FontFamily = V4.FontBold,
            FontSize = 12.5,
            TextColor = color,
            VerticalOptions = LayoutOptions.Center,
        };
        _body.Children.Add(V4Kit.SettingsGroup(new View[]
        {
            V4Kit.SettingsRow(null, "المنصات المدعومة", trailing: Val("4 منصات", V4.BrandInk)),
            V4Kit.SettingsRow(null, "محرك المزامنة", trailing: Val("استعلام دوري + إثراء متوازٍ", V4.Ink2)),
            V4Kit.SettingsRow(null, "قناة البناء", trailing: Val("Canary", V4.Ink2)),
        }));

        var terms = DocRow("الشروط والأحكام", () => ShowDoc("terms"));
        var privacy = DocRow("سياسة الخصوصية", () => ShowDoc("privacy"));
        _body.Children.Add(V4Kit.SettingsGroup(new View[] { terms, privacy }));
        _body.Children.Add(DocMeta("Mostaqlk — الإصدار 4.0.0 · Mobile"));
    }

    private View DocRow(string label, Action onTap)
    {
        var row = V4Kit.SettingsRow(null, label, trailing: new FaIcon { Icon = FaGlyph.ChevronLeft, FontSize = 11, TextColor = V4.Ink3 });
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => onTap();
        row.GestureRecognizers.Add(tap);
        return row;
    }

    private void ShowDoc(string doc)
    {
        _bar.Title = doc == "terms" ? "الشروط والأحكام" : "سياسة الخصوصية";
        _body.Children.Clear();

        var sections = doc == "terms"
            ? new (string Heading, string[] Paras, string[]? Items)[]
            {
                ("1. مقدمة", new[] { "تحكم هذه الشروط استخدامك لتطبيق Mostaqlk، وهو أداة لمتابعة المشاريع المستقلة على المنصات المتصلة (مستقل، نفللي، Upwork، حريف)." }, null),
                ("2. الترخيص", new[] { "يمنحك Mostaqlk ترخيصًا شخصيًا غير حصري وغير قابل للتحويل لاستخدام التطبيق على أجهزتك الخاصة فقط." }, null),
                ("3. حدود الخدمة", Array.Empty<string>(), new[]
                {
                    "الفحص الدوري هو أداة مساعدة ولا يغني عن المراجعة اليدوية.",
                    "قد تتأثر دقة النتائج بقيود المنصات أو انقطاع الاتصال.",
                    "يُمنع استخدام التطبيق في أي غرض ينتهك شروط المنصات المتصلة.",
                }),
                ("4. المحتوى", new[] { "جميع البيانات المعروضة (عناوين المشاريع، الميزانيات، بيانات العملاء) ملك لأصحابها على المنصات الأصلية، ولا يدّعي التطبيق ملكيتها." }, null),
                ("5. إخلاء المسؤولية", new[] { "يُقدَّم التطبيق «كما هو» دون أي ضمانات. لا نتحمل مسؤولية أي قرارات مهنية أو مالية تتخذها استنادًا إلى بيانات التطبيق." }, null),
                ("6. التعديلات", new[] { "قد نحدّث هذه الشروط من وقت لآخر. استمرار استخدامك للتطبيق بعد التحديث يُعد قبولًا للشروط الجديدة." }, null),
            }
            : new (string Heading, string[] Paras, string[]? Items)[]
            {
                ("1. البيانات التي نجمعها", Array.Empty<string>(), new[]
                {
                    "بيانات الحساب: بيانات تسجيل الدخول للمنصات التي تربطها بنفسك.",
                    "بيانات المشاريع: ما تستعلمه المنصات أثناء الفحص الدوري.",
                    "إعدادات التطبيق: الثيم، الوتيرة، التفضيلات — محفوظة محليًا على جهازك.",
                }),
                ("2. كيف نستخدمها", Array.Empty<string>(), new[]
                {
                    "عرض المشاريع الجديدة والإشعارات ذات الصلة.",
                    "تخصيص الوتيرة والفلاتر حسب سلوكك داخل التطبيق.",
                    "تحسين موثوقية الفحص وتقليل الاستهلاك.",
                }),
                ("3. التخزين المحلي", new[] { "البيانات المفضّلة والإعدادات تُخزَّن على جهازك فقط، ويمكنك حذفها في أي وقت من «المزيد ← مسح البيانات المحلية»." }, null),
                ("4. المشاركة مع الغير", new[] { "لا نبيع بياناتك ولا نشاركها مع أطراف ثالثة إلا بقدر ما تفرضه المنصات المتصلة لتقديم الخدمة." }, null),
                ("5. أمان البيانات", new[] { "نستخدم اتصالات مشفّرة (HTTPS) ولا نخزّن كلمات مرور المنصات على خوادمنا؛ المصادقة تتم عبر آلية المنصة نفسها." }, null),
                ("6. حقوقك", new[] { "يمكنك في أي وقت قطع الاتصال بأي منصة أو مسح كل البيانات المحلية من إعدادات التطبيق." }, null),
            };

        // .doc-section — ONE .v4-card holding every h3/p/ul block in flow order.
        var flow = new VerticalStackLayout { Spacing = 6 };
        foreach (var (heading, paras, items) in sections)
        {
            flow.Children.Add(new Label
            {
                Text = heading,
                FontFamily = V4.FontExtraBold,
                FontSize = 13.5,
                TextColor = V4.Ink1,
                Margin = new Thickness(0, 0, 0, 2),
            });
            foreach (var p in paras)
            {
                flow.Children.Add(DocText(p));
            }
            if (items is not null)
            {
                // ul { padding-inline-start: 18px } — indent bullets from the inline-start edge.
                var list = new VerticalStackLayout { Spacing = 4, Padding = new Thickness(0, 0, 18, 0) };
                foreach (var item in items)
                {
                    list.Children.Add(DocBullet(item));
                }
                flow.Children.Add(list);
            }
        }
        var card = V4Kit.Card();
        card.Padding = new Thickness(16, 14);
        card.Content = flow;
        _body.Children.Add(card);
        _body.Children.Add(DocMeta("آخر تحديث: النموذج الأولي · v4.0.0"));
    }

    /// <summary>li content — mockup wraps the lead-in («بيانات الحساب:») in <c>&lt;strong&gt;</c>.</summary>
    private static Label DocBullet(string item)
    {
        var label = DocText(string.Empty);
        var fmt = new FormattedString();
        fmt.Spans.Add(new Span { Text = "• " });
        var colon = item.IndexOf(':');
        if (colon > 0)
        {
            fmt.Spans.Add(new Span { Text = item[..(colon + 1)] + " ", FontFamily = V4.FontBold });
            fmt.Spans.Add(new Span { Text = item[(colon + 1)..].TrimStart() });
        }
        else
        {
            fmt.Spans.Add(new Span { Text = item });
        }

        label.FormattedText = fmt;
        return label;
    }

    private static Label DocText(string text) => new()
    {
        Text = text,
        FontFamily = V4.FontRegular,
        FontSize = 12.5,
        TextColor = V4.Ink2,
        LineHeight = 1.8,
        LineBreakMode = LineBreakMode.WordWrap,
    };

    private static Label DocMeta(string text) => new()
    {
        Text = text,
        FontFamily = V4.FontRegular,
        FontSize = 11,
        TextColor = V4.Ink3,
        HorizontalTextAlignment = TextAlignment.Center,
        Margin = new Thickness(0, 6, 0, 0),
    };
}
