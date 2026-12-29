using System.Text.RegularExpressions;

namespace GECO.Omni.Memory;

/// <summary>
/// Hierarchical string-based category. Format: <c>domain.subcategory.detail</c>.
/// The framework validates the format but not the values — consumers define their own taxonomy.
/// </summary>
/// <example>
/// Built-in: <c>"fact"</c>, <c>"rule"</c>, <c>"reference"</c>, <c>"pattern"</c>, <c>"observation"</c>, <c>"episodic.summary"</c>.
/// Consumer-defined: <c>"project.profile"</c>, <c>"vision.template"</c>, <c>"workflow.recurring_sequence"</c>.
/// </example>
public sealed record MemoryCategory
{
    private static readonly Regex ValidFormat =
        new(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)*$", RegexOptions.Compiled);

    /// <summary>The validated category string.</summary>
    public string Value { get; }

    /// <summary>
    /// Initialises a new <see cref="MemoryCategory"/> with format validation.
    /// </summary>
    /// <param name="value">Lowercase dot-separated identifier, e.g. <c>"project.profile"</c>.</param>
    /// <exception cref="ArgumentException">Thrown when the format is invalid.</exception>
    public MemoryCategory(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("Category cannot be empty.", nameof(value));
        if (!ValidFormat.IsMatch(value))
            throw new ArgumentException(
                $"Invalid category format: '{value}'. Use lowercase dot-separated identifiers (e.g. 'fact', 'project.profile').",
                nameof(value));
        Value = value;
    }

    /// <summary>Framework built-in categories. Consumers may extend with their own.</summary>
    public static class BuiltIn
    {
        /// <summary>Generic relevant fact.</summary>
        public static readonly MemoryCategory Fact = new("fact");
        /// <summary>Rule that applies to future cases.</summary>
        public static readonly MemoryCategory Rule = new("rule");
        /// <summary>Reference to a resource, file, person, or system.</summary>
        public static readonly MemoryCategory Reference = new("reference");
        /// <summary>Recurring pattern in how something is done.</summary>
        public static readonly MemoryCategory Pattern = new("pattern");
        /// <summary>Observation about behaviour or state.</summary>
        public static readonly MemoryCategory Observation = new("observation");
        /// <summary>Distilled episode summary (L1 layer).</summary>
        public static readonly MemoryCategory Episodic = new("episodic.summary");
    }

    /// <summary>Returns <see langword="true"/> if this category is a sub-category of <paramref name="parent"/>.</summary>
    public bool IsSubcategoryOf(MemoryCategory parent)
        => Value.StartsWith(parent.Value + ".", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public override string ToString() => Value;

    /// <summary>Implicit conversion to <see cref="string"/> for convenience.</summary>
    public static implicit operator string(MemoryCategory c) => c.Value;
}
