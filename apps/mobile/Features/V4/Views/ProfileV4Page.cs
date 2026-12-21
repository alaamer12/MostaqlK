using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;
using MostaqlK.Core.Navigation;
using MostaqlK.Features.Chrome;
using MostaqlK.Features.Design;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>profile.html</c> parity: pushed «ملفي» screen — pf-bar (back pill + centered title + edit
/// action), hero card (avatar with status dot + camera badge, name/handle, rating chips), stats
/// strip, skills group, linked-platforms group, and the doc-meta footer. <c>?state=guest</c>
/// (parity-state «guest») renders the incomplete-profile card instead.
/// </summary>
public sealed class ProfileV4Page : ContentPage
{
    private static readonly (string Id, string Name, string Tile, string Bg, string On)[] Sources =
    [
        ("mostaql", "مستقل", "م", "#2386C8", "#FFFFFF"),
        ("nafezly", "نفذلي", "ن", "#FFA200", "#3A2A00"),
        ("upwork", "Upwork", "U", "#14A800", "#FFFFFF"),
        ("harifa", "حريف", "ح", "#7C3AED", "#FFFFFF"),
    ];

    private static readonly string[] Skills =
        ["تصميم واجهات", "Flutter", "Python", "أتمتة", "كتابة محتوى", "تدقيق حسابات"];

    public ProfileV4Page()
    {
        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
#if ANDROID
        ParityChrome.Apply(this);
#endif
        Content = Build();
    }

    private View Build()
    {
        var guest = MobileStartupNavigation.ParityState is "guest" or "profile-guest";
        var body = guest ? BuildGuest() : BuildRegistered();
        var scroll = new ScrollView { Content = body };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { BuildBar(), scroll },
        };
        Microsoft.Maui.Controls.Grid.SetRow(scroll, 1);
        return root;
    }

    // ---------- .pf-bar ----------

    private View BuildBar()
    {
        var bar = new Grid
        {
            BackgroundColor = V4.Surface,
            Padding = new Thickness(14, 12),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };

        var back = new Border
        {
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = V4.Surface2,
            Padding = new Thickness(12, 7),
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new FaIcon { Icon = FaGlyph.ArrowRight, FontSize = 13, TextColor = V4.Ink1, VerticalOptions = LayoutOptions.Center },
                    new Label { Text = "رجوع", FontFamily = V4.FontBold, FontSize = 12.5, TextColor = V4.Ink1, VerticalOptions = LayoutOptions.Center },
                },
            },
        };
        var backTap = new TapGestureRecognizer();
        backTap.Tapped += async (_, _) => await GoBackAsync();
        back.GestureRecognizers.Add(backTap);
        bar.Children.Add(back);

        var title = new Label
        {
            Text = "ملفي",
            FontFamily = V4.FontExtraBold,
            FontSize = 14.5,
            TextColor = V4.Ink1,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        bar.Children.Add(title);
        Microsoft.Maui.Controls.Grid.SetColumn(title, 1);

        // .icon-btn — 36px transparent ink-3 glyph button.
        var edit = V4Kit.IconButton(FaGlyph.Pen, () => _ = GoToRouteAsync("ProfileEditPage"), size: 15);
        edit.WidthRequest = 36;
        edit.HeightRequest = 36;
        Microsoft.Maui.Controls.Grid.SetColumn(edit, 2);
        bar.Children.Add(edit);

        var hairline = new BoxView { HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.End };
        Microsoft.Maui.Controls.Grid.SetColumnSpan(hairline, 3);
        bar.Children.Add(hairline);
        return bar;
    }

    // ---------- registered profile ----------

    private View BuildRegistered()
    {
        var body = new VerticalStackLayout { Padding = new Thickness(14), Spacing = 14 };

        // .pf-hero — avatar + name/handle/chips.
        var hero = V4Kit.Card();
        hero.Padding = new Thickness(18, 20);
        var heroRow = new HorizontalStackLayout { Spacing = 16 };
        heroRow.Children.Add(BuildAvatar());
        var info = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
        info.Children.Add(new Label
        {
            Text = "مستخدم Mostaqlk",
            FontFamily = V4.FontBlack,
            FontSize = 19,
            TextColor = V4.Ink1,
        });
        info.Children.Add(new Label
        {
            Text = "@mostaqlk-user · عضو منذ 2025",
            FontFamily = V4.FontRegular,
            FontSize = 12,
            TextColor = V4.Ink3,
            Margin = new Thickness(0, 2, 0, 0),
        });
        var chips = new HorizontalStackLayout { Spacing = 6, Margin = new Thickness(0, 9, 0, 0) };
        chips.Children.Add(AvatarChip(new FaIcon { Icon = FaGlyph.Star, FontSize = 9, TextColor = V4.BrandInk }, "4.8"));
        chips.Children.Add(V4Kit.SkillChip("12 إنجازًا"));
        chips.Children.Add(new Border
        {
            BackgroundColor = V4.Soft(V4.Positive, 0.14),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            Padding = new Thickness(8, 2),
            Content = new Label { Text = "متاح الآن", FontFamily = V4.FontBold, FontSize = 11, TextColor = V4.Positive },
        });
        info.Children.Add(chips);
        heroRow.Children.Add(info);
        hero.Content = heroRow;
        body.Children.Add(hero);

        // .pf-stats — three-cell strip.
        var stats = new Grid { ColumnSpacing = 8 };
        stats.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        stats.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        stats.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        AddStat(stats, 0, "98", "مشروع متابَع");
        AddStat(stats, 1, "12", "مشروع منجز");
        AddStat(stats, 2, "64%", "نسبة الترشيح");
        body.Children.Add(stats);

        // المهارات — field label + wrapped skill chips in a group card.
        // Mockup wraps label+group in one section div (6px label margin, not the 14px body gap).
        var skillsSection = new VerticalStackLayout { Spacing = 0 };
        var skillsLabel = V4Kit.FieldLabel("المهارات");
        skillsLabel.Margin = new Thickness(4, 0, 4, 6);
        skillsSection.Children.Add(skillsLabel);
        var skillsCard = V4Kit.Card();
        skillsCard.Padding = new Thickness(14, 12);
        // The skills group reuses .settings-group chrome → 16px radius, not the 18px card default.
        skillsCard.StrokeShape = new RoundRectangle { CornerRadius = 16 };
        var skillsWrap = new FlexLayout { Wrap = FlexWrap.Wrap };
        foreach (var s in Skills)
        {
            var chip = V4Kit.SkillChip(s);
            chip.Margin = new Thickness(0, 0, 7, 7);
            skillsWrap.Children.Add(chip);
        }
        skillsCard.Content = skillsWrap;
        skillsSection.Children.Add(skillsCard);
        body.Children.Add(skillsSection);

        // المنصات المرتبطة — settings group of source rows.
        var platformsSection = new VerticalStackLayout { Spacing = 0 };
        var platformsLabel = V4Kit.FieldLabel("المنصات المرتبطة");
        platformsLabel.Margin = new Thickness(4, 0, 4, 6);
        platformsSection.Children.Add(platformsLabel);
        var group = new VerticalStackLayout { Spacing = 0 };
        for (var i = 0; i < Sources.Length; i++)
        {
            group.Children.Add(BuildSourceRow(Sources[i], last: i == Sources.Length - 1));
        }
        platformsSection.Children.Add(V4Kit.SettingsGroup([group]));
        body.Children.Add(platformsSection);

        body.Children.Add(new Label
        {
            Text = "Mostaqlk — الإصدار 4.0.0 · Mobile",
            FontFamily = V4.FontRegular,
            FontSize = 11,
            TextColor = V4.Ink3,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 2),
        });
        return body;
    }

    private static void AddStat(Grid stats, int col, string value, string caption)
    {
        var cell = new Border
        {
            BackgroundColor = V4.Surface2,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Padding = new Thickness(8, 11),
            Content = new VerticalStackLayout
            {
                Spacing = 0,
                Children =
                {
                    new Label { Text = value, FontFamily = V4.FontBlack, FontSize = 17, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center },
                    new Label { Text = caption, FontFamily = V4.FontBold, FontSize = 10.5, TextColor = V4.Ink3, HorizontalTextAlignment = TextAlignment.Center },
                },
            },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(cell, col);
        stats.Children.Add(cell);
    }

    private static Border AvatarChip(View leading, string text) => new()
    {
        BackgroundColor = V4.BrandSoft,
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 6 },
        Padding = new Thickness(8, 2),
        Content = new HorizontalStackLayout
        {
            Spacing = 4,
            Children = { leading, new Label { Text = text, FontFamily = V4.FontBold, FontSize = 11, TextColor = V4.BrandInk, VerticalOptions = LayoutOptions.Center } },
        },
    };

    private View BuildSourceRow((string Id, string Name, string Tile, string Bg, string On) s, bool last)
    {
        var row = new Grid
        {
            ColumnSpacing = 10,
            Padding = new Thickness(12, 10),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        row.Children.Add(new Border
        {
            WidthRequest = 32,
            HeightRequest = 32,
            BackgroundColor = Color.FromArgb(s.Bg),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            Content = new Label
            {
                Text = s.Tile,
                FontFamily = V4.FontExtraBold,
                FontSize = 14,
                TextColor = Color.FromArgb(s.On),
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            },
        });
        var names = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = s.Name, FontFamily = V4.FontBold, FontSize = 13, TextColor = V4.Ink1 },
                new Label { Text = $"{s.Id}.com · يعمل", FontFamily = V4.FontMedium, FontSize = 11, TextColor = V4.Ink3 },
            },
        };
        row.Children.Add(names);
        Microsoft.Maui.Controls.Grid.SetColumn(names, 1);
        var check = new FaIcon { Icon = FaGlyph.CircleCheck, FontSize = 13, TextColor = V4.Positive, VerticalOptions = LayoutOptions.Center };
        row.Children.Add(check);
        Microsoft.Maui.Controls.Grid.SetColumn(check, 2);

        if (!last)
        {
            var hairline = new BoxView { HeightRequest = 1, Color = V4.Line, VerticalOptions = LayoutOptions.End };
            Microsoft.Maui.Controls.Grid.SetColumnSpan(hairline, 3);
            row.Children.Add(hairline);
        }
        return row;
    }

    // ---------- .pf-avatar — 76px circle + status dot + camera badge ----------

    private View BuildAvatar()
    {
        var host = new Grid
        {
            WidthRequest = 76,
            HeightRequest = 76,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        var avatar = new Border
        {
            WidthRequest = 76,
            HeightRequest = 76,
            Stroke = V4.Brand,
            StrokeThickness = 3,
            StrokeShape = new RoundRectangle { CornerRadius = 38 },
            BackgroundColor = V4.BrandSoft,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = AvatarContent(),
        };
        Microsoft.Maui.Controls.Grid.SetRowSpan(avatar, 1);
        host.Children.Add(avatar);

        // pf-dot — green status badge outside the ring at bottom-inline-end (physical left in RTL).
        host.Children.Add(new Border
        {
            WidthRequest = 16,
            HeightRequest = 16,
            BackgroundColor = V4.Positive,
            Stroke = V4.Surface,
            StrokeThickness = 3,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(-5, 0, 0, -5),
        });

        // pf-cam — dark camera badge outside the ring at bottom-inline-start (physical right in RTL).
        host.Children.Add(new Border
        {
            WidthRequest = 24,
            HeightRequest = 24,
            BackgroundColor = V4.Ink1,
            Stroke = V4.Surface,
            StrokeThickness = 2.5,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, -5, -5),
            Content = new FaIcon { Icon = FaGlyph.Camera, FontSize = 10, TextColor = V4.BgApp },
        });
        return host;
    }

    private View AvatarContent()
    {
        // Default variant 'photo' → the mockup's bundled avatar SVG, rasterized 1:1.
        return new Image
        {
            Source = "v4_profile_avatar.png",
            Aspect = Aspect.AspectFill,
            WidthRequest = 70,
            HeightRequest = 70,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
    }

    private sealed class DashedCircleDrawable(Color fill, Color stroke) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = fill;
            canvas.FillEllipse(1, 1, dirtyRect.Width - 2, dirtyRect.Height - 2);
            canvas.StrokeColor = stroke;
            canvas.StrokeSize = 2;
            canvas.StrokeDashPattern = new[] { 4f, 3f };
            canvas.DrawEllipse(1, 1, dirtyRect.Width - 2, dirtyRect.Height - 2);
            canvas.StrokeDashPattern = null;
        }

        public bool IsOpaque => false;
    }

    // ---------- guest ----------

    private View BuildGuest()
    {
        var body = new VerticalStackLayout { Padding = new Thickness(14), Spacing = 14 };

        var card = V4Kit.Card();
        card.Padding = new Thickness(22, 34, 22, 30);
        var inner = new VerticalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.Center,
        };
        var glyph = new Grid { WidthRequest = 74, HeightRequest = 74, Margin = new Thickness(0, 0, 0, 6) };
        glyph.Children.Add(new GraphicsView
        {
            WidthRequest = 74,
            HeightRequest = 74,
            Drawable = new DashedCircleDrawable(V4.BrandSoft, V4.Line),
        });
        glyph.Children.Add(new FaIcon
        {
            Icon = FaGlyph.User,
            FontSize = 28,
            TextColor = V4.BrandInk,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        });
        inner.Children.Add(glyph);
        inner.Children.Add(new Label { Text = "ملفك غير مكتمل", FontFamily = V4.FontBlack, FontSize = 17, TextColor = V4.Ink1, HorizontalTextAlignment = TextAlignment.Center });
        inner.Children.Add(new Label
        {
            Text = "لم يتم تسجيل ملف شخصي بعد. بياناتك المحلية (المشاريع المقروءة والإعدادات) محفوظة على هذا الجهاز فقط.",
            FontFamily = V4.FontRegular,
            FontSize = 12.5,
            LineHeight = 1.8,
            TextColor = V4.Ink2,
            MaxLines = 4,
            WidthRequest = 260,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10),
        });
        var primary = V4Kit.PrimaryButton("إنشاء ملف أو تسجيل الدخول", onTap: () => _ = GoToRouteAsync("OnboardingV4Page"));
        inner.Children.Add(primary);
        var ghost = new Border
        {
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            BackgroundColor = V4.Surface,
            Padding = new Thickness(12, 0),
            HeightRequest = 36,
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new FaIcon { Icon = FaGlyph.Camera, FontSize = 11, TextColor = V4.Ink2, VerticalOptions = LayoutOptions.Center },
                    new Label { Text = "تخصيص صورة الملف", FontFamily = V4.FontBold, FontSize = 12, TextColor = V4.Ink2, VerticalOptions = LayoutOptions.Center },
                },
            },
        };
        ghost.HorizontalOptions = LayoutOptions.Fill;
        inner.Children.Add(ghost);
        card.Content = inner;
        body.Children.Add(card);

        var group = V4Kit.SettingsGroup(
        [
            SettingsRowGo("//MorePage", "الانتقال إلى الإعدادات"),
        ]);
        body.Children.Add(group);
        return body;
    }

    private static Grid SettingsRowGo(string route, string label)
    {
        var row = new Grid
        {
            ColumnSpacing = 10,
            Padding = new Thickness(14, 12),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        var rowLabel = new Label
        {
            Text = label,
            FontFamily = V4.FontBold,
            FontSize = 13,
            TextColor = V4.Ink1,
            VerticalOptions = LayoutOptions.Center,
        };
        row.Children.Add(rowLabel);
        var chevron = new FaIcon { Icon = FaGlyph.ChevronLeft, FontSize = 11, TextColor = V4.Ink3, VerticalOptions = LayoutOptions.Center };
        row.Children.Add(chevron);
        Microsoft.Maui.Controls.Grid.SetColumn(chevron, 1);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await GoToRouteAsync(route);
        row.GestureRecognizers.Add(tap);
        return row;
    }

    private static async Task GoBackAsync()
    {
        try
        {
            if (Shell.Current is { } shell && shell.Navigation.NavigationStack.Count > 1)
            {
                await shell.GoToAsync("..");
            }
            else if (Shell.Current is { } s)
            {
                await s.GoToAsync("//MainWindowPage");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfileV4Page.GoBack"), ex);
        }
    }

    private static async Task GoToRouteAsync(string route)
    {
        try
        {
            _ = AppRoutes.NavigateAsync(AppRoutePath.From(PlainString.From(route)));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("ProfileV4Page.GoTo"), ex);
        }
    }
}
