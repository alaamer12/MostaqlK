using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Features.Chrome;

namespace MostaqlK.Features.Design;

/// <summary>
/// Widget factories mirroring the mockup's shared classes (v4.css + v4-shell.js buildCardHTML):
/// cards, section headings, score pills, skill chips, project rows, switches, bottom sheets.
/// Every factory reads <see cref="V4"/> colors at build time; callers repaint via
/// <see cref="V4Refresh"/> when the theme changes.
/// </summary>
public static class V4Kit
{
    public const double CardRadius = 18;
    public const double RowRadius = 13;

    /// <summary>.v4-card — surface card, 1px line border, 18px radius.</summary>
    public static Border Card() => new()
    {
        BackgroundColor = V4.Surface,
        Stroke = V4.Line,
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = CardRadius },
    };

    /// <summary>.section-heading — bold ink-1 row, optional trailing muted label.</summary>
    public static View SectionHeading(string text, string? trailing = null)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(2, 0, 2, 0),
        };
        row.Children.Add(new Label
        {
            Text = text,
            FontFamily = V4.FontExtraBold,
            FontSize = 14,
            TextColor = V4.Ink1,
            VerticalOptions = LayoutOptions.Center,
        });
        if (trailing is not null)
        {
            row.Children.Add(new Label
            {
                Text = trailing,
                FontFamily = V4.FontMedium,
                FontSize = 11.5,
                TextColor = V4.Ink3,
                VerticalOptions = LayoutOptions.Center,
            });
            Grid.SetColumn((BindableObject)row.Children[1], 1);
        }
        return row;
    }

    /// <summary>.score-pill — bare 0–100 pill on the brand scale; band drives fill.</summary>
    public static Border ScorePill(int score, string? state = null)
    {
        var band = score >= 75 ? "high" : score >= 45 ? "mid" : "low";
        var (bg, fg, border) = band switch
        {
            "high" => (V4.Brand, V4.BrandOn, V4.Brand),
            "mid" => (V4.BrandSoft, V4.BrandInk, V4.Brand),
            _ => (V4.Surface2, V4.Ink2, V4.Line),
        };
        var pill = new Border
        {
            BackgroundColor = bg,
            Stroke = border,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            Padding = new Thickness(7, 1.5),
            MinimumWidthRequest = 30,
            Content = new Label
            {
                Text = score.ToString(System.Globalization.CultureInfo.InvariantCulture),
                FontFamily = V4.FontExtraBold,
                FontSize = 11.5,
                TextColor = fg,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            },
        };
        if (state is "awarded" or "closed")
        {
            pill.Opacity = 0.45;
        }
        return pill;
    }

    /// <summary>.skill-chip — brand-soft tag.</summary>
    public static Border SkillChip(string text) => new()
    {
        HorizontalOptions = LayoutOptions.Start,
        BackgroundColor = V4.BrandSoft,
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 6 },
        Padding = new Thickness(8, 2),
        Content = new Label
        {
            Text = text,
            FontFamily = V4.FontBold,
            FontSize = 11,
            TextColor = V4.BrandInk,
        },
    };

    /// <summary>The diagonal «جديد» ribbon pinned to a card's physical top-left corner.</summary>
    public static View NewRibbon()
    {
        var label = new Label
        {
            Text = "جديد",
            FontFamily = V4.FontExtraBold,
            FontSize = 9.5,
            TextColor = V4.BrandOn,
            HorizontalTextAlignment = TextAlignment.Center,
            WidthRequest = 72,
            HeightRequest = 16,
            Rotation = -45,
            TranslationX = -14,
            TranslationY = 24,
        };
        var ribbon = new Border
        {
            WidthRequest = 54,
            HeightRequest = 54,
            StrokeThickness = 0,
            BackgroundColor = V4.Brand,
            // .new-ribbon is pinned with physical `left: 0` — under the RTL page flow
            // LayoutOptions.Start resolves to the physical RIGHT, so End is used for the
            // physical-left corner (the app shell is Arabic RTL).
            FlowDirection = FlowDirection.LeftToRight,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Content = label,
        };
        return ribbon;
    }

    /// <summary>
    /// One feed row (.project-card.unread / .read): title + score pill head, optional desc +
    /// skill chips + fail bar (unread), meta row (budget · client · time). Tapping raises
    /// <paramref name="onTap"/>.
    /// </summary>
    public static View ProjectCard(V4ProjectModel p, Action? onTap = null)
    {
        var card = new Grid
        {
            BackgroundColor = p.Unread ? V4.UnreadCardBg : V4.Surface,
            Padding = new Thickness(15, 13),
        };

        var body = new VerticalStackLayout { Spacing = 0 };

        // card-head: title (start) + score pill (end). Unread reserves left space for the ribbon.
        var head = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            // .project-card.unread .card-head { padding-left: 36px } reserves room for the
            // diagonal ribbon on the PHYSICAL left. Under the RTL flow direction MAUI mirrors
            // Thickness.Left to the physical right, so the reservation goes on .Right.
            Padding = new Thickness(0, 0, p.Unread ? 36 : 0, 0),
            ColumnSpacing = 8,
        };
        head.Children.Add(new Label
        {
            Text = p.Title,
            FontFamily = p.Unread ? V4.FontExtraBold : V4.FontBold,
            FontSize = 14.5,
            // Android multiplies the font's hhea line height (1.20 for Tajawal) by LineHeight,
            // so the CSS line-height 1.38 maps to 1.38/1.20 ≈ 1.15 — not the raw CSS value.
            LineHeight = 1.15,
            MaxLines = p.Unread ? 2 : 1,
            LineBreakMode = p.Unread ? LineBreakMode.WordWrap : LineBreakMode.TailTruncation,
            TextColor = p.Unread ? V4.Ink1 : V4.Ink2,
        });
        if (p.ShowScore)
        {
            var pill = ScorePill(p.Score, p.State);
            pill.VerticalOptions = LayoutOptions.Start;
            Grid.SetColumn(pill, 1);
            head.Children.Add(pill);
        }
        body.Children.Add(head);

        if (p.Unread)
        {
            if (!string.IsNullOrEmpty(p.Desc))
            {
                body.Children.Add(new Label
                {
                    Text = p.Desc,
                    FontFamily = V4.FontRegular,
                    FontSize = 12.5,
                    TextColor = V4.Ink2,
                    Margin = new Thickness(0, 4, 0, 7),
                    MaxLines = 1,
                    LineBreakMode = LineBreakMode.TailTruncation,
                });
            }
            else
            {
                body.Children.Add(new BoxView { HeightRequest = 5 });
            }
            if (p.Skills.Count > 0)
            {
                var chips = new HorizontalStackLayout { Spacing = 6 };
                foreach (var skill in p.Skills.Take(2))
                {
                    chips.Children.Add(SkillChip(skill));
                }
                chips.Margin = new Thickness(0, 0, 0, 8);
                body.Children.Add(chips);
            }
        }
        else if (p.Status == "failed")
        {
            body.Children.Add(FailBar());
        }

        // card-meta: budget (ltr, green bold) · client · time.
        var meta = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
            },
            // CSS sibling margins collapse (max, not sum): unread rows already get their gap
            // from .card-desc/.card-chips bottom margins, so only read rows need the 6px here.
            Margin = new Thickness(0, p.Unread ? 0 : 6, 0, 0),
        };
        meta.Children.Add(new Label
        {
            Text = p.Budget,
            FontFamily = p.Status == "failed" ? V4.FontRegular : V4.FontExtraBold,
            FontSize = 11.5,
            TextColor = p.Status == "failed" ? V4.Ink3 : V4.Positive,
            FlowDirection = FlowDirection.LeftToRight,
        });
        meta.Children.Add(new Label
        {
            Text = $"{p.Client} · {p.Time}",
            FontFamily = V4.FontRegular,
            FontSize = 11.5,
            TextColor = V4.Ink3,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1,
        });
        Grid.SetColumn((BindableObject)meta.Children[1], 1);
        body.Children.Add(meta);

        card.Children.Add(body);
        if (p.Unread)
        {
            card.Children.Add(NewRibbon());
        }

        if (onTap is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onTap();
            card.GestureRecognizers.Add(tap);
        }
        return card;
    }

    /// <summary>.fail-bar — enrichment failure strip with retry affordance.</summary>
    public static View FailBar(Action? onRetry = null)
    {
        var retry = new Label
        {
            Text = "إعادة المحاولة",
            FontFamily = V4.FontExtraBold,
            FontSize = 11,
            TextColor = V4.BrandInk,
        };
        if (onRetry is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onRetry();
            retry.GestureRecognizers.Add(tap);
        }
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        row.Children.Add(new HorizontalStackLayout
        {
            Spacing = 5,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new FaIcon
                {
                    Icon = FaGlyph.TriangleExclamation,
                    FontSize = 11,
                    TextColor = V4.Danger,
                    VerticalOptions = LayoutOptions.Center,
                },
                new Label
                {
                    Text = "فشل الإثراء",
                    FontFamily = V4.FontBold,
                    FontSize = 11,
                    TextColor = V4.Danger,
                    VerticalOptions = LayoutOptions.Center,
                },
            },
        });
        Grid.SetColumn(retry, 1);
        row.Children.Add(retry);
        retry.VerticalOptions = LayoutOptions.Center;

        // .fail-bar: rounded 9px strip on the danger-soft wash.
        return new Border
        {
            BackgroundColor = V4.Soft(V4.Danger, V4.IsDark ? 0.14 : 0.09),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            Padding = new Thickness(10, 6),
            Margin = new Thickness(0, 7, 0, 0),
            Content = row,
        };
    }

    /// <summary>.switch — 42×24 pill toggle, brand when on.</summary>
    public static Border SwitchView(bool isOn, Action<bool>? onChanged = null)
    {
        var knob = new BoxView
        {
            WidthRequest = 18,
            HeightRequest = 18,
            CornerRadius = 9,
            Color = Colors.White,
            HorizontalOptions = isOn ? LayoutOptions.End : LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(3),
        };
        var track = new Border
        {
            WidthRequest = 42,
            HeightRequest = 24,
            StrokeThickness = 0,
            BackgroundColor = isOn ? V4.Brand : V4.Line,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Padding = new Thickness(0),
            Content = knob,
        };
        if (onChanged is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onChanged(!isOn);
            track.GestureRecognizers.Add(tap);
        }
        return track;
    }

    /// <summary>.settings-group — grouped card of .settings-row children (radius 16, not the
    /// 18px .v4-card radius the mockups give plain cards).</summary>
    public static Border SettingsGroup(IEnumerable<View> rows)
    {
        var stack = new VerticalStackLayout { Spacing = 0 };
        var list = rows.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            stack.Children.Add(list[i]);
            if (i < list.Count - 1)
            {
                // .settings-row border-bottom spans the full card width (no inset).
                stack.Children.Add(new BoxView
                {
                    HeightRequest = 1,
                    Color = V4.Line,
                });
            }
        }
        var card = Card();
        card.StrokeShape = new RoundRectangle { CornerRadius = 16 };
        card.Content = stack;
        return card;
    }

    private static Border WithPadding(Border card, View content)
    {
        card.Content = content;
        return card;
    }

    /// <summary>.settings-row — icon + label (+ optional value/switch) row, 12×14 padding.</summary>
    public static Grid SettingsRow(FaGlyph? icon, string label, View? trailing = null, string? value = null)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(14, 12),
            ColumnSpacing = 10,
        };
        var i = 0;
        if (icon is { } g)
        {
            row.Children.Add(new FaIcon
            {
                Icon = g,
                FontSize = 15,
                TextColor = V4.Ink2,
                VerticalOptions = LayoutOptions.Center,
            });
            i++;
        }
        row.Children.Add(new Label
        {
            Text = label,
            FontFamily = V4.FontBold,
            FontSize = 13,
            TextColor = V4.Ink1,
            VerticalOptions = LayoutOptions.Center,
        });
        Grid.SetColumn((BindableObject)row.Children[i], 1);
        if (trailing is not null)
        {
            Grid.SetColumn(trailing, 2);
            row.Children.Add(trailing);
        }
        else if (value is not null)
        {
            var v = new Label
            {
                Text = value,
                FontFamily = V4.FontMedium,
                FontSize = 12,
                TextColor = V4.Ink3,
                VerticalOptions = LayoutOptions.Center,
            };
            Grid.SetColumn(v, 2);
            row.Children.Add(v);
        }
        return row;
    }

    /// <summary>.btn-outline-brand — full-width outline action.</summary>
    public static Border OutlineButton(string text, FaGlyph? trailingIcon = null, Action? onTap = null,
        FaGlyph? leadingIcon = null)
    {
        var inner = new HorizontalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        if (leadingIcon is { } lead)
        {
            inner.Children.Add(new FaIcon
            {
                Icon = lead,
                FontSize = 11,
                TextColor = V4.BrandInk,
                VerticalOptions = LayoutOptions.Center,
            });
        }
        inner.Children.Add(new Label
        {
            Text = text,
            FontFamily = V4.FontExtraBold,
            FontSize = 13,
            TextColor = V4.BrandInk,
        });
        if (trailingIcon is { } g)
        {
            inner.Children.Add(new FaIcon
            {
                Icon = g,
                FontSize = 12,
                TextColor = V4.BrandInk,
                VerticalOptions = LayoutOptions.Center,
            });
        }
        var btn = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Padding = new Thickness(14, 11),
            Content = inner,
        };
        if (onTap is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onTap();
            btn.GestureRecognizers.Add(tap);
        }
        return btn;
    }

    /// <summary>.btn-primary-brand — full-width solid brand action.</summary>
    public static Border PrimaryButton(string text, FaGlyph? icon = null, Action? onTap = null, bool enabled = true)
    {
        var inner = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        if (icon is { } g)
        {
            inner.Children.Add(new FaIcon
            {
                Icon = g,
                FontSize = 13,
                TextColor = V4.BrandOn,
                VerticalOptions = LayoutOptions.Center,
            });
        }
        inner.Children.Add(new Label
        {
            Text = text,
            FontFamily = V4.FontExtraBold,
            FontSize = 13.5,
            TextColor = V4.BrandOn,
        });
        var btn = new Border
        {
            BackgroundColor = V4.Brand,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Padding = new Thickness(16, 12),
            Opacity = enabled ? 1 : 0.5,
            Content = inner,
        };
        if (onTap is not null && enabled)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onTap();
            btn.GestureRecognizers.Add(tap);
        }
        return btn;
    }

    /// <summary>.icon-btn — 36×36 ghost icon button.</summary>
    public static Border IconButton(FaGlyph glyph, Action? onTap = null, double size = 15, bool regular = false)
    {
        var btn = new Border
        {
            WidthRequest = 36,
            HeightRequest = 36,
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = new FaIcon
            {
                Icon = glyph,
                Regular = regular,
                FontSize = size,
                TextColor = V4.Ink3,
            },
        };
        if (onTap is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onTap();
            btn.GestureRecognizers.Add(tap);
        }
        return btn;
    }

    /// <summary>.field-label — small muted form caption.</summary>
    public static Label FieldLabel(string text) => new()
    {
        Text = text,
        FontFamily = V4.FontBold,
        FontSize = 12,
        TextColor = V4.Ink3,
        Margin = new Thickness(0, 0, 0, 6),
    };

    /// <summary>.v4-input — sunken rounded text field chrome (Entry/Editor host).</summary>
    public static Border InputFrame(View content, double radius = 11, double? height = null) => new()
    {
        BackgroundColor = V4.Surface2,
        Stroke = V4.Line,
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = radius },
        Padding = new Thickness(12, 8),
        // Single-line .v4-input wells are ~34dp; without a fixed height the platform
        // Entry's ~44dp floor inflates the frame (HeightRequest on the Entry is only
        // a *request* — the arrange pass fills whatever the frame offers).
        HeightRequest = height ?? -1,
        Content = content,
    };

    /// <summary>.fchip — quick-filter chip; pressed state is brand-soft.</summary>
    public static Border FilterChip(string text, bool pressed, Action<bool>? onToggle = null)
    {
        var chip = new Border
        {
            HorizontalOptions = LayoutOptions.Start,
            BackgroundColor = pressed ? V4.BrandSoft : V4.Surface,
            Stroke = pressed ? V4.Brand : V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            Padding = new Thickness(12, 6),
            Content = new Label
            {
                Text = text,
                FontFamily = V4.FontBold,
                FontSize = 12,
                TextColor = pressed ? V4.BrandInk : V4.Ink2,
            },
        };
        if (onToggle is not null)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => onToggle(!pressed);
            chip.GestureRecognizers.Add(tap);
        }
        return chip;
    }
}

/// <summary>V4-styled alias of the reusable <see cref="MostaqlK.UI.PlatformComponents.SmoothToggleSwitch"/>.</summary>
public sealed class V4Switch : MostaqlK.UI.PlatformComponents.SmoothToggleSwitch
{
    public V4Switch()
    {
        OnColor = V4.Brand;
        OffColor = V4.Line;
        ThumbColor = Colors.White;
    }
}

/// <summary>Mockup project-card data (v4-shell.js SOURCES[].projects entries).</summary>
public sealed record V4ProjectModel(
    string Title,
    string Desc,
    IReadOnlyList<string> Skills,
    string Budget,
    string Client,
    string Time,
    int Score,
    bool Unread,
    string Status = "enriched",
    string? State = null,
    bool ShowScore = true);
