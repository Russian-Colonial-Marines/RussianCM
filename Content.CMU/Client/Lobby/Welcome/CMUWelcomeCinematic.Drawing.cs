using System.Numerics;
using Content.Client.Stylesheets;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using static Content.Client.CMU14.Lobby.CMUWelcomeTimeline;

namespace Content.Client.CMU14.Lobby;

internal sealed partial class CMUWelcomeCinematic
{
    internal const string Art = "/Textures/CMU14/Lobby/Welcome/";
    private static readonly Color Amber = Color.FromHex("#FFBD65");
    private static readonly Color Night = Color.FromHex("#070D12");
    private readonly Texture[] _stills = new Texture[Shots.Length];
    private readonly string[] _slates = new string[Shots.Length];
    private readonly string[][] _lines = new string[Subtitles.Length][];
    private readonly DrawVertexUV2DColor[] _gradient = new DrawVertexUV2DColor[18];
    private readonly DrawVertexUV2DColor[] _ellipse = new DrawVertexUV2DColor[26];
    private Texture _shuttle = default!;
    private Font _caption = default!;
    private Font _slate = default!;

    private void LoadFilm()
    {
        _caption = CmuLobbyFonts.Strong(_resources, 21);
        _slate = CmuLobbyFonts.Strong(_resources, 14);
        _shuttle = _resources.GetResource<TextureResource>(Art + "shuttle.webp").Texture;
        for (var i = 0; i < Shots.Length; i++)
        {
            var name = Shots[i].Image;
            _stills[i] = _resources.GetResource<TextureResource>(Art + name + ".webp").Texture;
            var location = Loc.GetString("cmu-welcome-shot-" + name);
            _slates[i] = $"RuCM    /    {i + 1:00}    {location}";
        }

        for (var i = 0; i < Subtitles.Length; i++)
            _lines[i] = Loc.GetString(Subtitles[i].Key).Split('\n');
    }

    protected override void Draw(DrawingHandleScreen h)
    {
        base.Draw(h);
        if (PixelWidth < 16 || PixelHeight < 16)
            return;

        var size = new Vector2(PixelWidth, PixelHeight);
        var shot = ShotAt(PositionSeconds);
        var start = Shots[shot].Start;
        var end = EndOf(shot);
        var age = PositionSeconds - start;
        var progress = age / (end - start);
        var reduced = _cfg.GetCVar(CCVars.ReducedMotion);
        var texture = _stills[shot];
        var aspect = (float) texture.Width / texture.Height;
        // Bound cropping on ultrawide displays, and keep the horizon and faces in shot on 4:3.
        var width = Math.Clamp(size.X, size.Y * aspect * 0.86f, size.Y * aspect * 1.18f);
        var travel = reduced ? 0.5f : CmuTransitClock.Ease(progress);
        var zoom = 1 + 0.065f * (shot % 2 == 0 ? travel : 1 - travel);
        var frame = new Vector2(width, width / aspect) * zoom;
        var origin = (size - frame) * 0.5f;
        h.DrawRect(new UIBox2(Vector2.Zero, size), Night);
        h.DrawTextureRect(texture, UIBox2.FromDimensions(origin, frame));
        DrawAction(h, Shots[shot].Image, origin, frame, age, reduced);

        // The first and last fades are longer than the cuts between radio calls.
        var opening = age / (shot == 0 ? 0.65f : 0.26f);
        var closing = (end - PositionSeconds) / (shot == Shots.Length - 1 ? 1.1f : 0.22f);
        var fade = reduced ? 0 : 1 - CmuTransitClock.Ease(MathF.Min(opening, closing));
        if (fade > 0)
            h.DrawRect(new UIBox2(Vector2.Zero, size), Night.WithAlpha(fade));

        DrawCaptions(h, size, shot);
    }

    private void DrawCaptions(DrawingHandleScreen h, Vector2 size, int shot)
    {
        var scale = Math.Clamp(MathF.Round(MathF.Min(size.X / 1250, size.Y / 740) * 8) / 8, 0.625f, 2.5f);
        var lines = _lines[SubtitleAt(PositionSeconds)];
        var lineHeight = _caption.GetLineHeight(scale);
        var gap = 12 * UIScale;
        var track = _controls.PixelPosition.Y - gap;
        var top = track - gap - lines.Length * lineHeight;
        var label = _slates[shot];
        var inset = new Vector2(gap * 1.6f, gap * 1.4f);

        Shade(h, size.X, 0, Math.Max(_skip.PixelHeight + 3 * gap, 75 * scale));
        Shade(h, size.X, size.Y, top - size.Y - 3 * lineHeight);
        if (h.GetDimensions(_slate, label, scale).X + inset.X * 2 < _actions.PixelPosition.X)
        {
            h.DrawRect(UIBox2.FromDimensions(inset, new Vector2(3 * scale, _slate.GetLineHeight(scale))), Amber);
            h.DrawString(_slate, inset + Vector2.UnitX * 12 * scale, label, scale, Amber);
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var text = lines[i];
            var width = h.GetDimensions(_caption, text, scale).X;
            var at = new Vector2(MathF.Round((size.X - width) / 2), top + i * lineHeight);
            h.DrawString(_caption, at + new Vector2(1, 2), text, scale, Color.Black);
            h.DrawString(_caption, at, text, scale, Color.White);
        }

        var span = MathF.Min(size.X * 0.86f, 880 * scale);
        var left = (size.X - span) / 2;
        for (var i = 0; i < Shots.Length; i++)
        {
            var x = left + span * Shots[i].Start / Duration;
            var right = left + span * EndOf(i) / Duration - 4 * scale;
            var bottom = track + Math.Max(2, 3 * scale);
            h.DrawRect(new UIBox2(x, track, right, bottom), Color.White.WithAlpha(0.28f));
            var played = Math.Min(right, left + span * PositionSeconds / Duration);
            if (played > x)
                h.DrawRect(new UIBox2(x, track, played, bottom), Amber);
        }
    }

    private void Shade(DrawingHandleScreen h, float width, float from, float depth)
    {
        var strips = _gradient.Length / 2 - 1;
        for (var i = 0; i <= strips; i++)
        {
            var t = (float) i / strips;
            var y = from + t * depth;
            var ink = Color.FromSrgb(Night).WithAlpha(1 - CmuTransitClock.Ease((t - 0.28f) / 0.72f));
            _gradient[2 * i] = new(new Vector2(0, y), Vector2.Zero, ink);
            _gradient[2 * i + 1] = new(new Vector2(width, y), Vector2.Zero, ink);
        }

        h.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, Texture.White, _gradient);
    }

    private void DrawAction(DrawingHandleScreen h, string scene, Vector2 origin, Vector2 frame, float age, bool reduced)
    {
        if (scene == "approach")
        {
            Land(h, origin, frame, reduced ? 4 : age);
            return;
        }

        if (reduced)
            return;

        switch (scene)
        {
            case "signal":
                Rain(h, origin + frame * new Vector2(0.36f, 0.04f), frame * new Vector2(0.24f, 0.61f), age, 42);
                Glow(h, origin + frame * new Vector2(0.515f, 0.281f), frame.X * 0.019f,
                    MathF.Max(0, MathF.Sin(age * 4)));
                break;
            case "gate":
            case "patrol":
                Rain(h, origin, frame, PositionSeconds, 190);
                break;
            case "rescue":
                Glow(h, origin + frame * new Vector2(0.375f, 0.22f), frame.X * 0.11f,
                    0.67f + 0.12f * MathF.Sin(age * 5));
                break;
            case "crew":
            case "dawn":
                Dust(h, origin, frame, age);
                break;
        }
    }

    private void Land(DrawingHandleScreen h, Vector2 origin, Vector2 frame, float age)
    {
        // Perspective foreshortening as the shuttle passes overhead, brakes and settles on its gear.
        var t = Math.Clamp(age / 6.8f, 0, 1);
        var descent = 1 - (1 - t) * (1 - t);
        var width = frame.X * (0.95f / (1 + 4.4f * descent));
        var size = new Vector2(width, width * _shuttle.Height / _shuttle.Width);
        var ground = origin + frame * new Vector2(0.525f, 0.76f);
        var height = frame.Y * 0.85f * MathF.Pow(1 - t, 1.7f);
        var gear = ground - new Vector2(0.08f * height, height);
        var ship = gear - new Vector2(width / 2, size.Y);
        var shadow = new Vector2(width * 0.62f, width * 0.061f);
        SoftEllipse(h, ground, shadow, Color.Black.WithAlpha(0.82f * t));
        h.DrawTextureRect(_shuttle, UIBox2.FromDimensions(ship, size));
        var power = (1 - CmuTransitClock.Ease((age - 6.6f) / 1.2f)) * (0.89f + 0.1f * MathF.Sin(age * 19));
        Glow(h, ship + size * new Vector2(0.119f, 0.435f), width * 0.15f, power);
        Glow(h, ship + size * new Vector2(0.881f, 0.435f), width * 0.15f, power);
        var reflection = Amber.WithAlpha(0.41f * power * t);
        var offset = new Vector2(width * 0.38f, 0);
        SoftEllipse(h, ground - offset, shadow * 0.3f, reflection);
        SoftEllipse(h, ground + offset, shadow * 0.3f, reflection);
    }

    private void Glow(DrawingHandleScreen h, Vector2 center, float radius, float intensity)
        => SoftEllipse(h, center, new Vector2(radius), Amber.WithAlpha(intensity * 0.34f));

    private void SoftEllipse(DrawingHandleScreen h, Vector2 center, Vector2 radius, Color ink)
    {
        var color = Color.FromSrgb(ink);
        _ellipse[0] = new(center, Vector2.Zero, color);
        var segments = _ellipse.Length - 2;
        for (var i = 0; i <= segments; i++)
        {
            var angle = MathF.Tau * i / segments;
            var point = center + radius * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            _ellipse[i + 1] = new(point, Vector2.Zero, color.WithAlpha(0));
        }

        h.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, Texture.White, _ellipse);
    }

    private static void Rain(DrawingHandleScreen h, Vector2 origin, Vector2 size, float time, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var speed = 1.1f + i % 7 * 0.15f;
            var y = (i * 0.382f + time * speed) % 1;
            var x = (i * 0.618f + 0.08f * (1 - y)) % 1;
            var drop = origin + size * new Vector2(x, y);
            var streak = size.Y * speed * new Vector2(-0.002f, 0.016f);
            h.DrawLine(drop, drop + streak, Color.White.WithAlpha(0.075f * speed));
        }
    }

    private static void Dust(DrawingHandleScreen h, Vector2 origin, Vector2 size, float time)
    {
        for (var i = 1; i <= 72; i++)
        {
            var drift = new Vector2(MathF.Sin(time * 0.6f + i) * 0.02f, -time * 0.015f);
            var spot = new Vector2(i * 0.618f % 1, i * 0.217f % 1);
            var alpha = 0.25f + 0.22f * MathF.Sin(time * 1.8f + i);
            h.DrawCircle(origin + (spot + drift) * size, size.X * 0.00045f * (1 + i % 3), Amber.WithAlpha(alpha));
        }
    }
}
