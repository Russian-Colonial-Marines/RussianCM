using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server.CMU14.Elevators;

/// <summary>
/// A moving control on a two-stop lift whose decks share a grid. Its position identifies
/// the occupied landing, including when a map is saved with the car away from home.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMUDeckLiftComponent : Component
{
    [DataField(required: true)]
    public string Lower = string.Empty;

    [DataField(required: true)]
    public string Upper = string.Empty;

    [DataField(required: true)]
    public Vector2i Size;

    [DataField]
    public TimeSpan TravelTime = TimeSpan.FromSeconds(6);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? ArriveAt;

    [ViewVariables]
    public EntityUid? Caller;
}

/// <summary>Marks the southwest tile of a landing. Its retractable rails share this ID.</summary>
[RegisterComponent]
public sealed partial class CMUDeckLiftLandingComponent : Component
{
    [DataField(required: true)]
    public string Id = string.Empty;
}

[RegisterComponent]
public sealed partial class CMUDeckLiftCallComponent : Component
{
    [DataField(required: true)]
    public string Landing = string.Empty;
}
