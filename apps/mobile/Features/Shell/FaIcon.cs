using Microsoft.Maui.Controls;

namespace MostaqlK.Features.Chrome;

/// <summary>
/// FontAwesome 6 Free glyph rendered through the bundled <c>fa-solid-900</c>/<c>fa-regular-400</c>
/// fonts — the same icon font the HTML mockups use, so glyph shapes match pixel-for-pixel instead
/// of approximating them with raster assets. Codepoints come from the FA 6.5.2 CSS mapping.
/// </summary>
public class FaIcon : Label
{
    public static readonly BindableProperty IconProperty = BindableProperty.Create(
        nameof(Icon), typeof(FaGlyph), typeof(FaIcon), FaGlyph.Xmark,
        propertyChanged: (b, _, n) => ((FaIcon)b).ApplyGlyph());

    public static readonly BindableProperty RegularProperty = BindableProperty.Create(
        nameof(Regular), typeof(bool?), typeof(FaIcon), null,
        propertyChanged: (b, _, _) => ((FaIcon)b).ApplyFont());

    public FaGlyph Icon
    {
        get => (FaGlyph)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>Override the glyph's default FA weight; null keeps the mockup's own style.</summary>
    public bool? Regular
    {
        get => (bool?)GetValue(RegularProperty);
        set => SetValue(RegularProperty, value);
    }

    public FaIcon()
    {
        FontSize = 15;
        HorizontalTextAlignment = TextAlignment.Center;
        VerticalTextAlignment = TextAlignment.Center;
        ApplyFont();
        ApplyGlyph();
    }

    private void ApplyFont()
    {
        var (_, isRegular) = FaGlyphs.Get(Icon);
        FontFamily = (Regular ?? isRegular) ? "FARegular" : "FASolid";
    }

    private void ApplyGlyph()
    {
        var (codePoint, _) = FaGlyphs.Get(Icon);
        Text = char.ConvertFromUtf32(codePoint);
        ApplyFont();
    }
}

/// <summary>Icon names used by the mobile design mockups (design/surfaces/mobile).</summary>
public enum FaGlyph
{
    House, ListCheck, Bars, Bell, Moon, Sun, User, CircleUser,
    ChevronDown, ChevronLeft, ChevronRight, ArrowLeft, ArrowRight,
    ArrowUpRightFromSquare, ArrowUpFromBracket, Rotate, RightFromBracket,
    MagnifyingGlass, MagnifyingGlassChart, Sliders, Filter,
    Trash, TrashCan, Download, ShareNodes, Share, ShareFromSquare,
    CircleCheck, Clock, Circle, Plus, Xmark, CircleXmark, Image, Paperclip, PaperPlane,
    FileLines, Code, Database, Language, BoxArchive,
    GaugeHigh, Pause, Play, Plug, Users, UserCheck, UserPlus, UserGroup, UserLock, UserShield,
    Gear, CircleInfo, Star, StarHalfStroke, Heart, Bookmark, BookmarkCheck,
    Ellipsis, EllipsisVertical, GripLines, LayerGroup, Globe,
    Wifi, WifiSlash, TriangleExclamation, Check, CheckDouble, Envelope,
    LocationDot, Briefcase, Bolt, FloppyDisk, Pen, Camera,
    CircleQuestion, ShieldHalved, ChartLine, ChartSimple, Clone, Link,
    Eye, EyeSlash, Percent, MoneyBill, HourglassHalf, Signal, Newspaper,
    RectangleList, DiagramProject, CommentDots, ThumbsUp, ThumbsDown, Flag,
    Building, BuildingColumns, Calendar, Palette, MobileScreenButton,
    Inbox, Tray, FolderOpen, Spinner, WandMagicSparkles, Robot, Lightbulb, CircleNotch,
    BellSlash, MessageLines, NoteSticky, Comments, Hashtag, CircleHalfStroke,
    UpDownLeftRight, SortUp, SortDown, ArrowsSpin, RotateRight, RotateLeft,
    Wrench, Key, Lock, Unlock, CirclePlus, CircleMinus,
    Github, Gitlab, Bitbucket, Linkedin, Twitter, XTwitter, Facebook,
    Instagram, Youtube, Tiktok, Telegram, Whatsapp, Snapchat, Pinterest,
    Reddit, Discord, Twitch, Android, Apple, AppStore, GooglePlay,
    Microsoft, Windows, Linux, Ubuntu, Debian, Fedora, RaspberryPi,
}

/// <summary>FA 6.5.2 codepoint + default style for each <see cref="FaGlyph"/>.</summary>
public static class FaGlyphs
{
    /// <summary>Returns (unicode code point, isRegularWeight).</summary>
    public static (int CodePoint, bool Regular) Get(FaGlyph glyph) => glyph switch
    {
        FaGlyph.House => (0xF015, false),
        FaGlyph.ListCheck => (0xF0AE, false),
        FaGlyph.Bars => (0xF0C9, false),
        FaGlyph.Bell => (0xF0F3, true),
        FaGlyph.Moon => (0xF186, true),
        FaGlyph.Sun => (0xF185, false),
        FaGlyph.User => (0xF007, true),
        FaGlyph.CircleUser => (0xF2BD, true),
        FaGlyph.ChevronDown => (0xF078, false),
        FaGlyph.ChevronLeft => (0xF053, false),
        FaGlyph.ChevronRight => (0xF054, false),
        FaGlyph.ArrowLeft => (0xF060, false),
        FaGlyph.ArrowRight => (0xF061, false),
        FaGlyph.ArrowUpRightFromSquare => (0xF08E, false),
        FaGlyph.ArrowUpFromBracket => (0xF690, false),
        FaGlyph.Rotate => (0xF2F1, false),
        FaGlyph.RightFromBracket => (0xF2F5, false),
        FaGlyph.MagnifyingGlass => (0xF002, false),
        FaGlyph.MagnifyingGlassChart => (0xE522, false),
        FaGlyph.Sliders => (0xF1DE, false),
        FaGlyph.Filter => (0xF0B0, false),
        FaGlyph.Trash => (0xF1F8, false),
        FaGlyph.TrashCan => (0xF2ED, false),
        FaGlyph.Download => (0xF019, false),
        FaGlyph.ShareNodes => (0xF1E0, false),
        FaGlyph.Share => (0xF064, false),
        FaGlyph.ShareFromSquare => (0xF14D, false),
        FaGlyph.CircleCheck => (0xF058, true),
        FaGlyph.Clock => (0xF017, true),
        FaGlyph.Circle => (0xF111, true),
        FaGlyph.Plus => (0x002B, false),
        FaGlyph.Xmark => (0xF00D, false),
        FaGlyph.CircleXmark => (0xF057, false),
        FaGlyph.Image => (0xF03E, true),
        FaGlyph.Paperclip => (0xF0C6, false),
        FaGlyph.PaperPlane => (0xF1D8, false),
        FaGlyph.FileLines => (0xF15C, true),
        FaGlyph.Code => (0xF121, false),
        FaGlyph.Database => (0xF1C0, false),
        FaGlyph.Language => (0xF1AB, false),
        FaGlyph.BoxArchive => (0xF187, false),
        FaGlyph.GaugeHigh => (0xF625, false),
        FaGlyph.Pause => (0xF04C, false),
        FaGlyph.Play => (0xF04B, false),
        FaGlyph.Plug => (0xF1E6, false),
        FaGlyph.Users => (0xF0C0, false),
        FaGlyph.UserCheck => (0xF4FC, false),
        FaGlyph.UserPlus => (0xF234, false),
        FaGlyph.UserGroup => (0xF500, false),
        FaGlyph.UserLock => (0xF502, false),
        FaGlyph.UserShield => (0xF505, false),
        FaGlyph.Gear => (0xF013, false),
        FaGlyph.CircleInfo => (0xF05A, true),
        FaGlyph.Star => (0xF005, true),
        FaGlyph.StarHalfStroke => (0xF5C0, true),
        FaGlyph.Heart => (0xF004, true),
        FaGlyph.Bookmark => (0xF02E, true),
        FaGlyph.BookmarkCheck => (0xF705, false),
        FaGlyph.Ellipsis => (0xF141, false),
        FaGlyph.EllipsisVertical => (0xF142, false),
        FaGlyph.GripLines => (0xF58D, false),
        FaGlyph.LayerGroup => (0xF5FD, false),
        FaGlyph.Globe => (0xF0AC, false),
        FaGlyph.Wifi => (0xF1EB, false),
        FaGlyph.WifiSlash => (0xF6AB, false),
        FaGlyph.TriangleExclamation => (0xF071, false),
        FaGlyph.Check => (0xF00C, false),
        FaGlyph.CheckDouble => (0xF560, false),
        FaGlyph.Envelope => (0xF0E0, false),
        FaGlyph.LocationDot => (0xF3C5, false),
        FaGlyph.Briefcase => (0xF0B1, false),
        FaGlyph.Bolt => (0xF0E7, false),
        FaGlyph.FloppyDisk => (0xF0C7, false),
        FaGlyph.Pen => (0xF304, true),
        FaGlyph.Camera => (0xF030, false),
        FaGlyph.CircleQuestion => (0xF059, true),
        FaGlyph.ShieldHalved => (0xF3ED, false),
        FaGlyph.ChartLine => (0xF201, false),
        FaGlyph.ChartSimple => (0xE473, false),
        FaGlyph.Clone => (0xF24D, false),
        FaGlyph.Link => (0xF0C1, false),
        FaGlyph.Eye => (0xF06E, true),
        FaGlyph.EyeSlash => (0xF070, true),
        FaGlyph.Percent => (0x0025, false),
        FaGlyph.MoneyBill => (0xF0D6, false),
        FaGlyph.HourglassHalf => (0xF252, false),
        FaGlyph.Signal => (0xF012, false),
        FaGlyph.Newspaper => (0xF1EA, false),
        FaGlyph.RectangleList => (0xF022, true),
        FaGlyph.DiagramProject => (0xF542, false),
        FaGlyph.CommentDots => (0xF4AD, false),
        FaGlyph.ThumbsUp => (0xF164, false),
        FaGlyph.ThumbsDown => (0xF165, false),
        FaGlyph.Flag => (0xF024, false),
        FaGlyph.Building => (0xF1AD, false),
        FaGlyph.BuildingColumns => (0xF19C, false),
        FaGlyph.Calendar => (0xF133, false),
        FaGlyph.Palette => (0xF53F, false),
        FaGlyph.MobileScreenButton => (0xF3CD, false),
        FaGlyph.Inbox => (0xF01C, false),
        FaGlyph.Tray => (0xF2E4, false),
        FaGlyph.Spinner => (0xF110, false),
        FaGlyph.WandMagicSparkles => (0xE2CA, false),
        FaGlyph.Robot => (0xF544, false),
        FaGlyph.Lightbulb => (0xF0EB, false),
        FaGlyph.CircleNotch => (0xF1CE, true),
        FaGlyph.BellSlash => (0xF1F6, false),
        FaGlyph.FolderOpen => (0xF07C, false),
        FaGlyph.MessageLines => (0xF4AD, false),
        FaGlyph.NoteSticky => (0xF249, false),
        FaGlyph.Comments => (0xF086, false),
        FaGlyph.Hashtag => (0x0023, false),
        FaGlyph.CircleHalfStroke => (0xF042, false),
        FaGlyph.UpDownLeftRight => (0xF0B2, false),
        FaGlyph.SortUp => (0xF0DE, false),
        FaGlyph.SortDown => (0xF0DD, false),
        FaGlyph.ArrowsSpin => (0xE4BB, false),
        FaGlyph.RotateRight => (0xF01E, false),
        FaGlyph.RotateLeft => (0xF0E2, false),
        FaGlyph.Wrench => (0xF0AD, false),
        FaGlyph.Key => (0xF084, false),
        FaGlyph.Lock => (0xF023, false),
        FaGlyph.Unlock => (0xF09C, false),
        FaGlyph.CirclePlus => (0xF055, false),
        FaGlyph.CircleMinus => (0xF056, false),
        FaGlyph.Github => (0xF09B, false),
        FaGlyph.Gitlab => (0xF296, false),
        FaGlyph.Bitbucket => (0xF171, false),
        FaGlyph.Linkedin => (0xF08C, false),
        FaGlyph.Twitter => (0xF099, false),
        FaGlyph.XTwitter => (0xE61B, false),
        FaGlyph.Facebook => (0xF09A, false),
        FaGlyph.Instagram => (0xF16D, false),
        FaGlyph.Youtube => (0xF167, false),
        FaGlyph.Tiktok => (0xE07B, false),
        FaGlyph.Telegram => (0xF2C6, false),
        FaGlyph.Whatsapp => (0xF232, false),
        FaGlyph.Snapchat => (0xF2AB, false),
        FaGlyph.Pinterest => (0xF0D2, false),
        FaGlyph.Reddit => (0xF1A1, false),
        FaGlyph.Discord => (0xF392, false),
        FaGlyph.Twitch => (0xF1E8, false),
        FaGlyph.Android => (0xF17B, false),
        FaGlyph.Apple => (0xF179, false),
        FaGlyph.AppStore => (0xF36F, false),
        FaGlyph.GooglePlay => (0xF3AB, false),
        FaGlyph.Microsoft => (0xF3CA, false),
        FaGlyph.Windows => (0xF17A, false),
        FaGlyph.Linux => (0xF17C, false),
        FaGlyph.Ubuntu => (0xF7DF, false),
        FaGlyph.Debian => (0xE60B, false),
        FaGlyph.Fedora => (0xF798, false),
        FaGlyph.RaspberryPi => (0xF7BB, false),
        _ => (0xF111, false),
    };
}
