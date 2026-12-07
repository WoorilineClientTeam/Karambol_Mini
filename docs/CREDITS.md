# Credits

## Sound effects

All recorded sounds are by **Kenney** ([kenney.nl](https://www.kenney.nl)), released under
[CC0 1.0](http://creativecommons.org/publicdomain/zero/1.0/) (public domain; credit is not required).
The licence text ships next to the files: `Assets/Karambol/Audio/Kenney License.txt`.

| Used for | Files (`Assets/Karambol/Audio/`) | Kenney pack |
|---|---|---|
| Coin hitting coin | `impactGeneric_light_000`–`004` | [Impact Sounds](https://kenney.nl/assets/impact-sounds) |
| Coin hitting a cushion | `impactWood_medium_000`–`004` | Impact Sounds |
| Coin dropping into a pocket | `impactSoft_medium_000`–`004` | Impact Sounds |
| Flicking the striker | `impactWood_light_000`–`004` | Impact Sounds |
| Menu and button taps | `select_001` | [Interface Sounds](https://kenney.nl/assets/interface-sounds) |
| Turn timer warning (played twice) | `tick_002` | Interface Sounds |
| Foul | `error_008` | Interface Sounds |
| Queen covered | `confirmation_001` | Interface Sounds |
| Your turn (a person on this device) | `pluck_002` | Interface Sounds |
| Board won / lost | `jingles_PIZZI02` / `jingles_PIZZI01` | [Music Jingles](https://kenney.nl/assets/music-jingles) |
| Match won / lost | `jingles_STEEL02` / `jingles_STEEL01` | Music Jingles |

Wiring: `GameAudio` (on the Game scene's Audio object) holds the clips. An empty board, UI or jingle
slot falls back to a sound built in code by `SfxSynth`; the foul, queen and turn cues stay silent, and
match results use the board jingles.

## Music

`GameMusic` (same object) plays a looped menu track and a game track, crossfading between them; the
player sets music on/off and its volume in Settings. Both tracks are CC0 from OpenGameArt:

| Used for | File (`Assets/Karambol/Audio/Music/`) | Track |
|---|---|---|
| Menu | `music_menu_a_small_fire_will_do.ogg` | "A Small Fire Will Do (Calming Loop)" by **Trex0n** ([OpenGameArt](https://opengameart.org/content/a-small-fire-will-do-calming-loop)); credit is not required by CC0, but the author asked for it |
| Game | `music_game_etirwer.ogg` | "Etirwer" by **Kistol** ([OpenGameArt](https://opengameart.org/content/etirwer)); "credit is not required" |

The menu track was converted from the original WAV to Ogg Vorbis and raised 2.8 dB so both sit at
about -19 LUFS; the game track is the author's own Ogg file, unchanged.

## Icons

The button icons are from **Game Icons** by **Kenney** ([kenney.nl/assets/game-icons](https://kenney.nl/assets/game-icons)),
[CC0 1.0](http://creativecommons.org/publicdomain/zero/1.0/) (credit is not required). White 100 px files in
`Assets/Karambol/Art/UI/Icons/` with the licence text (`Kenney License.txt`); the UI tints them like the button text.

| Icon | Buttons |
|---|---|
| `pause` | Pause (in a match) |
| `gear` | Settings (menu and pause) |
| `power` | Quit |
| `right` | Resume |
| `return` | Restart match |
| `home` | Main menu (pause and results) |
| `checkmark` | Done (settings) |
| `arrowLeft` | Back (language) |

## UI skin

In `Assets/Karambol/Art/UI/Skin/`, used by the "skin" section at the end of `GameUi.uss`:

| File | Source | Licence |
|---|---|---|
| `Frame.png` (card frame), `Divider.png` (under titles) | **Fantasy UI Borders** by **Kenney** ([kenney.nl/assets/fantasy-ui-borders](https://kenney.nl/assets/fantasy-ui-borders)): `Double/Border/panel-border-006`, and `Double/Divider/divider-004` joined to its mirror image. White; the UI tints them gold. | [CC0 1.0](http://creativecommons.org/publicdomain/zero/1.0/); licence text in `Kenney License.txt` |
| `Leather.png` (panels and HUD bars) | **Leather 030** from [ambientCG](https://ambientcg.com/view?id=Leather030): the 1K colour map's grain, recoloured to the panel brown, 512 px. | [CC0 1.0](https://docs.ambientcg.com/license/) |
| `Gilt.png` (main buttons, chosen options) | Drawn for the game (a gold gradient). | The game's own |

## Coin sets and striker faces

The marble and gem coin sets and the marble and lapis striker faces (looks screen) start from base colour maps in **100+ Individual PBR Materials** by
**Texturist** ("Can of Textures", [Gumroad](https://texturist.gumroad.com/l/snrhgw)), cleared by the seller for
personal and commercial use. The pack is not in this repository: `tools/art/make_coin_maps.py --pack <folder>`
crops each material below from a local copy, scales it to 512 px and cuts the grooves in, and only those coin maps
are kept here (`Assets/Karambol/Art/Textures/CoinSets/`). `tools/art/make_striker_faces.py --pack <folder>` does the
same for the striker faces, keeping the striker's rings and dot (`Assets/Karambol/Art/Textures/StrikerFaces/`).

| Set | Light coin | Dark coin | Queen |
|---|---|---|---|
| Marble | `Randoms/white_Crystal_004` | `Marbles/Black_cracks_Marble` | `Rock/Canyon_Rock_002` |
| Gems | `Rock/Blueish_Crystal` | `Other/blueish_Crystal_004` | `Other/reddish_Crystal_004` |

| Striker face | Pack material |
|---|---|
| Marble | `Randoms/white_Crystal_004` |
| Lapis | `Other/blueish_Crystal_004` |

The classic coins and the maple & walnut and ivory & ebony sets are the game's own (the same wood swatches,
`tools/art/coin_swatches/`, in other colours), and so is the compass striker face (the classic face with a star drawn
in code).

## 3D props

The brass corner caps on the frame, and the cup of chai and the powder shaker on the table
(`Assets/Karambol/Art/Props/`) were generated with [Tripo](https://www.tripo3d.ai) from concept images made for this
game, and brought into the editor with Tripo's Unity bridge (not included in this repository). Under Tripo's terms,
models made on its free plan are public and may be used by anyone, commercially too, and models made on a paid plan
belong to whoever made them. The cup's colour map was changed here: the tea made a milky chai, the clay and the coaster
toned down, and the map scaled to 2048 px. So was the shaker's: the label's orange made a brick red, the mustard band a
cream and the lid a tarnished silver, the map scaled to 2048 px, and a metallic map made from the same masks so that
only the lid and the rims are metal.

## Lighting

The scene is lit by its sky: **Billiard Hall** by Greg Zaal and Jarod Guest from
[Poly Haven](https://polyhaven.com/a/billiard_hall), [CC0 1.0](https://polyhaven.com/license) (the 1K HDR,
`Assets/Karambol/Art/Lighting/BilliardHall_1k.hdr`, imported as a 128 px cube map). Never seen (the camera looks
down at the table): it gives the ambient light and what the varnished frame and the pieces reflect.

## Fonts

The UI uses the **Noto Sans** family (Google), licensed under the
[SIL Open Font License 1.1](https://openfontlicense.org) — free for commercial use; the licence texts
ship next to the fonts (`Assets/Karambol/UI/Fonts/OFL-*.txt`). The files are cut down to the characters
the game uses (`tools/fonts/make_fonts.py`), which the OFL allows for modified versions that keep the
licence. Noto Sans KR/JP/TC are Adobe's with the Reserved Font Name "Source", so the cut-down files keep
their Noto names and never use "Source".

| Font | Used for |
|---|---|
| Noto Sans | English, Vietnamese, Indonesian (and Latin text in every language) |
| Noto Sans KR | Korean |
| Noto Sans JP | Japanese |
| Noto Sans TC | Traditional Chinese |
| Noto Sans Thai | Thai |

The title and the scores use **Alfa Slab One** by **JM Solé** (SIL Open Font License 1.1, Reserved Font Name
"Alfa Slab"), unmodified from [Google Fonts](https://fonts.google.com/specimen/Alfa+Slab+One):
`Assets/Karambol/UI/Fonts/AlfaSlabOne-Regular.ttf`, licence in `OFL-AlfaSlabOne.txt`. It has Latin only, so it
is used for text that is never translated (the name "KARAMBOL" and numbers).
