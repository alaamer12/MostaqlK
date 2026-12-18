using MostaqlK.Core.Notifications;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class NotificationPayloadFormatterTests
{
    [Fact]
    public void FormatIndividual_preserves_title_and_short_description()
    {
        var title = PlainString.From("تطوير تطبيق موبايل");
        var description = PlainString.From("وصف مختصر للمشروع");

        var payload = NotificationPayloadFormatter.FormatIndividual(title, description);

        Assert.Equal(title, payload.Title);
        Assert.Equal(description, payload.Body);
    }

    [Fact]
    public void FormatIndividual_truncates_description_beyond_max_length()
    {
        var title = PlainString.From("مشروع طويل");
        var longDescription = PlainString.From(new string('أ', NotificationPayloadFormatter.MaxBodyLength.Value + 80));

        var payload = NotificationPayloadFormatter.FormatIndividual(title, longDescription);

        Assert.Equal(title, payload.Title);
        Assert.True(payload.Body.Value.Length <= NotificationPayloadFormatter.MaxBodyLength.Value);
    }

    [Fact]
    public void FormatIndividual_handles_empty_description()
    {
        var title = PlainString.From("مشروع بدون وصف");

        var payload = NotificationPayloadFormatter.FormatIndividual(title, PlainString.Empty);

        Assert.Equal(title, payload.Title);
        Assert.Equal(string.Empty, payload.Body.Value);
    }
}
