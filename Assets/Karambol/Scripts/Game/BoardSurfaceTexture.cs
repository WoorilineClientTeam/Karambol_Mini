using System;
using Karambol.Core;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Draws the playing surface (wood, base lines, base circles, centre circles, arrows, pockets) straight
    /// from <see cref="BoardSpec"/>, so the markings always match the simulation. The wood is a picture
    /// (<see cref="WoodSource"/>, stretched over the board) when one is given, else drawn from noise.
    /// </summary>
    public static class BoardSurfaceTexture
    {
        private const double LineWidth = 0.0012;

        private static readonly Color32 Ink = new Color32(48, 30, 18, 255);
        private static readonly Color32 Red = new Color32(186, 32, 38, 255);
        private static readonly Color32 Hole = new Color32(14, 11, 9, 255);

        public static Texture2D Create(BoardSpec board, int resolution)
        {
            var texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, true, false)
            {
                name = "BoardSurface (generated)",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
            };
            texture.SetPixels32(Render(board, resolution));
            texture.Apply(true, true);
            return texture;
        }

        /// <summary>
        /// Row-major pixels, row 0 at the south edge (-Y), covering exactly the playing surface. This is slow
        /// (seconds at 1024 px), so games use the texture baked in the editor and only fall back to drawing it.
        /// <paramref name="parallel"/> splits the rows across threads (editor baking; not for WebGL).
        /// </summary>
        public static Color32[] Render(BoardSpec board, int resolution, bool parallel = false, WoodSource wood = null)
        {
            var pixels = new Color32[resolution * resolution];
            double size = board.HalfSize * 2;
            double px = size / resolution;

            void Row(int j)
            {
                double y = (j + 0.5) * px - board.HalfSize;
                for (int i = 0; i < resolution; i++)
                {
                    double x = (i + 0.5) * px - board.HalfSize;
                    pixels[j * resolution + i] = Shade(board, new Vec2(x, y), px, wood);
                }
            }

            if (parallel)
            {
                System.Threading.Tasks.Parallel.For(0, resolution, Row);
            }
            else
            {
                for (int j = 0; j < resolution; j++)
                {
                    Row(j);
                }
            }

            return pixels;
        }

        private static readonly Color WoodLight = new Color32(238, 208, 160, 255);
        private static readonly Color WoodDark = new Color32(205, 160, 104, 255);

        /// <summary>A wood picture to lay under the markings: row-major pixels, row 0 at the south edge.</summary>
        public sealed class WoodSource
        {
            public Color32[] Pixels;
            public int Width;
            public int Height;

            /// <summary>Bilinear sample at (u, v) in 0..1 across the board.</summary>
            public Color Sample(double u, double v)
            {
                double x = Math.Max(0, Math.Min(Width - 1, u * Width - 0.5));
                double y = Math.Max(0, Math.Min(Height - 1, v * Height - 0.5));
                int x0 = (int)x, y0 = (int)y;
                int x1 = Math.Min(Width - 1, x0 + 1), y1 = Math.Min(Height - 1, y0 + 1);
                float fx = (float)(x - x0), fy = (float)(y - y0);
                Color a = Color.Lerp(Pixels[y0 * Width + x0], Pixels[y0 * Width + x1], fx);
                Color c = Color.Lerp(Pixels[y1 * Width + x0], Pixels[y1 * Width + x1], fx);
                return Color.Lerp(a, c, fy);
            }
        }

        private static Color32 Shade(BoardSpec b, Vec2 p, double px, WoodSource source)
        {
            // Wood with the grain running away from seat 0, a touch darker towards the frame.
            Color wood = source != null
                ? source.Sample((p.X + b.HalfSize) / (2 * b.HalfSize), (p.Y + b.HalfSize) / (2 * b.HalfSize))
                : ProceduralArt.WoodColor(p.X, p.Y, WoodLight, WoodDark, 26, 11);
            double edge = Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) / b.HalfSize;
            double vignette = 1 - 0.1 * Math.Max(0, (edge - 0.8) / 0.2);
            Color32 c = Scale(wood, vignette);

            double half = LineWidth * 0.5;

            // Base lines and base circles for each seat.
            for (int seat = 0; seat < BoardSpec.SeatCount; seat++)
            {
                Vec2 f = BoardSpec.SeatForward(seat);
                Vec2 r = BoardSpec.SeatRight(seat);
                double m = b.StrikerMaxOffset;
                double d = b.StrikerLineDistance;

                for (int line = -1; line <= 1; line += 2)
                {
                    double lineDistance = d + line * b.BaselineWidth * 0.5;
                    Vec2 a = r * -m - f * lineDistance;
                    Vec2 e = r * m - f * lineDistance;
                    c = Blend(c, Ink, Stroke(SegmentDistance(p, a, e), half, px));
                }

                for (int side = -1; side <= 1; side += 2)
                {
                    Vec2 center = r * (side * m) - f * d;
                    double dist = Vec2.Distance(p, center);
                    c = Blend(c, Red, Fill(dist - b.BaseCircleRadius, px));
                    c = Blend(c, Ink, Stroke(Math.Abs(dist - b.BaseCircleRadius), half, px));
                }
            }

            // Centre circle (queen spot) and outer circle. Outlined only: a red fill the size of a coin
            // reads as a second queen once the real one has moved.
            double fromCenter = p.Length;
            c = Blend(c, Ink, Stroke(Math.Abs(fromCenter - b.CenterCircleRadius), half, px));
            c = Blend(c, Ink, Stroke(Math.Abs(fromCenter - b.OuterCircleRadius), half, px));

            // Diagonal arrows pointing at the pockets (approximate ICF placement).
            for (int k = 0; k < BoardSpec.PocketCount; k++)
            {
                Vec2 pocket = b.PocketCenter(k);
                Vec2 u = pocket.Normalized;
                double tip = pocket.Length - b.PocketRadius - 0.05;
                Vec2 head = u * tip;
                Vec2 tail = u * (tip - 0.267);
                c = Blend(c, Ink, Stroke(SegmentDistance(p, tail, head), half, px));

                Vec2 back = head - u * 0.018;
                Vec2 side = u.Perp * 0.009;
                c = Blend(c, Ink, Stroke(SegmentDistance(p, head, back + side), half, px));
                c = Blend(c, Ink, Stroke(SegmentDistance(p, head, back - side), half, px));
                c = Blend(c, Ink, Stroke(Math.Abs(Vec2.Distance(p, tail) - 0.0318), half, px));
            }

            // Pockets last, so nothing is drawn over the holes.
            for (int k = 0; k < BoardSpec.PocketCount; k++)
            {
                double dist = Vec2.Distance(p, b.PocketCenter(k));
                c = Blend(c, Ink, Fill(dist - b.PocketRadius - LineWidth, px));
                c = Blend(c, Hole, Fill(dist - b.PocketRadius, px));
            }

            return c;
        }

        private static double SegmentDistance(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            double t = Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / ab.LengthSquared));
            return Vec2.Distance(p, a + ab * t);
        }

        /// <summary>Anti-aliased coverage of a line whose centre is <paramref name="distance"/> away.</summary>
        private static double Stroke(double distance, double halfWidth, double px) => Clamp01((halfWidth - distance) / px + 0.5);

        /// <summary>Anti-aliased coverage of a filled shape given the signed distance to its edge (negative inside).</summary>
        private static double Fill(double signedDistance, double px) => Clamp01(0.5 - signedDistance / px);

        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        private static Color32 Blend(Color32 under, Color32 over, double alpha)
        {
            if (alpha <= 0)
            {
                return under;
            }

            float a = (float)alpha;
            return new Color32(
                (byte)(under.r + (over.r - under.r) * a),
                (byte)(under.g + (over.g - under.g) * a),
                (byte)(under.b + (over.b - under.b) * a),
                255);
        }

        private static Color32 Scale(Color c, double s) => Scale((Color32)c, s);

        private static Color32 Scale(Color32 c, double s) => new Color32(
            (byte)Math.Min(255, c.r * s),
            (byte)Math.Min(255, c.g * s),
            (byte)Math.Min(255, c.b * s),
            255);
    }
}
