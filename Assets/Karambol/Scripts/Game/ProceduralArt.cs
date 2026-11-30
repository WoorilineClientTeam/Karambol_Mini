using System;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Code-made art: value noise, wood grain, the ring pattern on carrom men, and a bevelled disc mesh.
    /// Stand-ins until artist-made textures and models replace them; everything is deterministic.
    /// </summary>
    public static class ProceduralArt
    {
        // ---------- noise ----------

        private static double Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (double)0xFFFFFF;
            }
        }

        /// <summary>Smooth value noise in 0..1.</summary>
        public static double Noise(double x, double y, int seed = 0)
        {
            int xi = (int)Math.Floor(x);
            int yi = (int)Math.Floor(y);
            double fx = x - xi;
            double fy = y - yi;
            double u = fx * fx * (3 - 2 * fx);
            double v = fy * fy * (3 - 2 * fy);
            double a = Hash(xi, yi, seed);
            double b = Hash(xi + 1, yi, seed);
            double c = Hash(xi, yi + 1, seed);
            double d = Hash(xi + 1, yi + 1, seed);
            return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
        }

        /// <summary>Fractal (several octaves of) value noise in roughly 0..1.</summary>
        public static double Fbm(double x, double y, int octaves, int seed = 0)
        {
            double sum = 0;
            double amp = 0.5;
            double norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += Noise(x, y, seed + i * 31) * amp;
                norm += amp;
                x *= 2.03;
                y *= 2.03;
                amp *= 0.5;
            }

            return sum / norm;
        }

        // ---------- wood ----------

        /// <summary>
        /// Straight-grained veneer: growth lines run along +Y, spaced about <paramref name="linesPerUnit"/> apart
        /// across X and wobbling with noise, with fine fibres and slow colour variation.
        /// </summary>
        public static Color WoodColor(double x, double y, Color light, Color dark, double linesPerUnit, int seed)
        {
            double warp = Fbm(x * 6, y * 1.1, 4, seed) - 0.5;
            double lines = x * linesPerUnit + warp * 4.5;
            double r = lines - Math.Floor(lines);
            double band = Math.Pow(Math.Abs(Math.Sin(Math.PI * r)), 8);
            double fibre = Fbm(x * 700, y * 18, 2, seed + 7) - 0.5;
            double tone = Fbm(x * 2.2, y * 1.6, 3, seed + 13);
            float mix = (float)Math.Max(0, Math.Min(1, 0.45 * band + 0.35 * (tone - 0.3)));
            Color c = Color.Lerp(light, dark, mix);
            float shade = (float)(1 + 0.07 * fibre);
            return new Color(c.r * shade, c.g * shade, c.b * shade, 1);
        }

        /// <summary>Wood texture with the grain running along U (for long frame bars).</summary>
        public static Texture2D WoodTexture(int width, int height, Color light, Color dark, int seed)
        {
            var pixels = new Color32[width * height];
            for (int j = 0; j < height; j++)
            {
                for (int i = 0; i < width; i++)
                {
                    // Grain along u: swap axes so the lines run across v.
                    pixels[j * width + i] = WoodColor((double)j / height * 0.25, (double)i / width * 1.5, light, dark, 40, seed);
                }
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true, false)
            {
                name = "Wood (generated)",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            return texture;
        }

        // ---------- discs ----------

        /// <summary>
        /// Top pattern for a disc, used with the material's base colour. Coins get turned grooves; the striker
        /// gets finer rings and a centre mark. <paramref name="dark"/> makes the grooves lighter than the face,
        /// so they show on black coins.
        /// </summary>
        public static Texture2D DiscPattern(int size, bool striker, bool dark)
        {
            double[] grooves = striker ? new[] { 0.18, 0.42, 0.62, 0.8 } : new[] { 0.3, 0.56, 0.8 };
            double width = striker ? 0.018 : 0.03;
            var pixels = new Color32[size * size];
            for (int j = 0; j < size; j++)
            {
                for (int i = 0; i < size; i++)
                {
                    double x = (i + 0.5) / size * 2 - 1;
                    double y = (j + 0.5) / size * 2 - 1;
                    double r = Math.Sqrt(x * x + y * y);

                    double groove = 0;
                    foreach (double g in grooves)
                    {
                        groove = Math.Max(groove, Math.Max(0, 1 - Math.Abs(r - g) / width));
                    }

                    if (striker && r < 0.07) groove = Math.Max(groove, 0.8);
                    double rim = r > 0.9 ? (r - 0.9) / 0.1 : 0;
                    double grain = (Fbm(x * 9, y * 9, 3, striker ? 5 : 3) - 0.5) * 0.06;

                    double v = dark
                        ? 0.62 + 0.38 * groove + 0.1 * rim + grain
                        : 1.0 - 0.32 * groove - 0.12 * rim + grain;
                    byte b = (byte)Math.Round(Math.Max(0, Math.Min(1, v)) * 255);
                    pixels[j * size + i] = new Color32(b, b, b, 255);
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                name = striker ? "Striker Pattern" : dark ? "Coin Pattern Dark" : "Coin Pattern Light",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            return texture;
        }

        /// <summary>
        /// A disc of the given size with a rounded top edge, origin at the bottom centre, +Y up. The top and the
        /// bevel take the texture's face (planar UVs across the diameter); the side and bottom take its rim.
        /// </summary>
        public static Mesh DiscMesh(float radius, float thickness, float bevel, int segments, string meshName)
        {
            // Profile from the top centre outwards and down, then the bottom inwards: (radius, height, normal).
            var profile = new System.Collections.Generic.List<(float r, float y, Vector2 n, bool face)>
            {
                (0, thickness, Vector2.up, true),
                (radius - bevel, thickness, Vector2.up, true),
            };

            const int bevelSteps = 4;
            for (int s = 1; s <= bevelSteps; s++)
            {
                float a = Mathf.PI * 0.5f * (1 - s / (float)bevelSteps);
                var n = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                profile.Add((radius - bevel + bevel * n.x, thickness - bevel + bevel * n.y, n, true));
            }

            profile.Add((radius, 0, Vector2.right, false));
            profile.Add((radius, 0, Vector2.down, false));
            profile.Add((0, 0, Vector2.down, false));

            int ring = segments + 1;
            var vertices = new Vector3[profile.Count * ring];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];

            for (int p = 0; p < profile.Count; p++)
            {
                (float r, float y, Vector2 n, bool face) = profile[p];
                for (int s = 0; s < ring; s++)
                {
                    float a = s / (float)segments * Mathf.PI * 2;
                    float c = Mathf.Cos(a);
                    float sn = Mathf.Sin(a);
                    int v = p * ring + s;
                    vertices[v] = new Vector3(r * c, y, r * sn);
                    normals[v] = new Vector3(n.x * c, n.y, n.x * sn).normalized;
                    float uvR = face ? 0.98f * r / radius : 0.97f;
                    uvs[v] = new Vector2(0.5f + 0.5f * uvR * c, 0.5f + 0.5f * uvR * sn);
                }
            }

            var triangles = new System.Collections.Generic.List<int>();
            for (int p = 0; p < profile.Count - 1; p++)
            {
                for (int s = 0; s < segments; s++)
                {
                    int a = p * ring + s;
                    int b = p * ring + s + 1;
                    int c = (p + 1) * ring + s;
                    int d = (p + 1) * ring + s + 1;
                    AddFacing(triangles, vertices, normals, a, b, c);
                    AddFacing(triangles, vertices, normals, b, d, c);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Adds a triangle wound so it faces the way its vertex normals point (skips slivers of zero area).</summary>
        private static void AddFacing(System.Collections.Generic.List<int> tris, Vector3[] v, Vector3[] n, int a, int b, int c)
        {
            Vector3 face = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (face.sqrMagnitude < 1e-16f)
            {
                return;
            }

            Vector3 want = n[a] + n[b] + n[c];
            if (Vector3.Dot(face, want) >= 0)
            {
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            else
            {
                tris.Add(a); tris.Add(c); tris.Add(b);
            }
        }
    }
}
