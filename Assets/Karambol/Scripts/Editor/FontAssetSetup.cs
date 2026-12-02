using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;

namespace Karambol.EditorTools
{
    /// <summary>
    /// Makes the UI font assets from the cut-down Noto fonts in Assets/Karambol/UI/Fonts (see
    /// tools/fonts/make_fonts.py): one dynamic SDF asset per font, glyphs drawn into the atlas as they are first
    /// shown. Each falls back to the others, so a Korean name in an English screen (the language list) still
    /// renders. GameUi.uss picks the font per language. Run again after making new font files.
    /// The display font (Alfa Slab One, Latin only, for the title and scores) is used as downloaded and falls
    /// back to Noto Sans.
    /// </summary>
    public static class FontAssetSetup
    {
        private const string Folder = "Assets/Karambol/UI/Fonts/";

        /// <summary>Font names, Latin first (it carries every language's fallbacks).</summary>
        private static readonly string[] Names = { "NotoSans", "NotoSansKR", "NotoSansJP", "NotoSansTC", "NotoSansThai" };

        /// <summary>Display font: file name (without .ttf) and asset name.</summary>
        private const string DisplayFile = "AlfaSlabOne-Regular";
        private const string DisplayName = "AlfaSlabOne";

        private static IEnumerable<string> AssetNames()
        {
            foreach (string name in Names) yield return name;
            yield return DisplayName;
        }

        [MenuItem("Karambol/Localization/Build Font Assets")]
        public static void BuildMenu() => Debug.Log(Build());

        /// <summary>
        /// Playing in the editor draws glyphs into the dynamic atlases (megabytes of texture in the asset files).
        /// They are cleared on leaving play mode, so the committed assets stay a few KB; players draw their own.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void ClearAfterPlay()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredEditMode) return;
                foreach (string name in AssetNames())
                {
                    var asset = AssetDatabase.LoadAssetAtPath<FontAsset>(Folder + name + "_SDF.asset");
                    if (asset != null && asset.glyphTable.Count > 0) asset.ClearFontAssetData(true);
                }
            };
        }

        public static string Build()
        {
            var assets = new Dictionary<string, FontAsset>();
            foreach (string name in AssetNames())
            {
                string path = Folder + name + "_SDF.asset";
                var font = AssetDatabase.LoadAssetAtPath<Font>(Folder + (name == DisplayName ? DisplayFile : name) + ".ttf");
                var asset = AssetDatabase.LoadAssetAtPath<FontAsset>(path);
                if (asset == null)
                {
                    asset = FontAsset.CreateFontAsset(font, 64, 6, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
                    asset.name = name + "_SDF";
                    AssetDatabase.CreateAsset(asset, path);
                    asset.atlasTextures[0].name = name + " Atlas";
                    AssetDatabase.AddObjectToAsset(asset.atlasTextures[0], asset);
                    asset.material.name = name + " Material";
                    AssetDatabase.AddObjectToAsset(asset.material, asset);
                }
                else
                {
                    // New font files: forget the glyphs drawn from the old ones.
                    asset.ClearFontAssetData(true);
                }

                // Glyphs drawn while trying the game in the editor are not shipped; the player draws its own.
                var so = new SerializedObject(asset);
                SerializedProperty clear = so.FindProperty("m_ClearDynamicDataOnBuild");
                if (clear != null) clear.boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
                assets[name] = asset;
            }

            // Latin falls back to every other script; the others fall back to Latin (Thai has no Latin letters).
            assets["NotoSans"].fallbackFontAssetTable = new List<FontAsset> { assets["NotoSansKR"], assets["NotoSansJP"], assets["NotoSansTC"], assets["NotoSansThai"] };
            foreach (string name in Names)
            {
                if (name == "NotoSans") continue;
                var fallbacks = new List<FontAsset> { assets["NotoSans"] };
                foreach (string other in Names)
                {
                    if (other != name && other != "NotoSans") fallbacks.Add(assets[other]);
                }

                assets[name].fallbackFontAssetTable = fallbacks;
            }

            assets[DisplayName].fallbackFontAssetTable = new List<FontAsset> { assets["NotoSans"] };

            foreach (FontAsset a in assets.Values) EditorUtility.SetDirty(a);
            AssetDatabase.SaveAssets();
            return $"Font assets: {string.Join(", ", AssetNames())} ({assets.Count}) in {Folder}";
        }
    }
}
