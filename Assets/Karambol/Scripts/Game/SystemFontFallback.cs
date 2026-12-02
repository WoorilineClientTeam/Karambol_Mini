using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;

namespace Karambol.Game
{
    /// <summary>
    /// The game's fonts carry only the characters its own text uses, so a player's name in Hangul, kana or hanzi
    /// may need more. At run time this adds the device's own CJK font (Noto Sans CJK on Android, Malgun Gothic,
    /// Yu Gothic or Microsoft JhengHei on Windows, the system fonts on Apple devices) as the last fallback of every
    /// UI font: nothing ships, and glyphs are drawn only when a name needs them.
    /// <para>
    /// The system fonts are made once and kept (never unloaded), and found again by name after a script reload:
    /// text drawn in one play session in the editor keeps pointing at their materials in the next.
    /// </para>
    /// </summary>
    public static class SystemFontFallback
    {
        private const string NamePrefix = "System fallback ";

        private static readonly List<FontAsset> added = new List<FontAsset>();
        private static readonly List<FontAsset> targets = new List<FontAsset>();
        private static bool attached;
        private static bool made;

        /// <summary>Adds the system fonts to <paramref name="uiFonts"/>' fallbacks (once).</summary>
        public static void Attach(IEnumerable<FontAsset> uiFonts)
        {
            if (attached || uiFonts == null)
            {
                return;
            }

            attached = true;
            if (!made)
            {
                made = true;
                added.Clear();
                foreach (FontAsset existing in Resources.FindObjectsOfTypeAll<FontAsset>())
                {
                    if (existing != null && existing.name.StartsWith(NamePrefix, StringComparison.Ordinal)) added.Add(existing);
                }

                if (added.Count == 0)
                {
                    foreach (FontAsset system in CreateSystemFonts())
                    {
                        system.name = NamePrefix + added.Count;
                        // DontSave: kept when play mode ends (the editor destroys what play mode made otherwise).
                        system.hideFlags = HideFlags.DontSave;
                        if (system.material != null) system.material.hideFlags = HideFlags.DontSave;
                        foreach (Texture2D atlas in system.atlasTextures)
                        {
                            if (atlas != null) atlas.hideFlags = HideFlags.DontSave;
                        }
                        added.Add(system);
                    }
                }

                added.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            }

            foreach (FontAsset font in uiFonts)
            {
                if (font == null) continue;
                targets.Add(font);
                foreach (FontAsset system in added)
                {
                    if (!font.fallbackFontAssetTable.Contains(system)) font.fallbackFontAssetTable.Add(system);
                }
            }

            // In the editor the font assets keep play mode's changes: take the system fonts out again.
            Application.quitting += Detach;
        }

        /// <summary>
        /// <paramref name="text"/> without the characters no font here can draw (checked through every fallback,
        /// system fonts included).
        /// </summary>
        public static string Drawable(string text)
        {
            if (string.IsNullOrEmpty(text) || targets.Count == 0)
            {
                return text ?? "";
            }

            if (targets[0].HasCharacters(text, out uint[] missing, true, true) || missing == null || missing.Length == 0)
            {
                return text;
            }

            var keep = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (Array.IndexOf(missing, (uint)c) < 0) keep.Append(c);
            }

            return keep.ToString();
        }

        private static void Detach()
        {
            foreach (FontAsset font in targets)
            {
                if (font == null) continue;
                font.fallbackFontAssetTable.RemoveAll(f => f == null || added.Contains(f));
            }

            // The fonts themselves stay (see the class notes); only the links from the game's fonts go.
            targets.Clear();
            attached = false;
            Application.quitting -= Detach;
        }

        private static IEnumerable<FontAsset> CreateSystemFonts()
        {
            var fonts = new List<FontAsset>();
#if UNITY_ANDROID && !UNITY_EDITOR
            // Noto Sans CJK has Hangul, kana and hanzi in every face; face 1 is the Korean one.
            (string path, int face)[] files =
            {
                ("/system/fonts/NotoSansCJK-Regular.ttc", 1),
                ("/system/fonts/NotoSansCJKkr-Regular.otf", 0),
                ("/system/fonts/DroidSansFallback.ttf", 0),
            };
            foreach ((string path, int face) in files)
            {
                if (!File.Exists(path)) continue;
                FontAsset font = Try(() => FontAsset.CreateFontAsset(path, face, 64, 6, GlyphRenderMode.SDFAA, 1024, 1024));
                if (font != null)
                {
                    fonts.Add(font);
                    break;
                }
            }
#else
            string[] families = { "Malgun Gothic", "Yu Gothic", "Microsoft JhengHei", "Apple SD Gothic Neo", "Hiragino Sans", "PingFang TC" };
            foreach (string family in families)
            {
                FontAsset font = Try(() => FontAsset.CreateFontAsset(family, "Regular", 64));
                if (font != null) fonts.Add(font);
            }
#endif
            return fonts;
        }

        private static FontAsset Try(Func<FontAsset> create)
        {
            try
            {
                return create();
            }
            catch (Exception e)
            {
                Debug.Log($"[Fonts] no system font: {e.Message}");
                return null;
            }
        }
    }
}
