namespace MostaqlK.Infrastructure.Http;

public sealed record SourceHttpClientOptions(
    bool AllowAutoRedirect = true,
    bool RejectPrivateDestinations = false,
    TimeSpan? Timeout = null);
