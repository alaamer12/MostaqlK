using MostaqlK.Features.Design;
using MostaqlK.Features.Chrome;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;

namespace MostaqlK.Features.V4Screens;

/// <summary>
/// <c>profile-edit.html</c> parity: <c>.pe-bar</c> back header over an avatar picker, identity
/// fields, bio counter, skill chips, availability switch, and save/cancel actions. Values
/// persist to <see cref="Preferences"/> under the mockup's localStorage contract.
/// </summary>
public sealed class ProfileEditPage : ContentPage
{
    private const string NameKey = "mostaqlk-profile-name";
    private const string TitleKey = "mostaqlk-profile-title";
    private const string BioKey = "mostaqlk-profile-bio";
    private const string AvatarKey = "mostaqlk-profile-avatar";
    private const string SkillsKey = "mostaqlk-profile-skills";
    private const string AvailKey = "mostaqlk-profile-available";

    private readonly Entry _name;
    private readonly Entry _title;
    private readonly Editor _bio;
    private readonly Label _bioCount;
    private readonly FlexLayout _skillsWrap = new() { Wrap = FlexWrap.Wrap };
    private readonly Entry _skillInput;
    private readonly V4Switch _available;
    private readonly Border _avatarBox;
    private readonly Label _avatarLabel;
    private string _avatarMode = "photo";

    public ProfileEditPage()
    {
        Title = string.Empty;
        BackgroundColor = V4.BgApp;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);

        var bar = new MobileBackBar { Title = "ملفك الشخصي" };

        _avatarLabel = new Label
        {
            FontFamily = V4.FontBlack,
            FontSize = 26,
            TextColor = Colors.White,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };
        _avatarBox = new Border
        {
            WidthRequest = 84,
            HeightRequest = 84,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            BackgroundColor = V4.Brand,
            Content = _avatarLabel,
            HorizontalOptions = LayoutOptions.Center,
        };

        var avatarCard = V4Kit.Card();
        avatarCard.Padding = new Thickness(16);
        avatarCard.Content = new VerticalStackLayout
        {
            Spacing = 12,
            Children =
            {
                _avatarBox,
                new Label
                {
                    Text = "اضغط الصورة لتغييرها — تُحفظ على جهازك فقط",
                    FontFamily = V4.FontRegular,
                    FontSize = 11.5,
                    TextColor = V4.Ink3,
                    HorizontalTextAlignment = TextAlignment.Center,
                },
                BuildAvatarOptions(),
            },
        };

        _name = new Entry { Placeholder = "الاسم المعروض", FontFamily = V4.FontRegular, FontSize = 13, TextColor = V4.Ink1, PlaceholderColor = V4.Ink3, BackgroundColor = Colors.Transparent, HeightRequest = 18, VerticalTextAlignment = TextAlignment.Center };
        _title = new Entry { Placeholder = "المسمى أو التخصص", FontFamily = V4.FontRegular, FontSize = 13, TextColor = V4.Ink1, PlaceholderColor = V4.Ink3, BackgroundColor = Colors.Transparent, HeightRequest = 18, VerticalTextAlignment = TextAlignment.Center };
        var nameHint = new Label { Text = "الاسم مطلوب — سيظهر في ملفك وفي الترشيحات", FontFamily = V4.FontRegular, FontSize = 11, TextColor = V4.Warn };

        var identity = V4Kit.SettingsGroup(new View[]
        {
            FieldRow("الاسم المعروض", V4Kit.InputFrame(_name, height: 34)),
            FieldRow("المسمى أو التخصص", V4Kit.InputFrame(_title, height: 34)),
            new Label { Text = nameHint.Text, FontFamily = V4.FontRegular, FontSize = 11, TextColor = V4.Warn, Margin = new Thickness(14, 0, 14, 10) },
        });

        _bio = new Editor
        {
            Placeholder = "عرّف بنفسك في سطرين — خبرتك وأسلوب عملك",
            FontFamily = V4.FontRegular,
            FontSize = 13,
            TextColor = V4.Ink1,
            PlaceholderColor = V4.Ink3,
            BackgroundColor = Colors.Transparent,
            AutoSize = EditorAutoSizeOption.TextChanges,
            MaximumHeightRequest = 120,
        };
        _bioCount = new Label { FontFamily = V4.FontRegular, FontSize = 11, TextColor = V4.Ink3, HorizontalTextAlignment = TextAlignment.End };
        _bio.TextChanged += (_, e) => _bioCount.Text = $"{e.NewTextValue?.Length ?? 0}/280";

        var bioCard = V4Kit.Card();
        bioCard.Padding = new Thickness(15);
        bioCard.Content = new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                SectionTitle("نبذة"),
                V4Kit.InputFrame(_bio),
                _bioCount,
            },
        };

        _skillInput = new Entry { Placeholder = "أضف مهارة…", FontFamily = V4.FontRegular, FontSize = 12.5, TextColor = V4.Ink1, PlaceholderColor = V4.Ink3, BackgroundColor = Colors.Transparent, HeightRequest = 18, VerticalTextAlignment = TextAlignment.Center };
        var addSkill = V4Kit.OutlineButton("إضافة مهارة", FaGlyph.Plus, AddSkill);
        var skillsCard = V4Kit.Card();
        skillsCard.Padding = new Thickness(15);
        skillsCard.Content = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                SectionTitle("المهارات"),
                _skillsWrap,
                new Grid
                {
                    ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                    ColumnSpacing = 8,
                    Children =
                    {
                        V4Kit.InputFrame(_skillInput, height: 34),
                        addSkill,
                    },
                },
                new Label
                {
                    Text = "أثقل عامل في الترشيح — أضف ما تنفّذه فعلًا لا ما تقوله المنصة.",
                    FontFamily = V4.FontRegular,
                    FontSize = 11,
                    TextColor = V4.Ink3,
                },
            },
        };
        Grid.SetColumn(addSkill, 1);

        _available = new V4Switch();
        var availRow = V4Kit.SettingsRow(
            FaGlyph.CircleCheck,
            "متاح لاستقبال المشاريع",
            trailing: _available,
            value: "يظهر كشارة \"متاح الآن\" في ملفك وفي الترشيحات");
        var availCard = V4Kit.SettingsGroup(new View[] { availRow });

        // .pe-save — sticky bottom bar: cancel ghost + flex brand save, 46px radius-13.
        var cancel = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Padding = new Thickness(18, 0),
            HeightRequest = 46,
            Content = new Label
            {
                Text = "إلغاء",
                FontFamily = V4.FontExtraBold,
                FontSize = 13,
                TextColor = V4.Ink2,
                VerticalOptions = LayoutOptions.Center,
            },
        };
        var cancelTap = new TapGestureRecognizer();
        cancelTap.Tapped += (_, _) => _ = Shell.Current?.GoToAsync("..");
        cancel.GestureRecognizers.Add(cancelTap);
        var save = new Border
        {
            BackgroundColor = V4.Brand,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Padding = new Thickness(16, 0),
            HeightRequest = 46,
            Content = new HorizontalStackLayout
            {
                Spacing = 8,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    new FaIcon { Icon = FaGlyph.Check, FontSize = 12, TextColor = V4.BrandOn, VerticalOptions = LayoutOptions.Center },
                    new Label
                    {
                        Text = "حفظ الملف",
                        FontFamily = V4.FontExtraBold,
                        FontSize = 13.5,
                        TextColor = V4.BrandOn,
                        VerticalOptions = LayoutOptions.Center,
                    },
                },
            },
        };
        var saveTap = new TapGestureRecognizer();
        saveTap.Tapped += (_, _) => Save();
        save.GestureRecognizers.Add(saveTap);
        var saveBar = new Grid
        {
            BackgroundColor = V4.Surface,
            Padding = new Thickness(14, 10, 14, 12),
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 10,
            Children = { cancel, save },
        };
        Microsoft.Maui.Controls.Grid.SetColumn(save, 1);
        var saveBarLine = new BoxView { HeightRequest = 1, Color = V4.Line };
        var saveBarWrap = new VerticalStackLayout { Spacing = 0, Children = { saveBarLine, saveBar } };

        var body = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(14, 10, 14, 110),
                Spacing = 12,
                Children = { avatarCard, identity, bioCard, skillsCard, availCard },
            },
        };

        saveBarWrap.VerticalOptions = LayoutOptions.End;
        Content = new Grid
        {
            Children =
            {
                new Grid
                {
                    RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) },
                    Children = { bar, body },
                },
                saveBarWrap,
            },
        };

        Load();
    }

    private View BuildAvatarOptions()
    {
        var wrap = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center };
        foreach (var (mode, label, icon) in new (string, string, FaGlyph)[]
        {
            ("photo", "صورة من الجهاز", FaGlyph.Image),
            ("initials", "الأحرف الأولى", FaGlyph.User),
            ("icon", "أيقونة عامة", FaGlyph.CircleUser),
        })
        {
            var b = V4Kit.OutlineButton(label, icon, () => SetAvatar(mode));
            b.WidthRequest = 108;
            wrap.Children.Add(b);
        }
        return wrap;
    }

    private void SetAvatar(string mode)
    {
        _avatarMode = mode;
        _avatarBox.BackgroundColor = mode == "icon" ? V4.Ink3 : V4.Brand;
        _avatarLabel.Text = mode switch
        {
            "initials" => Preferences.Default.Get(NameKey, "أ").Trim() is { Length: > 0 } n ? n[..1] : "أ",
            "icon" => "",
            _ => Preferences.Default.Get(NameKey, "").Trim() is { Length: > 0 } n2 ? n2[..1] : "أ",
        };
        if (mode == "icon")
        {
            _avatarLabel.Text = "";
            _avatarBox.Content = new FaIcon { Icon = FaGlyph.CircleUser, FontSize = 34, TextColor = Colors.White };
        }
        else
        {
            _avatarBox.Content = _avatarLabel;
        }
    }

    private void AddSkill()
    {
        var skill = _skillInput.Text?.Trim();
        if (string.IsNullOrEmpty(skill))
        {
            return;
        }
        _skillsWrap.Children.Add(new Border
        {
            HorizontalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 0, 7, 7),
            BackgroundColor = V4.BrandSoft,
            Stroke = V4.Brand,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            Padding = new Thickness(10, 5),
            Content = new Label { Text = skill, FontFamily = V4.FontBold, FontSize = 11.5, TextColor = V4.BrandInk },
        });
        _skillInput.Text = string.Empty;
    }

    private void Save()
    {
        Preferences.Default.Set(NameKey, _name.Text ?? string.Empty);
        Preferences.Default.Set(TitleKey, _title.Text ?? string.Empty);
        Preferences.Default.Set(BioKey, _bio.Text ?? string.Empty);
        Preferences.Default.Set(AvatarKey, _avatarMode);
        Preferences.Default.Set(AvailKey, _available.IsOn);
        var skills = _skillsWrap.Children.OfType<Border>()
            .Select(b => (b.Content as Label)?.Text ?? string.Empty)
            .Where(s => s.Length > 0);
        Preferences.Default.Set(SkillsKey, string.Join("|", skills));
        _ = Shell.Current?.GoToAsync("..");
    }

    private void Load()
    {
        _name.Text = Preferences.Default.Get(NameKey, string.Empty);
        _title.Text = Preferences.Default.Get(TitleKey, string.Empty);
        _bio.Text = Preferences.Default.Get(BioKey, string.Empty);
        _bioCount.Text = $"{_bio.Text?.Length ?? 0}/280";
        _available.IsOn = Preferences.Default.Get(AvailKey, true);
        _avatarMode = Preferences.Default.Get(AvatarKey, "photo");
        foreach (var skill in Preferences.Default.Get(SkillsKey, string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            _skillsWrap.Children.Add(new Border
            {
                HorizontalOptions = LayoutOptions.Start,
                Margin = new Thickness(0, 0, 7, 7),
                BackgroundColor = V4.BrandSoft,
                Stroke = V4.Brand,
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 9 },
                Padding = new Thickness(10, 5),
                Content = new Label { Text = skill, FontFamily = V4.FontBold, FontSize = 11.5, TextColor = V4.BrandInk },
            });
        }
        SetAvatar(_avatarMode);
    }

    private static Label SectionTitle(string text) => new()
    {
        Text = text,
        FontFamily = V4.FontExtraBold,
        FontSize = 13,
        TextColor = V4.Ink1,
    };

    private static Grid FieldRow(string label, View field)
    {
        var row = new Grid
        {
            Padding = new Thickness(14, 10),
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) },
            RowSpacing = 6,
            Children =
            {
                new Label { Text = label, FontFamily = V4.FontMedium, FontSize = 12, TextColor = V4.Ink2 },
                field,
            },
        };
        Grid.SetRow(field, 1);
        return row;
    }
}
