namespace Tamp.Observer.Domain;

/// <summary>
/// A project-scoped metadata tag for filter/group/report only (ADR 0007). No hierarchy, no behavior,
/// no children, no access control. Events are many-to-many with Areas. A lean managed vocabulary (a
/// thin per-project lookup) rather than free text, so reports stay coherent and renames are clean.
/// </summary>
public class Area
{
    /// <summary>Marten document identity.</summary>
    public Guid Id { get; set; }

    /// <summary>Owning Project.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>The tag name (unique within the Project's managed vocabulary).</summary>
    public required string Name { get; set; }

    /// <summary>Longest accepted Area name.</summary>
    public const int MaxNameLength = 64;

    /// <summary>
    /// Normalize a proposed Area name for the managed vocabulary: trimmed and lowercased, so "Billing" and
    /// "billing " are one tag. Returns null when the name is unusable: empty, longer than
    /// <see cref="MaxNameLength"/>, or containing anything beyond letters, digits and <c>. _ - /</c>. No spaces,
    /// so an Area always reads as one token in a query like <c>area:billing</c>.
    /// </summary>
    public static string? NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var n = name.Trim().ToLowerInvariant();
        if (n.Length > MaxNameLength)
            return null;
        foreach (var c in n)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '/'))
                return null;
        }
        return n;
    }
}
