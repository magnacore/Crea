using Crea.Core.Markup;
using Crea.Core.Text;

namespace Crea.Core.Model;

/// <summary>
/// An ordered list of keys, each with an ordered list of distinct values (liferea's metadata.c).
/// Items and subscriptions carry one. Values are checked by key type on <see cref="Append"/>;
/// <see cref="Set"/> stores a value unchecked. Not thread-safe: owned by its item or subscription.
/// </summary>
public sealed class MetadataList
{
    private readonly List<(string Key, List<string> Values)> _pairs = [];
    private readonly MetadataRegistry _registry;

    /// <summary>Creates an empty list that types keys with <see cref="MetadataRegistry.Default"/>.</summary>
    public MetadataList()
        : this(MetadataRegistry.Default)
    {
    }

    /// <summary>Creates an empty list that types keys with <paramref name="registry"/>.</summary>
    /// <param name="registry">The key registry.</param>
    public MetadataList(MetadataRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <summary>The keys, in the order they were first added.</summary>
    public IReadOnlyList<string> Keys => _pairs.ConvertAll(static pair => pair.Key);

    /// <summary>Every (key, value) pair in order: keys in insertion order, each key's values in order.</summary>
    public IReadOnlyList<(string Key, string Value)> Entries =>
        [.. _pairs.SelectMany(static pair => pair.Values.Select(value => (pair.Key, value)))];

    /// <summary>
    /// Appends a value after checking it by the key's type. Null values are ignored and a value
    /// the key already has is not added again.
    /// </summary>
    /// <param name="key">The metadata key.</param>
    /// <param name="value">The value, or <see langword="null"/>.</param>
    public void Append(string key, string? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (value is null)
        {
            return;
        }

        string checkedValue = Check(_registry.GetType(key), value);
        List<string>? values = Find(key);
        if (values is null)
        {
            _pairs.Add((key, [checkedValue]));
        }
        else if (!values.Contains(checkedValue, StringComparer.Ordinal))
        {
            values.Add(checkedValue);
        }
    }

    /// <summary>
    /// Appends a value that was checked when first added (restoring from the database). Values are
    /// not checked again, which would parse every HTML value on every item load; duplicates are still
    /// skipped.
    /// </summary>
    /// <param name="key">The metadata key.</param>
    /// <param name="value">The stored value.</param>
    internal void Restore(string key, string value)
    {
        List<string>? values = Find(key);
        if (values is null)
        {
            _pairs.Add((key, [value]));
        }
        else if (!values.Contains(value, StringComparer.Ordinal))
        {
            values.Add(value);
        }
    }

    /// <summary>Removes every key (before restoring a stored list).</summary>
    internal void Clear() => _pairs.Clear();

    /// <summary>
    /// Replaces every key and value with those of <paramref name="source"/> (a subscription takes
    /// the metadata its last parse produced). Values were checked when they entered the source.
    /// </summary>
    /// <param name="source">The list to copy; may be this list.</param>
    public void ReplaceAll(MetadataList source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (ReferenceEquals(source, this))
        {
            return;
        }

        _pairs.Clear();
        foreach ((string key, List<string> values) in source._pairs)
        {
            _pairs.Add((key, [.. values]));
        }
    }

    /// <summary>Replaces all values of <paramref name="key"/> with <paramref name="values"/>, unchecked; none removes the key.</summary>
    /// <param name="key">The metadata key.</param>
    /// <param name="values">The values, in order.</param>
    public void SetValues(string key, IEnumerable<string> values)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(values);
        List<string> list = [.. values];
        int index = _pairs.FindIndex(pair => string.Equals(pair.Key, key, StringComparison.Ordinal));
        if (index >= 0)
        {
            if (list.Count == 0)
            {
                _pairs.RemoveAt(index);
            }
            else
            {
                _pairs[index] = (key, list);
            }
        }
        else if (list.Count > 0)
        {
            _pairs.Add((key, list));
        }
    }

    /// <summary>Replaces all values of <paramref name="key"/> with <paramref name="value"/>, unchecked.</summary>
    /// <param name="key">The metadata key.</param>
    /// <param name="value">The value.</param>
    public void Set(string key, string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        List<string>? values = Find(key);
        if (values is null)
        {
            _pairs.Add((key, [value]));
        }
        else
        {
            values.Clear();
            values.Add(value);
        }
    }

    /// <summary>The first value of <paramref name="key"/>.</summary>
    /// <param name="key">The metadata key.</param>
    /// <returns>The value, or <see langword="null"/> if the key is absent.</returns>
    public string? Get(string key) => Find(key) is [string first, ..] ? first : null;

    /// <summary>All values of <paramref name="key"/>, in order.</summary>
    /// <param name="key">The metadata key.</param>
    /// <returns>The values; empty if the key is absent.</returns>
    public IReadOnlyList<string> GetValues(string key) => Find(key)?.AsReadOnly() ?? (IReadOnlyList<string>)[];

    /// <summary>Copies the list; values are not checked again.</summary>
    /// <returns>An independent copy using the same registry.</returns>
    public MetadataList Copy()
    {
        MetadataList copy = new(_registry);
        foreach ((string key, List<string> values) in _pairs)
        {
            copy._pairs.Add((key, [.. values]));
        }

        return copy;
    }

    private static string Check(MetadataType type, string value)
    {
        switch (type)
        {
            case MetadataType.Text:
            case MetadataType.Html5:
                return value;
            case MetadataType.Url:
                string url = value.AsSpan().IndexOfAny('<', '>', '&') >= 0 ? UriText.Escape(value) : value;
                return url.TrimEnd();
            case MetadataType.Html:
            default:
                string html = Xhtml.IsWellFormed(value) ? value : Xhtml.Escape(value);
                return Xhtml.StripDhtml(html);
        }
    }

    private List<string>? Find(string key)
    {
        foreach ((string Key, List<string> Values) pair in _pairs)
        {
            if (string.Equals(pair.Key, key, StringComparison.Ordinal))
            {
                return pair.Values;
            }
        }

        return null;
    }
}
