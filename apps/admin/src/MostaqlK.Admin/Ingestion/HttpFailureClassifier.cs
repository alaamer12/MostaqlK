using MostaqlK.Core;
using MostaqlK.Core.Business;

namespace MostaqlK.Admin.Ingestion;

internal static class HttpFailureClassifier
{
    public static (bool RateLimited, bool Missing) Classify(DomainError error)
    {
        var outcome = HttpFailurePolicy.Classify(error);
        return (outcome.RateLimited.Value, outcome.Missing.Value);
    }
}
