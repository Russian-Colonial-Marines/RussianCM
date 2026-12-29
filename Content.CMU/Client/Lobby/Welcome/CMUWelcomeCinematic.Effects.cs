using System.Numerics;
using Robust.Client.Graphics;

namespace Content.Client.CMU14.Lobby;

internal sealed partial class CMUWelcomeCinematic
{
    private readonly DrawVertexUV2DColor[] _ellipse = new DrawVertexUV2DColor[26];

    private void DrawAction(DrawingHandleScreen h, string scene, Vector2 origin, Vector2 frame, float age,
        float mix, bool reduced)
    {
        if (scene == "approach")
        {
            Land(h, origin, frame, reduced ? 4 : age, mix);
            return;
        }

        if (reduced)
            return;

        var time = PositionSeconds;
        var width = frame.X;
        switch (scene)
        {
            case "journal":
            case "answer":
                Rain(h, origin + frame * new Vector2(0.43f, 0.01f), frame * new Vector2(0.57f, 0.18f), time, 48, mix);
                if (scene == "answer")
                    Lamp(h, origin + frame * new Vector2(0.29f, 0.57f), width * 0.025f, Pulse(time - 98.32f, 0.4f));
                break;
            case "home":
                Lamp(h, origin + frame * new Vector2(0.535f, 0.365f), width * 0.018f, Message(time - 33.52f));
                // Two clicks from the kitchen, answered later by the tower lamp.
                var kitchen = Pulse(time - 40.12f, 0.32f) + Pulse(time - 40.88f, 0.32f);
                SoftEllipse(h, origin + frame * new Vector2(0.17f, 0.28f), frame * 0.68f, Night.WithAlpha(0.68f * kitchen));
                Steam(h, origin + frame * new Vector2(0.28f, 0.66f), width, age, mix);
                break;
            case "frontier":
            case "watch":
            case "gate":
            case "patrol":
            case "listening":
            case "lever":
            case "stranger":
                Rain(h, origin, frame, time, 185, mix);
                break;
            case "tower":
                Rain(h, origin, frame, time, 235, mix);
                var reply = Pulse(time - 99.61f, 0.36f) + Pulse(time - 100.31f, 0.36f);
                Lamp(h, origin + frame * new Vector2(0.666f, 0.377f), width * 0.058f, reply);
                break;
            case "beacon":
                Rain(h, origin, frame, time, 190, mix);
                var light = Message(time - 50.48f) + Message(time - 53.7f);
                Lamp(h, origin + frame * new Vector2(0.718f, 0.636f), width * 0.014f, light);
                SoftEllipse(h, origin + frame * new Vector2(0.718f, 0.716f), frame * new Vector2(0.012f, 0.084f),
                    Amber.WithAlpha(light * 0.75f));
                break;
            case "signal":
                Rain(h, origin + frame * new Vector2(0.36f, 0.04f), frame * new Vector2(0.24f, 0.61f), time, 42, mix);
                Glow(h, origin + frame * new Vector2(0.515f, 0.281f), width * 0.019f,
                    mix * MathF.Max(0, MathF.Sin(age * 4)));
                break;
            case "rescue":
                Glow(h, origin + frame * new Vector2(0.375f, 0.22f), width * 0.11f,
                    mix * (0.67f + 0.12f * MathF.Sin(age * 5)));
                break;
            case "tea":
                Steam(h, origin + frame * new Vector2(0.425f, 0.77f), width, age, mix);
                break;
            case "colony":
            case "crew":
            case "partner":
            case "squad":
            case "dawn":
                Dust(h, origin, frame, age, mix);
                break;
        }
    }

    private static float Pulse(float age, float duration) =>
        CmuTransitClock.Ease(age / 0.07f) * CmuTransitClock.Ease((duration - age) / 0.1f);

    private static float Message(float age) =>
        Pulse(age, 0.32f) + Pulse(age - 0.59f, 0.32f) + Pulse(age - 1.27f, 1.01f);

    private void Lamp(DrawingHandleScreen h, Vector2 center, float radius, float light)
    {
        if (light <= 0)
            return;

        SoftEllipse(h, center, new Vector2(radius * 4), Amber.WithAlpha(0.46f * light));
        SoftEllipse(h, center, new Vector2(radius * 7, radius * 0.22f), Paper.WithAlpha(0.56f * light));
        SoftEllipse(h, center, new Vector2(radius * 1.6f), Paper.WithAlpha(light));
        SoftEllipse(h, center, new Vector2(radius), Color.White.WithAlpha(light));
    }

    private void Steam(DrawingHandleScreen h, Vector2 spout, float width, float time, float mix)
    {
        for (var i = 0; i < 16; i++)
        {
            var t = (time * 0.37f + i / 16f) % 1;
            var x = 0.014f * MathF.Sin(5 * t + 2 * time) * t;
            var center = spout + new Vector2(x, -0.092f * t) * width;
            var size = new Vector2(0.003f + t * 0.016f, 0.015f) * width;
            SoftEllipse(h, center, size, Paper.WithAlpha(mix * 0.06f * MathF.Sin(t * MathF.PI)));
        }
    }

    private void Land(DrawingHandleScreen h, Vector2 origin, Vector2 frame, float age, float mix)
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
        SoftEllipse(h, ground, shadow, Color.Black.WithAlpha(0.82f * t * mix));
        h.DrawTextureRect(_shuttle, UIBox2.FromDimensions(ship, size), Color.White.WithAlpha(mix));
        var power = mix * (1 - CmuTransitClock.Ease((age - 6.6f) / 1.2f)) * (0.89f + 0.1f * MathF.Sin(age * 19));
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

    private static void Rain(DrawingHandleScreen h, Vector2 origin, Vector2 size, float time, int count, float mix)
    {
        for (var i = 0; i < count; i++)
        {
            var speed = 1.1f + i % 7 * 0.15f;
            var y = (i * 0.382f + time * speed) % 1;
            var x = (i * 0.618f + 0.08f * (1 - y)) % 1;
            var drop = origin + size * new Vector2(x, y);
            var streak = size.Y * speed * new Vector2(-0.002f, 0.016f);
            h.DrawLine(drop, drop + streak, Color.White.WithAlpha(0.075f * speed * mix));
        }
    }

    private static void Dust(DrawingHandleScreen h, Vector2 origin, Vector2 size, float time, float mix)
    {
        for (var i = 1; i <= 72; i++)
        {
            var drift = new Vector2(MathF.Sin(time * 0.6f + i) * 0.02f, -time * 0.015f);
            var spot = new Vector2(i * 0.618f % 1, i * 0.217f % 1);
            var alpha = 0.25f + 0.22f * MathF.Sin(time * 1.8f + i);
            h.DrawCircle(origin + (spot + drift) * size, size.X * 0.00045f * (1 + i % 3), Amber.WithAlpha(alpha * mix));
        }
    }
}
