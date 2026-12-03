# Karambol release notes

Decisions and advice for publishing the game, and how test builds are shared until then.

## Name

**Recommendation: keep "Karambol" as the brand and put "Carrom" in the store title.**

| Store | Title (30 characters at most on Google Play and the App Store) |
|---|---|
| English and the default listing | `Karambol - Carrom Board Game` (28) |
| Korean | `Karambol - 캐롬 보드게임` (18) |
| Japanese | `Karambol - キャロム ボードゲーム` (22) |
| Other languages | `Karambol - ` and the local word for carrom (and "board game") |

Why the brand stays Karambol:

- **A name of its own.** The stores are full of "Carrom ..." apps (Carrom Pool, Carrom King and many
  more). "Carrom" is the everyday name of the game, so on its own it gets lost among them and cannot be
  claimed as ours.
- **It is the game's own word in Indonesia.** Indonesians call carrom *karambol*, so in the company's main
  market (and one of the game's seven languages) the brand is also what people search for.
- **It is already everywhere in the game.** The menu logo, the app name and the test build page all say
  KARAMBOL.

Why "Carrom" still goes in the title:

- Players in English-speaking countries, India and the rest of South Asia search for "carrom". A title
  without the word loses most of that search traffic.
- In English "carom" is also a billiards word, so spelling out "Carrom Board Game" keeps the listing from
  being taken for a billiards game.

When "Carrom" first would be better: if India becomes the main market. The game has no Hindi yet, so that
is not the plan today.

Decide the name together with the app ID (below): the app ID can never change after the first release.

## Before the first release

- **App ID.** Still Unity's placeholder `com.DefaultCompany.Karambol` (Player Settings). Set the real one,
  and the company name, before anything is uploaded to a store.
- **Signing.** Make an upload keystore and keep it (and its passwords) somewhere safe outside this public
  repository.
- **Version.** `bundleVersion` is `0.1` and the Android version code is `1`. Raise both for every build that
  goes to a store.
- **Adaptive icons** for Android, the store's app info in each language, and debug symbols for the
  store's crash reports.
- **Unity Connect / diagnostics.** Every build turns Unity Connect back on (`UnityConnectSettings.asset`);
  decide whether the released game should have it, then set it once.
- **Store images.** The menu logo (`Assets/Karambol/Art/UI/Logo.png`) can head the feature graphic.

## Test builds

Test builds are shared on the company test server at <https://aitest.wooridev.com/carrom/> (behind
GitHub sign-in), laid out like the Ludo page at `/ludo/`.

- The page lives in `tools/hub/`: `index.html`, `hub.json` (builds and patch notes), `qr.js`, `icon.png`,
  `shot.jpg`.
- To post a build: add it to `builds` in `hub.json` (file name, size, sha256, commit; `"uncommitted": true`
  when the build has changes that are not committed yet) and a patch note to `notes`, then run
  `bash tools/hub/deploy.sh Builds/<file>.apk` (or a `.zip` for PC). With no file it uploads the page only.
- The server's ssh host is not written in this public repository: `deploy.sh` reads it from
  `CARROM_DEV_HOST` or from `tools/hub/.host` (ignored by git).
- File names follow the Ludo page: `Karambol_<version>_<yyyymmdd>.apk`, `Karambol_PC_<version>_<yyyymmdd>.zip`.
