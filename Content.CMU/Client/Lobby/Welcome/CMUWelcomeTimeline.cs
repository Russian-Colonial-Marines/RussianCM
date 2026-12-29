namespace Content.Client.CMU14.Lobby;

/// <summary>Times are seconds in the packaged mix, also used on silent clients.</summary>
internal static class CMUWelcomeTimeline
{
    public const float Duration = 196f;
    public const float RoleChoice = 168.04f;
    public const float EndCard = 187f;

    // Positive travel pushes in, negative pulls back. Focus is a point on the image, in fractions.
    internal readonly record struct Shot(float Start, string Image, float Travel, float X, float Y, float Dissolve);
    internal readonly record struct Subtitle(float Start, float End, string Key);

    public static readonly Shot[] Shots =
    [
        new(0, "journal", 0.14f, 0.39f, 0.65f, 0),
        new(7.6f, "frontier", -0.06f, 0.72f, 0.42f, 1.2f),
        new(15.52f, "approach", 0.045f, 0.51f, 0.55f, 0.9f),
        new(24.84f, "keepsake", 0.12f, 0.53f, 0.38f, 1.05f),
        new(30.03f, "home", -0.125f, 0.54f, 0.43f, 1.28f),
        new(44.5f, "tower", 0.1f, 0.53f, 0.49f, 0.73f),
        new(49.46f, "beacon", 0.22f, 0.74f, 0.63f, 0.47f),
        new(56.52f, "signal", 0.095f, 0.78f, 0.39f, 0.5f),
        new(64.04f, "watch", -0.11f, 0.71f, 0.45f, 0.5f),
        new(75.82f, "gate", 0.14f, 0.42f, 0.4f, 0.22f),
        new(82.18f, "patrol", 0.14f, 0.63f, 0.41f, 0.22f),
        new(88.86f, "listening", 0.12f, 0.44f, 0.38f, 0.45f),
        new(96.18f, "answer", 0.11f, 0.33f, 0.5f, 0.48f),
        new(99.16f, "tower", -0.13f, 0.66f, 0.37f, 0.23f),
        new(106.92f, "rescue", -0.11f, 0.68f, 0.45f, 0.89f),
        new(116.55f, "lever", 0.07f, 0.52f, 0.56f, 0.8f),
        new(122, "tea", -0.155f, 0.52f, 0.36f, 1.38f),
        new(133.75f, "patrol", -0.12f, 0.63f, 0.38f, 1.15f),
        new(141.23f, "stranger", 0.14f, 0.5f, 0.45f, 0.49f),
        new(150.75f, "colony", -0.16f, 0.61f, 0.49f, 1.14f),
        new(159.25f, "crew", 0.1f, 0.39f, 0.43f, 0.96f),
        new(RoleChoice, "partner", -0.1f, 0.54f, 0.42f, 0.8f),
        new(174.17f, "squad", 0.085f, 0.57f, 0.45f, 0.98f),
        new(180.7f, "dawn", -0.12f, 0.52f, 0.45f, 1.27f),
    ];

    public static readonly Subtitle[] Subtitles =
    [
        new(0.86f, 4.26f, "cmu-welcome-log"),
        new(4.39f, 7.71f, "cmu-welcome-entry"),
        new(7.85f, 11.62f, "cmu-welcome-column"),
        new(15.94f, 19.32f, "cmu-welcome-first"),
        new(19.34f, 21.53f, "cmu-welcome-dad"),
        new(21.55f, 25.29f, "cmu-welcome-clearance"),
        new(26.08f, 28, "cmu-welcome-game"),
        new(28.04f, 33.11f, "cmu-welcome-torch"),
        new(33.45f, 35.93f, "cmu-welcome-code"),
        new(36.57f, 39.13f, "cmu-welcome-kettle"),
        new(39.23f, 42.07f, "cmu-welcome-reply"),
        new(42.18f, 44.47f, "cmu-welcome-home"),
        new(45.54f, 49.66f, "cmu-welcome-blackout"),
        new(49.8f, 53.62f, "cmu-welcome-beacon"),
        new(53.7f, 56.57f, "cmu-welcome-again"),
        new(57.21f, 60.87f, "cmu-welcome-realise"),
        new(60.96f, 64.05f, "cmu-welcome-call"),
        new(64.33f, 66.99f, "cmu-welcome-father"),
        new(67.03f, 69.68f, "cmu-welcome-please"),
        new(69.84f, 72.63f, "cmu-welcome-rebels"),
        new(72.75f, 75.74f, "cmu-welcome-guard"),
        new(76.08f, 80.15f, "cmu-welcome-coat"),
        new(80.29f, 82.59f, "cmu-welcome-shout"),
        new(82.65f, 86.28f, "cmu-welcome-scared"),
        new(86.35f, 89.04f, "cmu-welcome-question"),
        new(89.31f, 92.86f, "cmu-welcome-static"),
        new(93.09f, 94.34f, "cmu-welcome-medic"),
        new(94.44f, 96.13f, "cmu-welcome-help"),
        new(96.35f, 100.09f, "cmu-welcome-answer"),
        new(100.18f, 104.15f, "cmu-welcome-here"),
        new(105.97f, 107.99f, "cmu-welcome-alive"),
        new(108.03f, 110.92f, "cmu-welcome-safe"),
        new(110.95f, 113.77f, "cmu-welcome-message"),
        new(113.79f, 116.29f, "cmu-welcome-request"),
        new(116.96f, 120.2f, "cmu-welcome-bar"),
        new(120.24f, 122.16f, "cmu-welcome-lift"),
        new(123.28f, 125.48f, "cmu-welcome-tea"),
        new(125.53f, 129.16f, "cmu-welcome-table"),
        new(134, 137.41f, "cmu-welcome-imagine"),
        new(137.69f, 141.76f, "cmu-welcome-known"),
        new(141.79f, 143.49f, "cmu-welcome-view"),
        new(143.51f, 146.81f, "cmu-welcome-stranger"),
        new(146.93f, 150.64f, "cmu-welcome-escalation"),
        new(151.25f, 154.2f, "cmu-welcome-play"),
        new(154.23f, 156.37f, "cmu-welcome-independence"),
        new(156.45f, 159.32f, "cmu-welcome-everyday"),
        new(159.41f, 161.42f, "cmu-welcome-people"),
        new(161.48f, 164.52f, "cmu-welcome-language"),
        new(164.61f, 167.98f, "cmu-welcome-knowledge"),
        new(168.67f, 171.34f, "cmu-welcome-colonist"),
        new(171.53f, 174.23f, "cmu-welcome-introduce"),
        new(174.43f, 177.1f, "cmu-welcome-rifleman"),
        new(177.19f, 179.54f, "cmu-welcome-report"),
        new(179.75f, 183.68f, "cmu-welcome-say"),
        new(183.81f, 186.97f, "cmu-welcome-shift"),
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

    // Leave pauses and the opening title free of stale dialogue.
    public static int SubtitleAt(float time)
    {
        for (var i = Subtitles.Length - 1; i >= 0; i--)
        {
            if (time >= Subtitles[i].Start)
                return time < Subtitles[i].End ? i : -1;
        }

        return -1;
    }

    public static float EndOf(int shot) => shot + 1 < Shots.Length ? Shots[shot + 1].Start : Duration;
}
