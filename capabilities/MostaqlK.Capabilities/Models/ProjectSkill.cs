using MostaqlK.Types.Brands;

namespace MostaqlK.Models;

/// <summary>
/// A single skill tag associated with a project (e.g. "PHP", "تصميم شعارات").
/// </summary>
public sealed class ProjectSkill
{
    public SkillName Name { get; set; }

    public HttpUrl? Url { get; set; }
}
