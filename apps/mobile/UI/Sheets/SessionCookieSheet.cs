using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Storage;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Session-cookie management sheet for one source: status, Netscape-file upload,
/// paste-and-save, and clear. Talks only to <see cref="CookieStore"/> — raw cookie values
/// are never logged, toasted, or rendered.
/// </summary>
internal static class SessionCookieSheet
{
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SessionCookieSheet.Populate")]
    public static void Populate(
        MobileSheetHost host,
        CookieStore cookieStore,
        ISourceDescriptor descriptor,
        IHapticService? haptics,
        IToastService? toasts,
        Func<Task> dismissAsync)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(cookieStore);
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(dismissAsync);

        var statusDot = new Ellipse
        {
            WidthRequest = 9,
            HeightRequest = 9,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Center,
        };
        var statusLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
        };
        var detailLabel = new Label
        {
            FontFamily = "Tajawal",
            FontSize = 11.5,
            LineHeight = 1.5,
        };
        detailLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var statusTextStack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { statusLabel, detailLabel },
        };
        var statusCard = new Border
        {
            Padding = new Thickness(12, 10),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Content = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                },
                ColumnSpacing = 10,
                Children = { statusDot, statusTextStack },
            },
        };
        Grid.SetColumn(statusTextStack, 1);
        statusCard.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        host.BodyStack.Children.Add(statusCard);

        var cookieName = descriptor.SessionCookieName?.Primitive.Value ?? "Cookie";

        var pasteEditor = new AppEditor
        {
            Placeholder = $"الصق قيمة {cookieName} أو ملف Netscape كامل هنا...",
            AutoSize = EditorAutoSizeOption.TextChanges,
            MinimumHeightRequest = 76,
            MaximumHeightRequest = 140,
        };
        pasteEditor.SetDynamicResource(Editor.BackgroundColorProperty, "SurfacePage");
        var pasteBorder = new Border
        {
            Padding = new Thickness(4),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            Content = pasteEditor,
        };
        pasteBorder.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        host.BodyStack.Children.Add(pasteBorder);

        var uploadButton = BuildSheetButton("رفع ملف كوكيز (.txt)", AppButtonVariant.Secondary, async () =>
        {
            try
            {
                var result = await FilePicker.Default.PickAsync(new PickOptions
                {
                    PickerTitle = "اختر ملف الكوكيز",
                });
                if (result is null)
                {
                    return;
                }

                string? text;
                await using (var stream = await result.OpenReadAsync())
                using (var reader = new StreamReader(stream))
                {
                    text = await reader.ReadToEndAsync();
                }

                if (string.IsNullOrWhiteSpace(text))
                {
                    await ShowToast(toasts, "الملف فارغ");
                    return;
                }

                await SaveCookieAsync(cookieStore, PlainString.From(text), haptics, toasts, RefreshStatus);
                pasteEditor.Text = string.Empty;
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("SessionCookieSheet.Upload"), ex);
                await ShowToast(toasts, "تعذّر قراءة الملف");
            }
        });
        host.BodyStack.Children.Add(uploadButton);

        var saveButton = BuildSheetButton("حفظ الجلسة", AppButtonVariant.Primary, async () =>
        {
            var text = pasteEditor.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                await ShowToast(toasts, "الصق قيمة الكوكيز أولًا");
                return;
            }

            await SaveCookieAsync(cookieStore, PlainString.From(text), haptics, toasts, RefreshStatus);
            pasteEditor.Text = string.Empty;
        });
        host.BodyStack.Children.Add(saveButton);

        var clearArmed = false;
        AppActionButton clearButton = null!;
        clearButton = BuildSheetButton("فصل الجلسة", AppButtonVariant.Danger, async () =>
        {
            if (!clearArmed)
            {
                clearArmed = true;
                clearButton.Text = "تأكيد فصل الجلسة؟";
                return;
            }

            var result = await cookieStore.ClearAsync();
            if (result.IsOk.Value)
            {
                haptics?.NotifyWarning();
                clearArmed = false;
                clearButton.Text = "فصل الجلسة";
                RefreshStatus();
                await ShowToast(toasts, "تم فصل الجلسة");
            }
            else
            {
                InteractionLogger.Failure(PlainString.From("SessionCookieSheet.Clear"), result.Error);
                await ShowToast(toasts, "تعذّر فصل الجلسة");
            }
        });
        host.BodyStack.Children.Add(clearButton);

        var footNote = new Label
        {
            Text = $"الصق قيمة {cookieName} من متصفحك بعد تسجيل الدخول، أو ارفع ملف تصدير Netscape (.txt). تُحفظ الجلسة مشفّرة ولا تُعرض قيمتها أبدًا.",
            FontFamily = "Tajawal",
            FontSize = 11.5,
            LineHeight = 1.65,
            Margin = new Thickness(4, 2, 4, 0),
        };
        footNote.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        host.BodyStack.Children.Add(footNote);

        var doneButton = new AppActionButton
        {
            Text = "تم",
            Variant = AppButtonVariant.Secondary,
            HeightRequest = 48,
            HorizontalOptions = LayoutOptions.Fill,
        };
        doneButton.Clicked += async (_, _) =>
        {
            haptics?.Selection();
            await dismissAsync();
        };
        SemanticProperties.SetDescription(doneButton, "تم");
        host.SetFooter(doneButton);

        RefreshStatus();

        void RefreshStatus()
        {
            var hasCookie = cookieStore.HasCookie.Value;
            statusDot.Fill = new SolidColorBrush(hasCookie ? ThemeTokens.Positive : ThemeTokens.TextMuted);
            statusLabel.Text = hasCookie ? "جلسة مرتبطة" : "لا توجد جلسة";
            statusLabel.SetDynamicResource(Label.TextColorProperty, hasCookie ? "Positive" : "TextSecondary");
            detailLabel.Text = hasCookie
                ? $"{cookieStore.CookieCount.Value.ToString(CultureInfo.InvariantCulture)} كوكي · آخر تحديث {cookieStore.UpdatedAtUtc?.Primitive.Value.ToLocalTime():yyyy/MM/dd HH:mm}"
                : $"ارفع ملف الكوكيز أو الصق قيمة {cookieName} لتفعيل الجلسة";
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SessionCookieSheet.SaveCookieAsync")]
    private static async Task SaveCookieAsync(
        CookieStore cookieStore,
        PlainString rawContent,
        IHapticService? haptics,
        IToastService? toasts,
        Action refreshStatus)
    {
        try
        {
            var result = await cookieStore.SaveFromFileContentAsync(rawContent, CancellationToken.None);
            if (result.IsOk.Value)
            {
                haptics?.NotifySuccess();
                refreshStatus();
                await ShowToast(toasts, $"تم حفظ الجلسة ({result.Value.Value.ToString(CultureInfo.InvariantCulture)} كوكي)");
            }
            else
            {
                InteractionLogger.Failure(PlainString.From("SessionCookieSheet.Save"), result.Error);
                await ShowToast(toasts, result.Error.ExternalMessage.Value);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SessionCookieSheet.Save"), ex);
            await ShowToast(toasts, "تعذّر حفظ الجلسة");
        }
    }

    private static AppActionButton BuildSheetButton(string label, AppButtonVariant variant, Func<Task> onTap)
    {
        var button = new AppActionButton
        {
            Text = label,
            Variant = variant,
            HeightRequest = 48,
            HorizontalOptions = LayoutOptions.Fill,
        };
        button.Clicked += async (_, _) => await onTap();
        SemanticProperties.SetDescription(button, label);
        return button;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SessionCookieSheet.ShowToast")]
    private static async Task ShowToast(IToastService? toasts, string message)
    {
        if (toasts is null)
        {
            return;
        }

        try
        {
            await toasts.ShowAsync(message);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SessionCookieSheet.Toast"), ex);
        }
    }
}
