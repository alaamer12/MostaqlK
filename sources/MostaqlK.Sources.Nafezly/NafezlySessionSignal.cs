using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly;

/// <summary>
/// The rule behind «is this Nafezly session still working», measured 2026-11-06 on the live site.
/// <para>
/// Nafezly answers a session-only route with a **redirect to <c>/login</c> served as HTTP 200 and
/// 95,061 bytes** — the login page is that large, so neither the status code nor a byte-size ceiling
/// separates a dead cookie from a live one. What does separate them is the login page's own title
/// (<c>تسجيل الدخول | نفذلي</c>), which the account page cannot contain because the account page is the
/// thing the redirect replaced.
/// </para>
/// <para>
/// This is the opposite of Mostaql's rule (§4.6: a 2,219-byte SPA shell under the same 200), and that
/// difference is why the classification lives in the module rather than in a shared helper: two sites
/// fail a session in two different ways, and one shared threshold would be wrong for one of them.
/// </para>
/// </summary>
public static class NafezlySessionSignal
{
    /// <summary>The login page's title text. Present means the cookie was not accepted.</summary>
    public static NonEmptyString LoginTitleMarker { get; } = NonEmptyString.From(PlainString.From("تسجيل الدخول"));

    /// <summary>Positive proof of the account page: the offers feed the logged-in profile renders.</summary>
    public static NonEmptyString AccountMarker { get; } = NonEmptyString.From(PlainString.From("offer-order"));

    /// <summary>
    /// The login page is a full page, not a stub, so the byte count is not the signal here. The floor
    /// exists only to catch an empty body (a truncated transfer), which is "unknown", never "expired".
    /// </summary>
    public static ByteSize EmptyBodyBytes { get; } = ByteSize.From(PlainLong.From(512));

    public static PlainBool IsExpired(PlainString body) =>
        PlainBool.From(!body.IsEmpty && body.Value.Contains(LoginTitleMarker.Value, StringComparison.Ordinal));

    public static PlainBool IsAlive(PlainString body) =>
        PlainBool.From(!body.IsEmpty && !IsExpired(body).Value && body.Length > EmptyBodyBytes.Primitive.Value);
}
