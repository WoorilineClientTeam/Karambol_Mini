using UnityEditor;
using UnityEngine;

namespace Karambol.Editor
{
    /// <summary>
    /// Import settings for the game's audio (Assets/Karambol/Audio): short effects are decompressed when loaded
    /// so they play with no delay, and mono, since the game pans them itself. Jingles keep their stereo. Music
    /// (the Music folder) stays stereo and compressed in memory: a few MB less than decompressing it, and
    /// unlike streaming it loops without a gap.
    /// </summary>
    public sealed class GameAudioImport : AssetPostprocessor
    {
        private const string Folder = "Assets/Karambol/Audio/";
        private const string MusicFolder = Folder + "Music/";

        private void OnPreprocessAudio()
        {
            if (!assetPath.StartsWith(Folder))
            {
                return;
            }

            var importer = (AudioImporter)assetImporter;
            if (assetPath.StartsWith(MusicFolder))
            {
                importer.forceToMono = false;
                importer.loadInBackground = true;
                importer.defaultSampleSettings = new AudioImporterSampleSettings
                {
                    loadType = AudioClipLoadType.CompressedInMemory,
                    compressionFormat = AudioCompressionFormat.Vorbis,
                    quality = 0.5f,
                    sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate,
                    preloadAudioData = true,
                };
                return;
            }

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
