using MostaqlK.Admin.Components;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core.Capabilities;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// Gate-0 OCP smoke test: a synthetic third platform registers through the frozen
/// contracts with zero edits to <see cref="AdminPageCatalog"/> or any shared file.
/// </summary>
public sealed class OcpContractFreezeTests
{
    private static PlainString P(string value) => PlainString.From(value);
    private static NonEmptyString N(string value) => NonEmptyString.From(P(value));

    private sealed class MockPlatformXDescriptor : IPlatformDescriptor
    {
        private readonly IReadOnlyList<CapabilityId> _baseline;

        public MockPlatformXDescriptor(params CapabilityId[] baseline)
        {
            _baseline = baseline;
        }

        public SourceId SourceId { get; } = SourceId.From(P("platformx"));
        public NonEmptyString DisplayName { get; } = N("PlatformX");
        public HexColor BrandColor { get; } = HexColor.From(P("#123456"));
        public IReadOnlyList<CapabilityId> BaselineCapabilities => _baseline;
        public IReadOnlyList<CapabilityId> ExclusiveCapabilities { get; } = [];
        public IReadOnlyDictionary<PlainString, PlainString> ValueTaxonomyMap { get; } =
            new Dictionary<PlainString, PlainString>();
    }

    private sealed class MockPageModule : IAdminPageModule
    {
        public AdminPageKey PageKey { get; } = AdminPageKey.Lifecycle;
        public NonEmptyString? Subtitle { get; } = N("mock subtitle");
        public AdminPageEmptyState? EmptyState { get; } = null;
        public IReadOnlyList<AdminChartDefinition> Charts { get; } =
        [
            new AdminChartDefinition("mock-base", "Base", "sub", AdminChartKind.Stepline, 0, 1),
        ];
    }

    private sealed class MockExclusiveChartModule : IExclusiveChartModule
    {
        public AdminPageKey PageKey { get; } = AdminPageKey.Lifecycle;
        public SourceId Source { get; } = SourceId.From(P("platformx"));
        public AdminChartDefinition Chart { get; } =
            new("mock-exclusive", "Exclusive", "sub", AdminChartKind.Area, 1, 1);
        public CapabilityId? RequiredCapability { get; } = CapabilityCatalog.BidderProfiles;
    }

    private sealed class MockGatedChartModule : IExclusiveChartModule
    {
        public AdminPageKey PageKey { get; } = AdminPageKey.Lifecycle;
        public SourceId Source { get; } = SourceId.From(P("platformx"));
        public AdminChartDefinition Chart { get; } =
            new("mock-gated", "Gated", "sub", AdminChartKind.Area, 2, 1);
        public CapabilityId? RequiredCapability { get; } = CapabilityCatalog.Attachments;
    }

    [Fact]
    public void Synthetic_platform_registers_with_zero_catalog_edits()
    {
        var catalog = new AdminPageCatalog(
            [new MockPageModule()],
            [new MockExclusiveChartModule(), new MockGatedChartModule()],
            [new MockPlatformXDescriptor(CapabilityCatalog.MarketPulse)]);

        var charts = catalog.ChartsFor(AdminPageKey.Lifecycle);
        Assert.Equal(
            ["mock-base", "mock-exclusive", "mock-gated"],
            charts.Select(static chart => chart.Id).ToArray());
        Assert.Equal("mock subtitle", catalog.Subtitle(AdminPageKey.Lifecycle).Value);
    }

    [Fact]
    public void Capability_gate_notice_fires_for_each_undeclared_capability()
    {
        var catalog = new AdminPageCatalog(
            [new MockPageModule()],
            [new MockExclusiveChartModule(), new MockGatedChartModule()],
            [new MockPlatformXDescriptor(CapabilityCatalog.MarketPulse)]);

        // platformx declares only market_pulse: bidder_profiles and attachments are both
        // undeclared, so both exclusive charts produce gate notices.
        var notices = catalog.GateNoticesFor(AdminPageKey.Lifecycle);
        Assert.Equal(2, notices.Count);
        Assert.All(notices, static notice => Assert.Equal(SourceId.From(P("platformx")), notice.Source));
    }

    [Fact]
    public void Gate_notice_suppressed_when_platform_declares_capability()
    {
        var catalog = new AdminPageCatalog(
            [new MockPageModule()],
            [new MockExclusiveChartModule()],
            [new MockPlatformXDescriptor(
                CapabilityCatalog.MarketPulse, CapabilityCatalog.BidderProfiles)]);

        Assert.Empty(catalog.GateNoticesFor(AdminPageKey.Lifecycle));
    }
}
