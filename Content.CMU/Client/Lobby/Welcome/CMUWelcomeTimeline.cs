namespace Content.Client.CMU14.Lobby;

/// <summary>Offsets in the packaged radio mix, in seconds. Subtitles also run without an audio device.</summary>
internal static class CMUWelcomeTimeline
{
    public const float Duration = 59f;

    internal readonly record struct Shot(float Start, string Image);
    internal readonly record struct Subtitle(float Start, string Key);

    public static readonly Shot[] Shots =
    [
        new(0, "approach"),
        new(8, "signal"),
        new(16, "gate"),
        new(25.8f, "patrol"),
        new(31.1f, "rescue"),
        new(35.75f, "crew"),
        new(47.45f, "dawn"),
    ];

    public static readonly Subtitle[] Subtitles =
    [
        new(0, "cmu-welcome-frontier"),
        new(3.25f, "cmu-welcome-sides"),
        new(8, "cmu-welcome-call"),
        new(11.5f, "cmu-welcome-roleplay"),
        new(16, "cmu-welcome-rumour"),
        new(20.85f, "cmu-welcome-knowledge"),
        new(25.8f, "cmu-welcome-contact"),
        new(31.1f, "cmu-welcome-aid"),
        new(35.75f, "cmu-welcome-colonist"),
        new(41.45f, "cmu-welcome-rifleman"),
        new(47.45f, "cmu-welcome-ready"),
        new(51.65f, "cmu-welcome-late"),
        new(56.15f, "cmu-welcome-signoff"),
    ];

    public static int ShotAt(float time)
    {
        for (var i = Shots.Length - 1; i > 0; i--)
        {
            if (time >= Shots[i].Start)
                return i;
        }

        return 0;
    }

    public static int SubtitleAt(float time)
    {
        for (var i = Subtitles.Length - 1; i > 0; i--)
        {
            if (time >= Subtitles[i].Start)
                return i;
        }

        return 0;
    }

    public static float EndOf(int shot) => shot + 1 < Shots.Length ? Shots[shot + 1].Start : Duration;
}
