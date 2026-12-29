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
    private static readonly Color Paper = Color.FromHex("#FFF5E2");
    private static readonly Color Night = Color.FromHex("#070D12");
    private readonly Texture?[] _stills = new Texture?[Shots.Length];
    private readonly string[][] _lines = new string[Subtitles.Length][];
    private readonly DrawVertexUV2DColor[] _gradient = new DrawVertexUV2DColor[18];
    private readonly string _title = Loc.GetString("cmu-welcome-title");
    private readonly string _frontier = Loc.GetString("cmu-welcome-frontier");
    private readonly string _welcome = Loc.GetString("cmu-welcome-welcome");
    private readonly string _before = Loc.GetString("cmu-welcome-before");
    private readonly string _after = Loc.GetString("cmu-welcome-after");
    private readonly (float Start, float End, string Text)[] _chapters =
    [
        (44.9f, 49.4f, Loc.GetString("cmu-welcome-time")),
        (134f, 139.5f, Loc.GetString("cmu-welcome-perspective")),
        (151.4f, 156.3f, Loc.GetString("cmu-welcome-community")),
        (168.4f, 173.5f, Loc.GetString("cmu-welcome-choices")),
    ];
    private Texture _shuttle = default!;
    private Font _caption = default!;
    private Font _label = default!;
    private Font _heading = default!;

    private void LoadFilm()
    {
        _caption = CmuLobbyFonts.Strong(_resources, 21);
        _label = CmuLobbyFonts.Strong(_resources, 15);
        _heading = CmuLobbyFonts.Strong(_resources, 49);
        _shuttle = _resources.GetResource<TextureResource>(Art + "shuttle.webp").Texture;
        for (var i = 0; i < Subtitles.Length; i++)
            _lines[i] = Loc.GetString(Subtitles[i].Key).Split('\n');
    }

    private Texture Still(int index) =>
        _stills[index] ??= _resources.GetResource<TextureResource>(Art + Shots[index].Image + ".webp").Texture;

    protected override void Draw(DrawingHandleScreen h)
    {
        base.Draw(h);
        if (PixelWidth < 16 || PixelHeight < 16)
            return;

        var size = new Vector2(PixelWidth, PixelHeight);
        var index = ShotAt(PositionSeconds);
        var shot = Shots[index];
        var age = PositionSeconds - shot.Start;
        var reduced = _cfg.GetCVar(CCVars.ReducedMotion);
        var mix = reduced || shot.Dissolve <= 0 ? 1 : CmuTransitClock.Ease(age / shot.Dissolve);
        h.DrawRect(new UIBox2(Vector2.Zero, size), Night);
        if (index > 0 && mix < 1)
            DrawShot(h, size, index - 1, 1, reduced);

        DrawShot(h, size, index, mix, reduced);
        // Decode the next painting ahead of the cut, without loading the entire film on connect.
        if (index + 1 < Shots.Length && EndOf(index) - PositionSeconds < 1.5f)
            Still(index + 1);

        if (!reduced && PositionSeconds < 0.8f)
            h.DrawRect(new UIBox2(Vector2.Zero, size), Night.WithAlpha(1 - CmuTransitClock.Ease(age / 0.8f)));

        var scale = Math.Clamp(MathF.Round(MathF.Min(size.X / 1250, size.Y / 740) * 8) / 8, 0.625f, 2.5f);
        DrawTitles(h, size, scale);
        DrawCaptions(h, size, scale);
    }

    private void DrawShot(DrawingHandleScreen h, Vector2 size, int index, float mix, bool reduced)
    {
        var shot = Shots[index];
        var texture = Still(index);
        var aspect = (float) texture.Width / texture.Height;
        // Limit cropping on ultrawide and 4:3 displays. Scale towards the subject, not the centre.
        var width = Math.Clamp(size.X, size.Y * aspect * 0.90f, size.Y * aspect * 1.18f);
        var age = PositionSeconds - shot.Start;
        var travel = reduced ? 0.5f : CmuTransitClock.Ease(age / (EndOf(index) - shot.Start));
        var zoom = 1 + MathF.Abs(shot.Travel) * (shot.Travel < 0 ? 1 - travel : travel);
        var frame = new Vector2(width, width / aspect) * zoom;
        var overflow = size - frame;
        var origin = overflow * new Vector2(overflow.X > 0 ? 0.5f : shot.X, overflow.Y > 0 ? 0.5f : shot.Y);
        h.DrawTextureRect(texture, UIBox2.FromDimensions(origin, frame), Color.White.WithAlpha(mix));
        DrawAction(h, shot.Image, origin, frame, age, mix, reduced);
    }

    private void DrawTitles(DrawingHandleScreen h, Vector2 size, float scale)
    {
        if (PositionSeconds is >= 8.5f and < 15.5f)
        {
            var opacity = CmuTransitClock.Ease(Math.Min(PositionSeconds - 8.5f, 15.5f - PositionSeconds) / 1.1f);
            var origin = size * new Vector2(0.11f, 0.29f);
            SoftEllipse(h, origin + new Vector2(115, 35) * scale, size * 0.47f, Night.WithAlpha(0.7f * opacity));
            TextAt(h, _label, _frontier, origin, scale, Amber.WithAlpha(opacity));
            TextAt(h, _heading, _title, origin + Vector2.UnitY * 24 * scale, scale, Paper.WithAlpha(opacity));
            DrawCode(h, origin + Vector2.UnitY * 124 * scale, scale, opacity);
        }

        foreach (var (start, end, text) in _chapters)
        {
            if (PositionSeconds < start || PositionSeconds > end)
                continue;

            var opacity = CmuTransitClock.Ease(Math.Min(PositionSeconds - start, end - PositionSeconds) / 0.6f);
            var at = size * new Vector2(0.055f, 0.115f);
            if (at.Y < _actions.PixelPosition.Y + _actions.PixelHeight)
                at.Y = _actions.PixelPosition.Y + _actions.PixelHeight + 4 * scale;

            SoftEllipse(h, at + Vector2.UnitX * 90 * scale, new Vector2(350, 105) * scale, Night.WithAlpha(0.85f * opacity));
            TextAt(h, _label, text, at, scale, Paper.WithAlpha(opacity));
            DrawCode(h, at + Vector2.UnitY * 32 * scale, scale, opacity);
        }

        if (PositionSeconds < EndCard)
            return;

        var fade = CmuTransitClock.Ease((PositionSeconds - EndCard) / 1.1f);
        h.DrawRect(new UIBox2(Vector2.Zero, size), Night.WithAlpha(0.71f * fade));
        var center = size / 2;
        DrawCode(h, center - new Vector2(43, 116) * scale, scale, fade);
        TextAt(h, _heading, _welcome, center - Vector2.UnitY * 101 * scale, scale, Paper.WithAlpha(fade), true);
        TextAt(h, _caption, _before, center + Vector2.UnitY * 12 * scale, scale, Color.White.WithAlpha(fade), true);
        TextAt(h, _caption, _after, center + Vector2.UnitY * 54 * scale, scale, Color.White.WithAlpha(fade), true);
    }

    // Two short flashes and one long one, echoed in the opening and closing titles.
    private static void DrawCode(DrawingHandleScreen h, Vector2 at, float scale, float opacity)
    {
        for (var i = 0; i < 3; i++)
        {
            var length = i == 2 ? 42 : 14;
            h.DrawRect(UIBox2.FromDimensions(at + Vector2.UnitX * (i * 22 * scale), new Vector2(length, 3) * scale),
                Amber.WithAlpha(opacity));
        }
    }

    private static void TextAt(DrawingHandleScreen h, Font font, string text, Vector2 at, float scale, Color color,
        bool centered = false)
    {
        if (centered)
            at.X -= h.GetDimensions(font, text, scale).X / 2;
        at = Vector2.Round(at);
        h.DrawString(font, at + new Vector2(1, 2), text, scale, Color.Black.WithAlpha(color.A * 0.9f));
        h.DrawString(font, at, text, scale, color);
    }

    private void DrawCaptions(DrawingHandleScreen h, Vector2 size, float scale)
    {
        var cue = SubtitleAt(PositionSeconds);
        var gap = 12 * UIScale;
        var track = size.Y - gap - _chrome * (_controls.PixelHeight + 14 * UIScale);
        var baseline = track - 20 * scale;
        var lineHeight = _caption.GetLineHeight(scale);
        Shade(h, size.X, 0, Math.Max(_skip.PixelHeight + 3 * gap, 75 * scale), 0.36f + _chrome * 0.3f);
        Shade(h, size.X, size.Y, baseline - size.Y - 4.6f * lineHeight, 0.77f + _chrome * 0.14f);

        if (cue >= 0)
        {
            var lines = _lines[cue];
            for (var i = 0; i < lines.Length; i++)
            {
                var pos = new Vector2(size.X / 2, baseline - (lines.Length - i) * lineHeight);
                TextAt(h, _caption, lines[i], pos, scale, Color.White, true);
            }
        }

        if (_chrome <= 0)
            return;

        var span = MathF.Min(size.X * 0.86f, 880 * scale);
        var left = (size.X - span) / 2;
        var bottom = track + Math.Max(2, 3 * scale);
        h.DrawRect(new UIBox2(left, track, left + span, bottom), Color.White.WithAlpha(0.28f * _chrome));
        h.DrawRect(new UIBox2(left, track, left + span * PositionSeconds / Duration, bottom), Amber.WithAlpha(_chrome));
    }

    private void Shade(DrawingHandleScreen h, float width, float from, float depth, float opacity)
    {
        if (opacity <= 0)
            return;

        var strips = _gradient.Length / 2 - 1;
        for (var i = 0; i <= strips; i++)
        {
            var t = (float) i / strips;
            var y = from + t * depth;
            var ink = Color.FromSrgb(Night).WithAlpha(opacity * (1 - CmuTransitClock.Ease((t - 0.28f) / 0.72f)));
            _gradient[2 * i] = new(new Vector2(0, y), Vector2.Zero, ink);
            _gradient[2 * i + 1] = new(new Vector2(width, y), Vector2.Zero, ink);
        }

        h.DrawPrimitives(DrawPrimitiveTopology.TriangleStrip, Texture.White, _gradient);
    }
}
