namespace MostaqlK.UI.DesignSystem.Tokens;

/// <summary>
/// One semantic color token: a name plus its exact light/dark rendering values. Values are
/// golden-tested by <c>tools/ParserTests</c>; a change here is a deliberate design change.
/// </summary>
// boundary: the token table is a design-data surface — Name doubles as the XAML DynamicResource
// key and Light/Dark are golden-tested hex literals consumed as raw strings by Color.TryParse.
public sealed record SemanticToken(string Name, string Light, string Dark);
