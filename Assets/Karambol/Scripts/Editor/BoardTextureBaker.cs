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

        [MenuItem("Karambol/Bake Board Texture")]
        public static void BakeMenu()
        {
            Texture2D texture = Bake();
            Debug.Log($"Baked {TexturePath} ({Resolution} px). Assigned to BoardView: {AssignToOpenScene(texture)}");
        }

        /// <summary>Draws and imports the texture; returns the imported asset.</summary>
        public static Texture2D Bake()
        {
            BoardView view = Object.FindFirstObjectByType<BoardView>();
            BoardSpec spec = view != null && view.Runner != null ? view.Runner.Board : new BoardSpec();

            Color32[] pixels = BoardSurfaceTexture.Render(spec, Resolution, parallel: true);
            var texture = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false, false);
            texture.SetPixels32(pixels);
            texture.Apply(false);
            File.WriteAllBytes(TexturePath, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(TexturePath, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(TexturePath);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.maxTextureSize = Resolution;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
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
