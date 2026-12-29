namespace GECO.Omni.Memory;

/// <summary>
/// Filter that restricts recall results to specific categories.
/// </summary>
/// <param name="Include">When set, only items whose category is in this list are returned.</param>
/// <param name="Exclude">When set, items whose category is in this list are excluded.</param>
/// <param name="IncludeSubcategories">
/// When <see langword="true"/>, the include/exclude lists also match sub-categories
/// (e.g. including <c>"project"</c> also matches <c>"project.profile"</c>).
/// </param>
public sealed record MemoryCategoryFilter(
    IReadOnlyList<MemoryCategory>? Include = null,
    IReadOnlyList<MemoryCategory>? Exclude = null,
    bool IncludeSubcategories = true);
