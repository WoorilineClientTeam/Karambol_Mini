using System;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Code-made art: value noise, wood grain, the ring pattern on carrom men, a bevelled disc mesh, and the
    /// board's shapes (the surface with its pocket holes, the cups under them, the mitred frame).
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

        // ---------- board geometry ----------

        /// <summary>
        /// The playing surface: a square of half-size <paramref name="half"/> on the XZ plane with a round hole at
        /// each corner pocket (each hole touching the two cushions at its corner, as <see cref="Karambol.Core.BoardSpec.PocketCenter"/>).
        /// Planar UVs across the square, normal up. The square is cut in a 3 x 3 grid: plain cells in the middle and
        /// along the sides, and in each corner a ring from the hole's edge out to the cell's edge.
        /// </summary>
        public static Mesh BoardSurfaceMesh(float half, float pocketRadius, int segments, string meshName)
        {
            var vertices = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            float cell = Mathf.Min(half, 2 * pocketRadius + 0.02f);
            float[] grid = { -half, -half + cell, half - cell, half };

            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    if (i != 1 && j != 1) continue;   // a corner: done below
                    int a = vertices.Count;
                    vertices.Add(new Vector3(grid[i], 0, grid[j]));
                    vertices.Add(new Vector3(grid[i + 1], 0, grid[j]));
                    vertices.Add(new Vector3(grid[i + 1], 0, grid[j + 1]));
                    vertices.Add(new Vector3(grid[i], 0, grid[j + 1]));
                    AddUp(triangles, vertices, a, a + 1, a + 2);
                    AddUp(triangles, vertices, a, a + 2, a + 3);
                }
            }

            for (int i = 0; i < 3; i += 2)
            {
                for (int j = 0; j < 3; j += 2)
                {
                    float x0 = grid[i], x1 = grid[i + 1], z0 = grid[j], z1 = grid[j + 1];
                    float cx = i == 0 ? -half + pocketRadius : half - pocketRadius;
                    float cz = j == 0 ? -half + pocketRadius : half - pocketRadius;

                    // Rays from the hole's centre: evenly round, plus one through each corner of the cell.
                    var angles = new System.Collections.Generic.List<float>();
                    for (int s = 0; s < segments; s++) angles.Add(s * Mathf.PI * 2 / segments);
                    foreach (Vector2 k in new[] { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) })
                    {
                        float a = Mathf.Atan2(k.y - cz, k.x - cx);
                        angles.Add(a < 0 ? a + Mathf.PI * 2 : a);
                    }

                    angles.Sort();
                    int first = vertices.Count;
                    foreach (float a in angles)
                    {
                        var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        float t = float.MaxValue;
                        if (d.x > 1e-6f) t = Mathf.Min(t, (x1 - cx) / d.x);
                        if (d.x < -1e-6f) t = Mathf.Min(t, (x0 - cx) / d.x);
                        if (d.y > 1e-6f) t = Mathf.Min(t, (z1 - cz) / d.y);
                        if (d.y < -1e-6f) t = Mathf.Min(t, (z0 - cz) / d.y);
                        vertices.Add(new Vector3(cx + pocketRadius * d.x, 0, cz + pocketRadius * d.y));
                        vertices.Add(new Vector3(cx + t * d.x, 0, cz + t * d.y));
                    }

                    int n = angles.Count;
                    for (int s = 0; s < n; s++)
                    {
                        int inner = first + 2 * s, outer = inner + 1;
                        int nextInner = first + 2 * ((s + 1) % n), nextOuter = nextInner + 1;
                        AddUp(triangles, vertices, inner, outer, nextOuter);
                        AddUp(triangles, vertices, inner, nextOuter, nextInner);
                    }
                }
            }

            var uvs = new Vector2[vertices.Count];
            var normals = new Vector3[vertices.Count];
            var tangents = new Vector4[vertices.Count];
            for (int v = 0; v < vertices.Count; v++)
            {
                uvs[v] = new Vector2((vertices[v].x + half) / (2 * half), (vertices[v].z + half) / (2 * half));
                normals[v] = Vector3.up;
                tangents[v] = new Vector4(1, 0, 0, 1);
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.uv = uvs;
            mesh.normals = normals;
            mesh.tangents = tangents;
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// The cup under a pocket: a wall facing inwards from the surface down to <paramref name="depth"/>, and a
        /// floor. Origin at the hole's centre on the surface. The wall's UVs keep square cells
        /// (<paramref name="wallRepeats"/> round the circumference) for a net texture.
        /// </summary>
        public static Mesh PocketCupMesh(float radius, float depth, int segments, float wallRepeats, string meshName)
        {
            int ring = segments + 1;
            var vertices = new Vector3[ring * 2 + segments + 1];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            float cellSize = Mathf.PI * 2 * radius / wallRepeats;
            for (int s = 0; s < ring; s++)
            {
                float a = s / (float)segments * Mathf.PI * 2;
                float c = Mathf.Cos(a), sn = Mathf.Sin(a);
                var inward = new Vector3(-c, 0, -sn);
                vertices[s] = new Vector3(radius * c, 0, radius * sn);
                vertices[ring + s] = new Vector3(radius * c, -depth, radius * sn);
                normals[s] = normals[ring + s] = inward;
                uvs[s] = new Vector2(s / (float)segments * wallRepeats, depth / cellSize);
                uvs[ring + s] = new Vector2(s / (float)segments * wallRepeats, 0);
            }

            int floor = ring * 2;
            for (int s = 0; s < segments; s++)
            {
                float a = s / (float)segments * Mathf.PI * 2;
                vertices[floor + s] = new Vector3(radius * Mathf.Cos(a), -depth, radius * Mathf.Sin(a));
                normals[floor + s] = Vector3.up;
                uvs[floor + s] = new Vector2(vertices[floor + s].x / cellSize, vertices[floor + s].z / cellSize);
            }

            int centre = floor + segments;
            vertices[centre] = new Vector3(0, -depth, 0);
            normals[centre] = Vector3.up;
            uvs[centre] = Vector2.zero;

            var triangles = new System.Collections.Generic.List<int>();
            for (int s = 0; s < segments; s++)
            {
                AddFacing(triangles, vertices, normals, s, s + 1, ring + s);
                AddFacing(triangles, vertices, normals, s + 1, ring + s + 1, ring + s);
                AddFacing(triangles, vertices, normals, centre, floor + s, floor + (s + 1) % segments);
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

        /// <summary>
        /// The frame round a board of half-size <paramref name="half"/>: one piece, mitred at the corners like a
        /// picture frame. Its section, from the cushion (the board's edge) outwards: a straight inner wall, a
        /// small rounded lip, a flat top, a fuller rounded outer edge, and the outer side down to
        /// <paramref name="below"/> under the surface. Wood grain (texture U) runs along each side.
        /// </summary>
        public static Mesh FrameMesh(float half, float width, float height, float below, float innerRound, float outerRound, string meshName)
        {
            // Section points (u outwards from the cushion, y up) with their normals.
            var section = new System.Collections.Generic.List<(float u, float y, Vector2 n)>
            {
                (0, -0.002f, new Vector2(-1, 0)),
            };
            AddArc(section, innerRound, height - innerRound, innerRound, 180, 90, 6);
            AddArc(section, width - outerRound, height - outerRound, outerRound, 90, 0, 10);
            section.Add((width, -below, new Vector2(1, 0)));

            var length = new float[section.Count];
            for (int p = 1; p < section.Count; p++)
            {
                length[p] = length[p - 1] + Vector2.Distance(new Vector2(section[p].u, section[p].y), new Vector2(section[p - 1].u, section[p - 1].y));
            }

            float total = length[section.Count - 1];
            float outer = half + width;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var uvs = new System.Collections.Generic.List<Vector2>();
            var triangles = new System.Collections.Generic.List<int>();

            // Each side: outwards axis o, along axis t. A section point u from the cushion spans the side between
            // the two mitres, from -(half + u) to +(half + u) along t.
            var sides = new[] { (o: new Vector3(0, 0, 1), t: new Vector3(1, 0, 0)), (o: new Vector3(1, 0, 0), t: new Vector3(0, 0, -1)), (o: new Vector3(0, 0, -1), t: new Vector3(-1, 0, 0)), (o: new Vector3(-1, 0, 0), t: new Vector3(0, 0, 1)) };
            foreach ((Vector3 o, Vector3 t) in sides)
            {
                int first = vertices.Count;
                for (int p = 0; p < section.Count; p++)
                {
                    (float u, float y, Vector2 n) = section[p];
                    float reach = half + u;
                    Vector3 normal = (o * n.x + Vector3.up * n.y).normalized;
                    foreach (float s in new[] { -reach, reach })
                    {
                        vertices.Add(o * (half + u) + t * s + Vector3.up * y);
                        normals.Add(normal);
                        uvs.Add(new Vector2((s + outer) / (2 * outer), length[p] / total));
                    }
                }

                Vector3[] v = vertices.ToArray();
                Vector3[] nn = normals.ToArray();
                for (int p = 0; p < section.Count - 1; p++)
                {
                    int a = first + 2 * p, b = a + 1, c = a + 2, d = a + 3;
                    AddFacing(triangles, v, nn, a, b, c);
                    AddFacing(triangles, v, nn, b, d, c);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Points of a quarter-round in a section, from <paramref name="from"/> to <paramref name="to"/> degrees, with outward normals.</summary>
        private static void AddArc(System.Collections.Generic.List<(float u, float y, Vector2 n)> section, float cu, float cy, float r, float from, float to, int steps)
        {
            for (int s = 0; s <= steps; s++)
            {
                float a = Mathf.Lerp(from, to, s / (float)steps) * Mathf.Deg2Rad;
                var n = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                section.Add((cu + r * n.x, cy + r * n.y, n));
            }
        }

        /// <summary>
        /// A soft round shadow for under a disc: black, opaque in the middle and fading out towards the edge
        /// (alpha only matters). The disc hides the middle; what shows is a soft ring of shade round its foot.
        /// </summary>
        public static Texture2D ContactShadowTexture(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Contact Shadow", wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float r = Mathf.Sqrt((x + 0.5f - half) * (x + 0.5f - half) + (y + 0.5f - half) * (y + 0.5f - half)) / half;
                    float a = 1 - Mathf.SmoothStep(0.5f, 1f, r);
                    pixels[y * size + x] = new Color32(0, 0, 0, (byte)(255 * a * a));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(true);
            return texture;
        }

        /// <summary>A flat 1 x 1 square on the XZ plane facing up, centred on the origin, white vertex colour.</summary>
        public static Mesh FlatQuad(string meshName)
        {
            var mesh = new Mesh { name = meshName };
            mesh.vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, -0.5f), new Vector3(0.5f, 0, 0.5f), new Vector3(-0.5f, 0, 0.5f) };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.colors32 = new[] { new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>A pocket's net: dark cord in a diamond mesh over black, tiling.</summary>
        public static Texture2D NetTexture(int size, int cells)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Pocket Net", wrapMode = TextureWrapMode.Repeat };
            var pixels = new Color32[size * size];
            float cord = 0.09f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size * cells, v = y / (float)size * cells;
                    float d1 = Mathf.Abs(Mathf.Repeat(u + v, 1f) - 0.5f);
                    float d2 = Mathf.Abs(Mathf.Repeat(u - v, 1f) - 0.5f);
                    float line = Mathf.Max(Mathf.Clamp01(1 - (0.5f - d1) / cord), Mathf.Clamp01(1 - (0.5f - d2) / cord));
                    float twist = 0.85f + 0.15f * (float)Noise(x * 0.35, y * 0.35, 5);
                    float k = line * line * twist;
                    pixels[y * size + x] = new Color32((byte)(8 + 78 * k), (byte)(6 + 64 * k), (byte)(5 + 50 * k), 255);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(true);
            return texture;
        }

        /// <summary>Adds a triangle facing up (+Y), skipping slivers.</summary>
        private static void AddUp(System.Collections.Generic.List<int> tris, System.Collections.Generic.List<Vector3> v, int a, int b, int c)
        {
            Vector3 face = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (face.sqrMagnitude < 1e-16f) return;
            if (face.y >= 0) { tris.Add(a); tris.Add(b); tris.Add(c); }
            else { tris.Add(a); tris.Add(c); tris.Add(b); }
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
