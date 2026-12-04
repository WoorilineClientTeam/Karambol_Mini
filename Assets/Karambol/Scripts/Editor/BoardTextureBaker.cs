using System.IO;
using Karambol.Core;
using Karambol.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Karambol.EditorTools
{
    /// <summary>
    /// Bakes the board surface (wood and markings, drawn from <see cref="BoardSpec"/>) into a PNG so the game
    /// does not spend seconds drawing it at start-up. Run again after changing the board spec or the art code.
    /// </summary>
    public static class BoardTextureBaker
    {
        public const string TexturePath = "Assets/Karambol/Art/Textures/Board_Surface.png";
        public const int Resolution = 2048;

        /// <summary>The wood laid under the markings (grain running away from seat 0). Without it, wood is drawn from noise.</summary>
        public const string WoodPath = "Assets/Karambol/Art/Textures/Board_Wood_Source.png";

        /// <summary>
        /// The other woods for the looks screen's board finishes (same kind of image as <see cref="WoodPath"/>), kept out
        /// of the assets since only their baked boards ship.
        /// </summary>
        public const string WoodsFolder = "tools/art/board_woods";

        /// <summary>Where their boards go: Board_&lt;wood&gt;.png (wood ids as in Cosmetics.Boards).</summary>
        public const string WoodBoardsFolder = "Assets/Karambol/Art/Textures/BoardWoods";

        private static BoardSurfaceTexture.WoodSource LoadWood(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            // Read the file itself, so the import settings (compression, size) do not matter.
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            texture.LoadImage(File.ReadAllBytes(path));
            var wood = new BoardSurfaceTexture.WoodSource { Pixels = texture.GetPixels32(), Width = texture.width, Height = texture.height };
            Object.DestroyImmediate(texture);
            return wood;
        }

        [MenuItem("Karambol/Bake Board Texture")]
        public static void BakeMenu()
        {
            Texture2D texture = Bake();
            Debug.Log($"Baked {TexturePath} ({Resolution} px). Assigned to BoardView: {AssignToOpenScene(texture)}");
        }

        /// <summary>Draws and imports the texture; returns the imported asset.</summary>
        public static Texture2D Bake() => Bake(WoodPath, TexturePath);

        [MenuItem("Karambol/Bake Board Woods")]
        public static void BakeWoodsMenu() => Debug.Log(BakeWoods());

        /// <summary>A board for every wood in <see cref="WoodsFolder"/>, into <see cref="WoodBoardsFolder"/>.</summary>
        public static string BakeWoods()
        {
            if (!Directory.Exists(WoodBoardsFolder))
            {
                Directory.CreateDirectory(WoodBoardsFolder);
                AssetDatabase.Refresh();
            }

            var baked = new System.Collections.Generic.List<string>();
            foreach (string wood in Directory.GetFiles(WoodsFolder, "*.png"))
            {
                string name = Path.GetFileNameWithoutExtension(wood);
                Bake(wood, $"{WoodBoardsFolder}/Board_{name}.png");
                baked.Add(name);
            }

            return $"Baked {baked.Count} wood boards: {string.Join(", ", baked)}";
        }

        /// <summary>Draws the board on <paramref name="woodPath"/>'s wood into <paramref name="texturePath"/> and imports it.</summary>
        public static Texture2D Bake(string woodPath, string texturePath)
        {
            BoardView view = Object.FindFirstObjectByType<BoardView>();
            BoardSpec spec = view != null && view.Runner != null ? view.Runner.Board : new BoardSpec();

            Color32[] pixels = BoardSurfaceTexture.Render(spec, Resolution, parallel: true, wood: LoadWood(woodPath));
            var texture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false, false);
            texture.SetPixels32(pixels);
            texture.Apply(false);
            File.WriteAllBytes(texturePath, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.maxTextureSize = Resolution;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;

            // Android: ASTC 8x8 holds about half the data of the default 6x6 and looks the same (44.6 dB PSNR
            // against the source). Normal quality (50) deflates to about 600 KB in the APK; best quality (100)
            // gains only 1 dB but deflates to about 1 MB, because its block encodings are less regular.
            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Android",
                overridden = true,
                maxTextureSize = Resolution,
                format = TextureImporterFormat.ASTC_8x8,
                compressionQuality = 50,
            });
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        }

        /// <summary>Points the open scene's BoardView at the baked texture and saves the scene.</summary>
        public static bool AssignToOpenScene(Texture2D texture)
        {
            BoardView view = Object.FindFirstObjectByType<BoardView>();
            if (view == null)
            {
                return false;
            }

            var so = new SerializedObject(view);
            so.FindProperty("bakedSurface").objectReferenceValue = texture;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(view.gameObject.scene);
            EditorSceneManager.SaveScene(view.gameObject.scene);
            return true;
        }
    }
}
