using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace Karambol.Game
{
    /// <summary>
    /// The game's text, from the Unity Localization "UI" string table (built from
    /// Assets/Karambol/Localization/Source/UI.tsv). Entries are plain .NET format strings ("{0} wins!"), looked up
    /// once per language and cached, so asking every frame is cheap. Missing entries fall back to English, then to
    /// the key itself.
    /// </summary>
    public static class Loc
    {
        public const string TableName = "UI";

        /// <summary>The languages offered, in menu order (left column, then right), with their own names.</summary>
        public static readonly (string code, string name)[] Languages =
        {
            ("en", "English"),
            ("ko", "한국어"),
            ("th", "ไทย"),
            ("ja", "日本語"),
            ("id", "Bahasa Indonesia"),
            ("vi", "Tiếng Việt"),
            ("zh-Hant", "繁體中文"),
        };

        private static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        private static StringTable table;
        private static StringTable english;
        private static bool initialized;

        /// <summary>Raised after the language changes (texts should be refreshed).</summary>
        public static event Action Changed;

        /// <summary>Code of the language in use ("en", "ko", "zh-Hant"…).</summary>
        public static string Code => LocalizationSettings.SelectedLocale != null ? LocalizationSettings.SelectedLocale.Identifier.Code : "en";

        public static string NameOf(string code)
        {
            foreach ((string c, string n) in Languages)
            {
                if (c == code) return n;
            }

            return code;
        }

        /// <summary>Loads the settings and tables (synchronously; the game asks for text from its first frame).</summary>
        public static void Init()
        {
            if (initialized)
            {
                return;
            }

            initialized = true;
            LocalizationSettings.InitializationOperation.WaitForCompletion();
            LocalizationSettings.SelectedLocaleChanged += _ =>
            {
                Reload();
                Changed?.Invoke();
            };
            Reload();
        }

        /// <summary>Switches language (saved for next time by the localization settings).</summary>
        public static void Select(string code)
        {
            Init();
            Locale locale = LocalizationSettings.AvailableLocales.GetLocale(new LocaleIdentifier(code));
            if (locale != null && locale != LocalizationSettings.SelectedLocale)
            {
                LocalizationSettings.SelectedLocale = locale;
            }
        }

        public static string T(string key)
        {
            Init();
            if (cache.TryGetValue(key, out string text))
            {
                return text;
            }

            text = table?.GetEntry(key)?.Value ?? english?.GetEntry(key)?.Value ?? key;
            cache[key] = text;
            return text;
        }

        public static string T(string key, params object[] args) => string.Format(CultureInfo.InvariantCulture, T(key), args);

        /// <summary>"1 coin" / "3 coins": <paramref name="stem"/>.one or <paramref name="stem"/>.many.</summary>
        public static string Count(string stem, int n) => n == 1 ? T(stem + ".one") : T(stem + ".many", n);

        /// <summary>Sentences joined the way the language joins them (a space, or nothing in Japanese and Chinese).</summary>
        public static string Sentences(IEnumerable<string> parts)
        {
            var list = new List<string>();
            foreach (string p in parts)
            {
                if (!string.IsNullOrEmpty(p)) list.Add(p);
            }

            return string.Join(T("sep.sentence"), list);
        }

        /// <summary>"2 whites and the queen": items joined with the language's "and".</summary>
        public static string List(IList<string> items) => string.Join(T("list.and"), items);

        /// <summary>
        /// A text built from the table that follows the language: the recipe is kept and run again (once) after
        /// the language changes, so a message on screen switches language with everything else.
        /// </summary>
        public sealed class LiveText
        {
            private Func<string> build;
            private string text;
            private string builtFor;

            public void Set(Func<string> recipe)
            {
                build = recipe;
                text = null;
            }

            public string Value
            {
                get
                {
                    if (build == null) return "";
                    if (text == null || builtFor != Code)
                    {
                        text = build();
                        builtFor = Code;
                    }

                    return text;
                }
            }
        }

        private static void Reload()
        {
            cache.Clear();
            table = LocalizationSettings.StringDatabase.GetTable(TableName);
            Locale en = LocalizationSettings.AvailableLocales.GetLocale(new LocaleIdentifier("en"));
            english = en != null ? LocalizationSettings.StringDatabase.GetTable(TableName, en) : null;
        }
    }
}
