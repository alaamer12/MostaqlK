using MostaqlK.Core;
using MostaqlK.Core.Business;

namespace MostaqlK.Admin.Ingestion;

internal static class HttpFailureClassifier
{
    public static HttpFailureOutcome Classify(DomainError error) =>
        HttpFailurePolicy.Classify(error);
}
