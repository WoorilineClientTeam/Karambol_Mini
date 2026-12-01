using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace Karambol.EditorTools
{
    /// <summary>
    /// Builds the game's localization from Assets/Karambol/Localization/Source/UI.tsv: the settings, one locale
    /// per language column, and the "UI" string table (entries added, changed or removed to match the file).
    /// The TSV is the source to edit (or hand to translators); the Unity tables are generated from it.
    /// Run Karambol > Localization > Import UI Strings after changing it.
    /// </summary>
    public static class LocalizationImport
    {
        public const string Root = "Assets/Karambol/Localization";
        public const string SourcePath = Root + "/Source/UI.tsv";
        public const string TableName = "UI";

        /// <summary>TSV column to locale code. Traditional Chinese uses zh-Hant so zh-TW and zh-HK devices both match.</summary>
        public static readonly string[] Codes = { "en", "ko", "ja", "zh-Hant", "th", "vi", "id" };

        [MenuItem("Karambol/Localization/Import UI Strings")]
        public static void ImportMenu() => Debug.Log(Import());

        public static string Import()
        {
            LocalizationSettings settings = EnsureSettings();
            List<Locale> locales = Codes.Select(EnsureLocale).ToList();

            string[] lines = File.ReadAllText(SourcePath).Replace("\r\n", "\n").Split('\n');
            string[] header = lines[0].Split('\t');
            var rows = new List<string[]>();
            foreach (string line in lines.Skip(1))
            {
                if (line.Length == 0) continue;
                string[] cells = line.Split('\t');
                if (cells.Length != header.Length) throw new System.Exception($"{SourcePath}: '{cells[0]}' has {cells.Length} columns, expected {header.Length}");
                rows.Add(cells);
            }

            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(TableName)
                ?? LocalizationEditorSettings.CreateStringTableCollection(TableName, Root + "/Tables", locales);

            int changed = 0;
            for (int c = 1; c < header.Length; c++)
            {
                Locale locale = locales[System.Array.IndexOf(Codes, header[c])];
                var table = collection.GetTable(locale.Identifier) as StringTable ?? collection.AddNewTable(locale.Identifier) as StringTable;
                foreach (string[] row in rows)
                {
                    StringTableEntry entry = table.GetEntry(row[0]);
                    if (entry == null || entry.Value != row[c])
                    {
                        table.AddEntry(row[0], row[c]);
                        changed++;
                    }
                }

                LocalizationEditorSettings.SetPreloadTableFlag(table, true);
                EditorUtility.SetDirty(table);
            }

            // Keys no longer in the file go.
            var keys = new HashSet<string>(rows.Select(r => r[0]));
            int removed = 0;
            foreach (SharedTableData.SharedTableEntry e in collection.SharedData.Entries.ToList())
            {
                if (!keys.Contains(e.Key))
                {
                    collection.RemoveEntry(e.Key);
                    removed++;
                }
            }

            EditorUtility.SetDirty(collection.SharedData);
            EditorUtility.SetDirty(collection);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return $"Localization: {rows.Count} keys x {header.Length - 1} languages, {changed} values written, {removed} keys removed.";
        }

        private static LocalizationSettings EnsureSettings()
        {
            LocalizationSettings settings = LocalizationEditorSettings.ActiveLocalizationSettings;
            if (settings == null)
            {
                Directory.CreateDirectory(Root);
                settings = ScriptableObject.CreateInstance<LocalizationSettings>();
                settings.name = "LocalizationSettings";
                AssetDatabase.CreateAsset(settings, Root + "/LocalizationSettings.asset");
                LocalizationEditorSettings.ActiveLocalizationSettings = settings;
            }

            // A saved choice first, then the device language, then English.
            // Left alone when already so: new selector objects get new ids, which would change the file every import.
            List<IStartupLocaleSelector> selectors = settings.GetStartupLocaleSelectors();
            bool ready = selectors.Count == 3
                && selectors[0] is PlayerPrefLocaleSelector pref && pref.PlayerPreferenceKey == "karambol.locale"
                && selectors[1] is SystemLocaleSelector
                && selectors[2] is SpecificLocaleSelector specific && specific.LocaleId.Code == "en";
            if (!ready)
            {
                selectors.Clear();
                selectors.Add(new PlayerPrefLocaleSelector { PlayerPreferenceKey = "karambol.locale" });
                selectors.Add(new SystemLocaleSelector());
                selectors.Add(new SpecificLocaleSelector { LocaleId = new LocaleIdentifier("en") });
            }

            // The game reads strings straight away at start-up, so initialisation must not be asynchronous.
            var so = new SerializedObject(settings);
            SerializedProperty sync = so.FindProperty("m_InitializeSynchronously");
            if (sync != null) sync.boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();

            // String tables live in Addressables; build them with every player build.
            AddressableAssetSettings addressables = AddressableAssetSettingsDefaultObject.GetSettings(true);
            addressables.BuildAddressablesWithPlayerBuild = AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer;
            EditorUtility.SetDirty(addressables);
            return settings;
        }

        private static Locale EnsureLocale(string code)
        {
            Locale locale = LocalizationEditorSettings.GetLocale(code);
            if (locale != null) return locale;

            Directory.CreateDirectory(Root + "/Locales");
            locale = Locale.CreateLocale(new LocaleIdentifier(code));
            AssetDatabase.CreateAsset(locale, $"{Root}/Locales/{code}.asset");
            LocalizationEditorSettings.AddLocale(locale);
            return locale;
        }
    }
}
