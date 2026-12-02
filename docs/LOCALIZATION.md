# Localization

The game uses Unity's **Localization** package (`com.unity.localization`) with seven languages:
English (`en`), Korean (`ko`), Japanese (`ja`), Traditional Chinese (`zh-Hant`), Thai (`th`),
Vietnamese (`vi`) and Indonesian (`id`).

On first start the game uses the device's language (English when it is not one of these); a choice
made in **Settings → Language** is saved and used from then on.

## Where things are

| What | Where |
|---|---|
| All strings, one column per language (**edit this**) | `Assets/Karambol/Localization/Source/UI.tsv` |
| Generated Unity string table "UI", locales, settings | `Assets/Karambol/Localization/` (do not edit by hand) |
| String tables in Addressables (built with every player build) | `Assets/AddressableAssetsData/` |
| Lookup in code | `Loc.T("key")`, `Loc.T("key", args)` (`Scripts/Game/Loc.cs`) |
| Fixed texts in the UI | `binding-path="key"` on the element in `UI/GameUi.uxml` |
| Fonts (Noto, cut to the characters used) | `Assets/Karambol/UI/Fonts/` |

## Changing or adding text

1. Edit `UI.tsv` (tab-separated; keep the `{0}` placeholders in every language).
2. Unity: **Karambol → Localization → Import UI Strings** (rebuilds the "UI" table to match the file).
3. If the new text has characters the fonts do not have yet (new Hangul, kanji, hanzi…), cut the fonts
   again and rebuild their assets:
   - `python tools/fonts/make_fonts.py <folder with the full Noto fonts>` (see the script for the five
     files to download from github.com/google/fonts)
   - Unity: **Karambol → Localization → Build Font Assets**

Messages that address the player directly have their own keys (`msg.break.you`, `msg.again.you`,
`result.youwin`…), since only English changes the verb for "you". Sentences are joined with
`sep.sentence` (a space, or nothing in Japanese and Chinese) and lists with `list.and`.

## Fonts

Each language uses its own Noto font (`.lang-xx` on the root in `GameUi.uss`); the language list draws
each language's name in that language's font. The title and the scores use the Latin-only display font
Alfa Slab One in every language, so never give those elements translated text.

Players' names can hold any character, which the cut-down fonts may lack. At run time `SystemFontFallback`
adds the device's own CJK font as the last fallback of every UI font (Noto Sans CJK on Android; Malgun Gothic,
Yu Gothic and Microsoft JhengHei on Windows; the system fonts on Apple devices), and a nickname keeps only
characters some font here can draw. Names in the player panels shrink to fit (`GameUi.FitToWidth`). The font assets are dynamic: glyphs are drawn into the
atlas the first time they appear. Playing in the editor fills the atlases; they are cleared again on
leaving play mode, so the asset files stay small in git.

## Translation status

The English text is the source. **All other languages were machine-drafted and need a native speaker's
review before release** (game terms: striker, queen, cover, break, board, foul).
