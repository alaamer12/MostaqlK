using MostaqlK.Admin.Components;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Contracts;

/// <summary>
/// Empty-state copy for one admin page: headline, explanation, action label, and optional
/// route the action links to. Frozen Gate-0 contract replacing the catalog's inline tuples.
/// </summary>
public sealed record AdminPageEmptyState(
    NonEmptyString Title,
    NonEmptyString Description,
    NonEmptyString Action,
    AdminPageKey? Route = null);

/// <summary>
/// Declarative registration of one admin dashboard page's presentation metadata: subtitle,
/// empty state, and chart definitions. Implementations are per-page module classes; adding a
/// page's charts or copy is a new class plus one DI line — never an edit to
/// <c>AdminPageCatalog</c>. Navigation routes stay owned by <c>AdminPages.All</c> because the
/// Razor <c>@page</c> directive is compile-time; a module may only decorate an existing
/// <see cref="AdminPageKey"/>.
/// </summary>
public interface IAdminPageModule
{
    /// <summary>The page this module decorates.</summary>
    public AdminPageKey PageKey { get; }

    /// <summary>Page subtitle shown under the title; null falls back to no subtitle.</summary>
    public NonEmptyString? Subtitle { get; }

    /// <summary>Empty-state copy shown when the page has no data; null uses the catalog fallback.</summary>
    public AdminPageEmptyState? EmptyState { get; }

    /// <summary>Chart definitions rendered on this page, in display order.</summary>
    public IReadOnlyList<AdminChartDefinition> Charts { get; }
}

/// <summary>
/// Declarative registration of a chart that belongs to exactly one platform (source). Exclusive
/// charts are appended to their page's chart list by <c>AdminPageCatalog.ChartsFor</c> and may
/// declare a <see cref="RequiredCapability"/>; when the platform descriptor reports the
/// capability as unsupported, the catalog surfaces a <see cref="CapabilityGateNotice"/> instead
/// of silently rendering an empty chart.
/// </summary>
public interface IExclusiveChartModule
{
    /// <summary>The page this chart renders on.</summary>
    public AdminPageKey PageKey { get; }

    /// <summary>The single platform this chart describes.</summary>
    public SourceId Source { get; }

    /// <summary>The chart definition appended to the page.</summary>
    public AdminChartDefinition Chart { get; }

    /// <summary>
    /// Capability the platform must declare for the chart to be meaningful; null means the
    /// chart is never capability-gated.
    /// </summary>
    public CapabilityId? RequiredCapability { get; }
}
