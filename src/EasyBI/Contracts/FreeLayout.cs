using System.Text.Json.Serialization;

namespace EasyBI;

/// <summary>The two ways a page places its visuals.</summary>
public enum PageLayoutKind
{
    /// <summary>A grid without gaps, which adapts to the width (<see cref="PageLayout.Bands"/>).</summary>
    Grid,

    /// <summary>A page without edges, where each visual is placed to the pixel (<see cref="PageLayout.Free"/>).</summary>
    Free,
}

/// <summary>How a free page shows in the room it has, before the user moves or zooms it. It is never enlarged by itself.</summary>
public enum PageDisplay
{
    /// <summary>All its visuals.</summary>
    Page,

    /// <summary>Its visuals across the room, scrolling down.</summary>
    Width,

    /// <summary>One pixel for one, scrolling both ways.</summary>
    ActualSize,
}

/// <summary>
/// The arrangement of a free page (<see cref="PageLayout.Free"/>): the visuals where the user put them, on a page that goes on in every
/// direction. See <see cref="FreeLayoutEngine"/> for its operations.
/// </summary>
public sealed record FreeLayout
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public PageDisplay Display { get; init; }

    /// <summary>The items, from the back to the front: one covers those before it.</summary>
    public IReadOnlyList<FreeItem> Items { get; init; } = [];
}

/// <summary>An item of a free page: a visual (or an empty place to fill) and its bounds, in device-independent pixels before scaling. Positions may be negative.</summary>
public sealed record FreeItem
{
    /// <summary>Identity during layout operations; not saved.</summary>
    [JsonIgnore]
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>Id of the shown <see cref="VisualDefinition"/>; null for an empty item.</summary>
    public string? VisualId { get; init; }

    public double X { get; init; }

    public double Y { get; init; }

    public double Width { get; init; } = FreeLayoutEngine.DefaultItemWidth;

    public double Height { get; init; } = FreeLayoutEngine.DefaultItemHeight;

    [JsonIgnore]
    public LayoutRect Bounds
    {
        get => new(X, Y, Width, Height);
        init => (X, Y, Width, Height) = (value.X, value.Y, value.Width, value.Height);
    }
}
