using UnityEditor;
using UnityEngine;

namespace Karambol.Editor
{
    /// <summary>
    /// Import settings for the game's sound effects (Assets/Karambol/Audio): short clips are decompressed when
    /// loaded so they play with no delay, and mono, since the game pans them itself. Jingles keep their stereo.
    /// </summary>
    public sealed class GameAudioImport : AssetPostprocessor
    {
        private const string Folder = "Assets/Karambol/Audio/";

        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Folder))
            {
                return;
            }

            var importer = (AudioImporter)assetImporter;
            bool jingle = System.IO.Path.GetFileName(assetPath).StartsWith("jingles_");
            importer.forceToMono = !jingle;
            importer.loadInBackground = false;
            importer.defaultSampleSettings = new AudioImporterSampleSettings
            {
                loadType = AudioClipLoadType.DecompressOnLoad,
                compressionFormat = AudioCompressionFormat.Vorbis,
                quality = 0.6f,
                sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate,
                preloadAudioData = true,
            };
        }
    }
}
